using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Trình tự phát hành level lên CCD: đẩy file, tạo release, gắn badge. Người chơi đọc theo badge nên chỉ thấy bản mới khi
    /// cả release đã xong; upload đứt giữa chừng thì không ai bị ảnh hưởng, chạy lại là đẩy nốt phần còn thiếu.
    /// </summary>
    public sealed class CcdUploader
    {
        private readonly ICcdClient client;
        private readonly Action<string> log;

        public CcdUploader(ICcdClient client, Action<string> log)
        {
            this.client = client;
            this.log = log;
        }

        /// <summary>Trả thông điệp thành công; lỗi thì ném.</summary>
        public async Task<string> UploadAsync(string sourceDir, string folder, LevelUploadScope scope, string badge, string notes)
        {
            Dictionary<string, CcdEntry> remote = new Dictionary<string, CcdEntry>(StringComparer.Ordinal);
            foreach (CcdEntry entry in await client.ListEntriesAsync().ConfigureAwait(false)) remote[entry.path] = entry;

            List<string> names = LevelUploadPlan.OrderForUpload(Directory.GetFiles(sourceDir).Select(Path.GetFileName), scope);
            int uploaded = 0;
            for (int i = 0; i < names.Count; i++)
            {
                string file = Path.Combine(sourceDir, names[i]);
                string path = $"{folder}/{names[i]}";
                string md5 = LevelUploadPlan.ComputeMd5(file);
                if (remote.TryGetValue(path, out CcdEntry existing) && IsUpToDate(existing, md5)) continue;

                await client.UploadEntryAsync(path, file, md5).ConfigureAwait(false);
                uploaded++;
                log($"{i + 1}/{names.Count} {names[i]}");
            }

            // Luôn tạo release, kể cả khi mọi file đã có sẵn: lần trước có thể đã đứt ngay trước bước này.
            CcdRelease release = await PublishAsync(badge, notes).ConfigureAwait(false);
            return $"Upload thành công: {uploaded} file mới, {names.Count - uploaded} file không đổi, release #{release.releasenum} (badge '{badge}'). " +
                   "CCD có thể mất tới 5 phút để áp dụng badge.";
        }

        /// <summary>Gỡ entry rồi tạo release mới, vì release cũ vẫn giữ file đã gỡ.</summary>
        public async Task<string> DeleteAsync(string folder, IEnumerable<string> fileNames, string badge, string notes)
        {
            HashSet<string> paths = new HashSet<string>(fileNames.Select(n => $"{folder}/{n}"), StringComparer.Ordinal);
            int deleted = 0;
            foreach (CcdEntry entry in await client.ListEntriesAsync().ConfigureAwait(false))
            {
                if (!paths.Contains(entry.path)) continue;
                await client.DeleteEntryAsync(entry.entryid).ConfigureAwait(false);
                deleted++;
            }

            if (deleted == 0) return "Không còn file nào để xoá.";
            CcdRelease release = await PublishAsync(badge, notes).ConfigureAwait(false);
            return $"Đã xoá {deleted} entry, release #{release.releasenum}.";
        }

        private async Task<CcdRelease> PublishAsync(string badge, string notes)
        {
            CcdRelease release = await client.CreateReleaseAsync(notes).ConfigureAwait(false);
            // 'latest' do CCD tự gắn cho release mới nhất.
            if (badge != CcdSettings.LatestBadge) await client.AssignBadgeAsync(badge, release.releaseid).ConfigureAwait(false);
            return release;
        }

        private static bool IsUpToDate(CcdEntry entry, string md5)
        {
            return entry.complete && string.Equals(entry.content_hash, md5, StringComparison.OrdinalIgnoreCase);
        }
    }
}
