using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Đưa level vào một release của GitHub. GitHub không cho ghi đè asset, nên file đã đổi được upload dưới tên tạm, rồi mới
    /// xoá bản cũ và đổi tên: khoảng thời gian file vắng mặt chỉ là một lượt gọi API, không phải cả lượt upload.
    /// </summary>
    public sealed class GitHubUploader
    {
        /// <summary>Giới hạn của GitHub cho một release.</summary>
        public const int MaxAssets = 1000;

        private const string TempSuffix = ".new";
        private const int MaxUploadAttempts = 3;

        private readonly IGitHubReleaseClient client;
        private readonly Action<string> log;

        public GitHubUploader(IGitHubReleaseClient client, Action<string> log)
        {
            this.client = client;
            this.log = log;
        }

        /// <summary>Asset dùng được, không phải vết của một lượt upload đứt giữa chừng.</summary>
        public static bool IsPublished(GitHubAsset asset) => asset.IsComplete && !asset.name.EndsWith(TempSuffix, StringComparison.Ordinal);

        /// <summary>Trả thông điệp thành công; lỗi thì ném.</summary>
        public async Task<string> UploadAsync(string sourceDir, string tag, LevelUploadScope scope)
        {
            List<string> names = LevelUploadPlan.OrderForUpload(Directory.GetFiles(sourceDir).Select(Path.GetFileName), scope);
            // GitHub tự đổi tên asset có ký tự lạ, khi đó catalog trỏ tới tên không tồn tại.
            string badName = names.Find(n => !Regex.IsMatch(n, "^[A-Za-z0-9][A-Za-z0-9._-]*$"));
            if (badName != null)
            {
                throw new InvalidOperationException($"Tên file '{badName}' có ký tự GitHub không giữ nguyên. Đặt tên bộ level test chỉ gồm chữ không dấu, số, '_', '-', '.'.");
            }

            GitHubRelease release = await OpenReleaseAsync(tag).ConfigureAwait(false);
            Dictionary<string, GitHubAsset> remote = new Dictionary<string, GitHubAsset>(StringComparer.Ordinal);
            foreach (GitHubAsset asset in await client.ListAssetsAsync(release.id).ConfigureAwait(false))
            {
                if (IsPublished(asset)) remote[asset.name] = asset;
                else await client.DeleteAssetAsync(asset.id).ConfigureAwait(false);
            }

            List<string> changed = names.Where(n => !remote.TryGetValue(n, out GitHubAsset asset) || !IsUpToDate(asset, Path.Combine(sourceDir, n))).ToList();
            int added = changed.Count(n => !remote.ContainsKey(n));
            // Thay file cần thêm một chỗ trống cho bản tạm.
            int peak = remote.Count + added + (changed.Count > added ? 1 : 0);
            if (peak > MaxAssets)
            {
                throw new InvalidOperationException($"Release '{tag}' sẽ vượt {MaxAssets} file, giới hạn của GitHub. Dùng 'Dọn file cũ trên CDN' trước.");
            }

            for (int i = 0; i < changed.Count; i++)
            {
                string name = changed[i];
                string file = Path.Combine(sourceDir, name);
                if (remote.TryGetValue(name, out GitHubAsset old))
                {
                    GitHubAsset temp = await UploadAsync(release.id, name + TempSuffix, file).ConfigureAwait(false);
                    await client.DeleteAssetAsync(old.id).ConfigureAwait(false);
                    await client.RenameAssetAsync(temp.id, name).ConfigureAwait(false);
                }
                else
                {
                    await UploadAsync(release.id, name, file).ConfigureAwait(false);
                }

                log($"{i + 1}/{changed.Count} {name}");
            }

            return $"Upload thành công: {changed.Count} file mới hoặc đã đổi, {names.Count - changed.Count} file không đổi, release '{tag}'.";
        }

        public async Task<string> DeleteAsync(string tag, IEnumerable<string> fileNames)
        {
            HashSet<string> names = new HashSet<string>(fileNames, StringComparer.Ordinal);
            GitHubRelease release = await client.FindReleaseAsync(tag).ConfigureAwait(false);
            int deleted = 0;
            if (release != null)
            {
                foreach (GitHubAsset asset in await client.ListAssetsAsync(release.id).ConfigureAwait(false))
                {
                    if (!names.Contains(asset.name)) continue;
                    await client.DeleteAssetAsync(asset.id).ConfigureAwait(false);
                    deleted++;
                }
            }

            return $"Đã xoá {deleted} file khỏi release '{tag}'.";
        }

        private async Task<GitHubRelease> OpenReleaseAsync(string tag)
        {
            GitHubRepo repo = await client.GetRepoAsync().ConfigureAwait(false);
            if (repo.@private) throw new InvalidOperationException($"Repo '{repo.full_name}' đang PRIVATE: game không có token nên không tải được. Đổi repo sang public.");

            GitHubRelease release = await client.FindReleaseAsync(tag).ConfigureAwait(false);
            if (release == null)
            {
                if (!await client.HasCommitsAsync().ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"Repo '{repo.full_name}' chưa có commit nào nên không tạo được release. Thêm một file README rồi thử lại.");
                }

                release = await client.CreateReleaseAsync(tag).ConfigureAwait(false);
            }

            if (release.immutable)
            {
                throw new InvalidOperationException($"Release '{tag}' bị khoá (immutable) nên không cập nhật được. Tắt 'release immutability' trong Settings của repo, xoá release và tag này rồi thử lại.");
            }

            return release;
        }

        /// <summary>
        /// GitHub lỗi giữa chừng (5xx) có thể để lại asset rỗng cùng tên, và lần sau báo 422 trùng tên: xoá vết đó rồi thử lại.
        /// Chỉ gọi với tên chưa có trên release.
        /// </summary>
        private async Task<GitHubAsset> UploadAsync(long releaseId, string name, string file)
        {
            for (int attempt = 1;; attempt++)
            {
                try
                {
                    return await client.UploadAssetAsync(releaseId, name, file).ConfigureAwait(false);
                }
                catch (StorageHttpException e) when (attempt < MaxUploadAttempts && ((int)e.Status >= 500 || (int)e.Status == 422))
                {
                }

                foreach (GitHubAsset asset in await client.ListAssetsAsync(releaseId).ConfigureAwait(false))
                {
                    if (asset.name == name) await client.DeleteAssetAsync(asset.id).ConfigureAwait(false);
                }
            }
        }

        private static bool IsUpToDate(GitHubAsset asset, string file)
        {
            return string.Equals(asset.Sha256, LevelUploadPlan.ComputeSha256(file), StringComparison.OrdinalIgnoreCase);
        }
    }
}
