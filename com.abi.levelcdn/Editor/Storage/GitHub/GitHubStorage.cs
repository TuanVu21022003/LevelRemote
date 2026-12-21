using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Kho GitHub Releases: mỗi variant + platform là một release, mỗi file level là một asset.</summary>
    public sealed class GitHubStorage : ILevelStorage
    {
        public const string StorageId = "github-releases";

        private const string NoTokenMessage = "Máy này chưa có token GitHub cho repo này. Nhập ở phần 'Khoá truy cập kho'.";

        private readonly IGitHubTokenStore tokens;
        private readonly Func<string, string, IGitHubReleaseClient> createClient;

        public GitHubStorage() : this(MachineGitHubTokenStore.Default, (repository, token) => new GitHubReleaseClient(repository, token))
        {
        }

        public GitHubStorage(IGitHubTokenStore tokens, Func<string, string, IGitHubReleaseClient> createClient)
        {
            this.tokens = tokens;
            this.createClient = createClient;
        }

        public string Id => StorageId;

        public string DisplayName => "GitHub Releases";

        public string DownloadSourceId => GitHubDownloadSource.SourceId;

        public bool NeedsPurgeAfterOverwrite => false;

        public bool CheckConfig(LevelCdnSettings settings, out string error)
        {
            error = !settings.GitHub.IsConfigured
                ? "Kho GitHub chưa có 'Repository', hoặc sai dạng chủ/tên-repo. Nhập trong Tools/Level CDN/Open Window."
                : !Regex.IsMatch(settings.GamePrefix, "^[A-Za-z0-9][A-Za-z0-9_/-]*$")
                    ? "Với GitHub, 'Prefix game' chỉ được gồm chữ không dấu, số, '_', '-' và '/' (nó thành tên tag)."
                    : null;
            return error == null;
        }

        public bool CheckMachine(LevelCdnSettings settings, out string error)
        {
            error = tokens.TryLoad(settings.GitHub.Repository, out _) ? null : NoTokenMessage;
            return error == null;
        }

        public string Describe(LevelStorageTarget target) => $"github:{target.Settings.GitHub.Repository} (release {Tag(target)})";

        public ILevelUploadJob StartUpload(LevelStorageTarget target, string sourceDir, LevelUploadScope scope)
        {
            string tag = Tag(target);
            return new TaskUploadJob(Run(target.Settings, client =>
                    new GitHubUploader(client, line => Debug.Log($"[LevelCdnUpload] {line}")).UploadAsync(sourceDir, tag, scope)),
                "Upload CHƯA xong, bấm upload lại để đẩy nốt");
        }

        public bool TryListFiles(LevelStorageTarget target, bool withMd5, out List<RemoteFileInfo> files, out string error)
        {
            string tag = Tag(target);
            files = new List<RemoteFileInfo>();
            if (!StorageTasks.TryWait(Run(target.Settings, client => ListAsync(client, tag)), out List<GitHubAsset> assets, out error)) return false;

            files.AddRange(assets.Where(GitHubUploader.IsPublished).Select(asset => new RemoteFileInfo
            {
                Path = asset.name,
                Name = asset.name,
                Size = asset.size,
                ModTime = asset.updated_at,
                Hashes = new RemoteHashes { sha256 = asset.Sha256 },
            }));
            return true;
        }

        private static async Task<List<GitHubAsset>> ListAsync(IGitHubReleaseClient client, string tag)
        {
            GitHubRelease release = await client.FindReleaseAsync(tag).ConfigureAwait(false);
            return release != null ? await client.ListAssetsAsync(release.id).ConfigureAwait(false) : new List<GitHubAsset>();
        }

        /// <summary>Đọc qua đúng URL công khai mà game dùng.</summary>
        public bool TryReadText(LevelStorageTarget target, string fileName, int maxBytes, out string text, out string error)
        {
            string folderUrl = LevelDownloadSources.Find(DownloadSourceId).BuildFolderUrl(target.Settings, target.Folder);
            return PublicUrlReader.TryRead($"{folderUrl}/{fileName}", maxBytes, out text, out error);
        }

        public bool DeleteFiles(LevelStorageTarget target, IReadOnlyList<RemoteFileInfo> files, out string output)
        {
            string tag = Tag(target);
            List<string> names = files.Select(f => f.Path).ToList();
            bool ok = StorageTasks.TryWait(Run(target.Settings, client => new GitHubUploader(client, _ => { }).DeleteAsync(tag, names)),
                out string message, out string error);
            output = ok ? message : error;
            return ok;
        }

        /// <summary>Kiểm tra token và repo; message nói rõ điều gì còn chưa ổn.</summary>
        public bool TestConnection(LevelCdnSettings settings, out string message)
        {
            bool ok = StorageTasks.TryWait(Run(settings, async client =>
            {
                GitHubRepo repo = await client.GetRepoAsync().ConfigureAwait(false);
                if (repo.@private) throw new InvalidOperationException($"Repo '{repo.full_name}' đang PRIVATE: game sẽ không tải được. Đổi repo sang public.");
                if (!await client.HasCommitsAsync().ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"Repo '{repo.full_name}' chưa có commit nào. Thêm một file README rồi thử lại.");
                }

                return $"Thấy repo '{repo.full_name}', token hợp lệ.\n\nGitHub không cho biết trước token có quyền ghi hay không: lần upload đầu mới biết chắc.";
            }), out string success, out string error);
            message = ok ? success : error;
            return ok;
        }

        private static string Tag(LevelStorageTarget target) => GitHubSettings.BuildTag(target.Folder);

        private Task<T> Run<T>(LevelCdnSettings settings, Func<IGitHubReleaseClient, Task<T>> action)
        {
            string repository = settings.GitHub.Repository;
            return tokens.TryLoad(repository, out string token)
                ? StorageTasks.Run(() => createClient(repository, token), action)
                : Task.FromException<T>(new InvalidOperationException(NoTokenMessage));
        }
    }
}
