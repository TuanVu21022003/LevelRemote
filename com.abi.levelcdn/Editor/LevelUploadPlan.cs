using System;
using System.Collections.Generic;
using System.Globalization;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Phạm vi upload. Catalog LUÔN đi kèm vì nó là mục lục của mọi bundle.</summary>
    public enum LevelUploadScope
    {
        All = 0,
        OriginOnly = 1,
        TestOnly = 2,
    }

    [Serializable]
    public class RemoteHashes
    {
        public string md5;
        public string sha256;
    }

    /// <summary>
    /// Một file trên kho, dùng chung cho mọi loại kho. Tên field khớp JSON của `rclone lsjson` để RcloneStorage đọc thẳng.
    /// </summary>
    [Serializable]
    public class RemoteFileInfo
    {
        public string Path;
        public string Name;
        public long Size;
        public string ModTime;
        public bool IsDir;
        public RemoteHashes Hashes;
    }

    /// <summary>Hàm thuần quyết định file nào lên CDN và file nào trên CDN là rác. Tách khỏi LevelCdnSetup để test.</summary>
    public static class LevelUploadPlan
    {
        /// <summary>Marker ghi lại ServerData được build cho bản nào. Chỉ dùng trên máy, không bao giờ upload.</summary>
        public const string VariantMarkerFileName = "variant.txt";

        /// <summary>
        /// Build target (tên đúng như BuildTarget.ToString(), cũng là [BuildTarget] trong ServerData/[BuildTarget]) có thư mục
        /// level trên CDN không. Chỉ Android và iOS; target khác thì Build Levels / Upload / dọn CDN phải từ chối.
        /// </summary>
        public static bool IsSupportedLevelBuildTarget(string buildTargetName)
        {
            return buildTargetName == "Android" || buildTargetName == "iOS";
        }

        public static bool IsCatalog(string fileName)
        {
            return fileName != null && fileName.StartsWith("catalog_", StringComparison.Ordinal) &&
                   (fileName.EndsWith(".bin", StringComparison.Ordinal) || fileName.EndsWith(".hash", StringComparison.Ordinal));
        }

        public static bool IsBundle(string fileName)
        {
            return fileName != null && fileName.EndsWith(".bundle", StringComparison.Ordinal);
        }

        // Tên bundle do Addressables sinh: {group}_assets_{label}_{hash}.bundle, viết thường.
        // Bundle test chứa "lvl_test"; tên group "levels_test" không chứa chuỗi đó nên không nhầm.
        public static bool IsTestBundle(string fileName)
        {
            return IsBundle(fileName) && fileName.Contains("lvl_test");
        }

        public static bool IsIncluded(string fileName, LevelUploadScope scope)
        {
            if (IsCatalog(fileName)) return true;
            if (!IsBundle(fileName)) return false;
            bool isTest = IsTestBundle(fileName);
            switch (scope)
            {
                case LevelUploadScope.TestOnly: return isTest;
                case LevelUploadScope.OriginOnly: return !isTest;
                default: return true;
            }
        }

        /// <summary>
        /// File cần upload theo đúng thứ tự phải lên: bundle, rồi catalog .bin, rồi catalog .hash. Mọi kho phải giữ thứ tự này để
        /// người chơi không thấy catalog trỏ tới bundle chưa có.
        /// </summary>
        public static List<string> OrderForUpload(IEnumerable<string> fileNames, LevelUploadScope scope)
        {
            List<string> result = new List<string>();
            foreach (string name in fileNames)
            {
                if (IsIncluded(name, scope)) result.Add(name);
            }

            result.Sort((a, b) =>
            {
                int order = UploadOrder(a).CompareTo(UploadOrder(b));
                return order != 0 ? order : string.CompareOrdinal(a, b);
            });
            return result;
        }

        private static int UploadOrder(string fileName)
        {
            if (IsBundle(fileName)) return 0;
            return fileName.EndsWith(".hash", StringComparison.Ordinal) ? 2 : 1;
        }

        /// <summary>
        /// Catalog ghi cứng URL tải bundle lúc build. Đổi nơi tải về (hoặc host, bucket, prefix...) mà không build lại thì catalog
        /// vẫn trỏ người chơi về chỗ cũ, nên phải chặn upload. builtLoadPath null = marker của bản tool cũ, không ghi nơi tải.
        /// </summary>
        public static bool IsBuiltForLoadPath(string builtLoadPath, string currentLoadPath, out string reason)
        {
            reason = string.Equals(builtLoadPath, currentLoadPath, StringComparison.Ordinal)
                ? ""
                : "Nơi tải về đã đổi từ lần Build Levels trước (URL được ghi cứng vào catalog lúc build). Bấm 'Build Levels' để build lại.";
            return reason.Length == 0;
        }

        /// <summary>
        /// Chỉ được dọn CDN khi catalog trên máy CHÍNH LÀ catalog đang chạy trên CDN. ServerData vừa build mà chưa upload
        /// (hoặc build từ commit khác) thì những bundle catalog đang chạy trỏ tới sẽ bị coi nhầm là rác.
        /// </summary>
        public static bool CanClean(string localCatalogHash, string remoteCatalogHash, out string reason)
        {
            string local = (localCatalogHash ?? "").Trim();
            string remote = (remoteCatalogHash ?? "").Trim();
            if (local.Length == 0)
            {
                reason = "Không đọc được hash của catalog trong ServerData. Bấm 'Build Levels' trước.";
                return false;
            }

            if (remote.Length == 0)
            {
                reason = "Không đọc được hash của catalog đang chạy trên CDN, không dám xoá gì.";
                return false;
            }

            if (!string.Equals(local, remote, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Catalog trong ServerData khác catalog đang chạy trên CDN (build xong chưa Upload, hoặc build từ commit khác). " +
                         "Upload bản build này trước, rồi mới dọn.";
                return false;
            }

            reason = "";
            return true;
        }

        public static string ScopeLabel(LevelUploadScope scope)
        {
            switch (scope)
            {
                case LevelUploadScope.OriginOnly: return "CHỈ level gốc";
                case LevelUploadScope.TestOnly: return "CHỈ level test";
                default: return "level gốc + test";
            }
        }

        /// <summary>Chặn build bản này rồi upload nhầm sang bản kia, và chặn upload ServerData của một lần build lỗi.</summary>
        public static bool CanUpload(string builtVariant, string currentVariant, out string reason)
        {
            if (string.IsNullOrEmpty(currentVariant))
            {
                reason = "Build profile hiện tại không có define CHEAT_ONLY hoặc RELEASE_ONLY.";
                return false;
            }

            if (string.IsNullOrEmpty(builtVariant))
            {
                reason = "ServerData chưa rõ được build cho bản nào (thiếu marker). Bấm 'Build Levels' rồi hãy upload.";
                return false;
            }

            if (builtVariant != currentVariant)
            {
                reason = $"ServerData đang là bản {builtVariant}, không khớp bản {currentVariant} hiện tại. Bấm 'Build Levels' để build lại.";
                return false;
            }

            reason = "";
            return true;
        }

        /// <summary>
        /// File trên CDN không có trong lần build hiện tại VÀ cũ hơn graceDays. Thời gian ân hạn để client còn cầm catalog cũ
        /// (cache Cloudflare 5 phút, phiên đang mở) không bị 404. File không đọc được ngày thì giữ lại cho chắc.
        /// </summary>
        public static List<RemoteFileInfo> FindStale(IEnumerable<RemoteFileInfo> remote, ICollection<string> currentFileNames,
            int graceDays, DateTime nowUtc)
        {
            List<RemoteFileInfo> stale = new List<RemoteFileInfo>();
            if (remote == null) return stale;

            HashSet<string> current = new HashSet<string>(currentFileNames ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            DateTime cutoff = nowUtc.AddDays(-Math.Max(0, graceDays));

            foreach (RemoteFileInfo file in remote)
            {
                if (file == null || file.IsDir || string.IsNullOrEmpty(file.Path)) continue;
                if (current.Contains(file.Path) || (file.Name != null && current.Contains(file.Name))) continue;
                if (!DateTime.TryParse(file.ModTime, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime modified))
                {
                    continue;
                }

                if (modified.ToUniversalTime() <= cutoff) stale.Add(file);
            }

            stale.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return stale;
        }

        /// <summary>
        /// File được xoá thật = giao của danh sách người dùng đã xác nhận với danh sách rác vừa quét lại ngay trước khi xoá
        /// (so theo Path). File đã xác nhận nhưng giờ không còn là rác (catalog mới dùng lại) bị bỏ; file mới thành rác nhưng
        /// chưa được xác nhận KHÔNG được thêm. Giữ thứ tự của danh sách đã xác nhận.
        /// </summary>
        public static List<RemoteFileInfo> IntersectConfirmedStale(IEnumerable<RemoteFileInfo> confirmed, IEnumerable<RemoteFileInfo> freshStale)
        {
            List<RemoteFileInfo> result = new List<RemoteFileInfo>();
            if (confirmed == null || freshStale == null) return result;

            HashSet<string> fresh = new HashSet<string>(StringComparer.Ordinal);
            foreach (RemoteFileInfo file in freshStale)
            {
                if (file != null && !string.IsNullOrEmpty(file.Path)) fresh.Add(file.Path);
            }

            HashSet<string> added = new HashSet<string>(StringComparer.Ordinal);
            foreach (RemoteFileInfo file in confirmed)
            {
                if (file == null || string.IsNullOrEmpty(file.Path)) continue;
                if (fresh.Contains(file.Path) && added.Add(file.Path)) result.Add(file);
            }

            return result;
        }

        /// <summary>Tên có ở cả local lẫn remote nhưng khác MD5, sắp theo tên. Remote thiếu MD5 cũng tính là xung đột.</summary>
        public static List<string> FindOverwriteConflicts(IDictionary<string, string> localMd5ByName,
            IDictionary<string, string> remoteMd5ByName)
        {
            List<string> conflicts = new List<string>();
            foreach (KeyValuePair<string, string> local in localMd5ByName)
            {
                if (!remoteMd5ByName.TryGetValue(local.Key, out string remoteMd5)) continue;
                if (string.IsNullOrEmpty(remoteMd5) ||
                    !string.Equals(local.Value, remoteMd5, System.StringComparison.OrdinalIgnoreCase))
                    conflicts.Add(local.Key);
            }

            conflicts.Sort(string.CompareOrdinal);
            return conflicts;
        }

        /// <summary>Phiên bản Unity build ra bundle, từ header "UnityFS\0" + uint32 + "5.x.x\0" + revision + "\0".</summary>
        public static string ParseUnityRevision(string header)
        {
            const string signature = "UnityFS\0";
            if (header == null || !header.StartsWith(signature, System.StringComparison.Ordinal)) return null;
            int start = header.IndexOf('\0', signature.Length + 4);
            if (start < 0) return null;
            int end = header.IndexOf('\0', start + 1);
            return end > start + 1 ? header.Substring(start + 1, end - start - 1) : null;
        }

        public static string ComputeMd5(string path) => ComputeHash(path, System.Security.Cryptography.MD5.Create());

        public static string ComputeSha256(string path) => ComputeHash(path, System.Security.Cryptography.SHA256.Create());

        /// <summary>
        /// MD5 của file trên kho. Kho chỉ cho SHA-256 (GitHub) thì so SHA-256 với file local: trùng là cùng nội dung nên cùng
        /// MD5, khác thì trả null (không biết MD5, tính là xung đột).
        /// </summary>
        public static string ResolveRemoteMd5(RemoteHashes hashes, string localPath, string localMd5)
        {
            if (!string.IsNullOrEmpty(hashes?.md5) || string.IsNullOrEmpty(hashes?.sha256)) return hashes?.md5;
            return string.Equals(hashes.sha256, ComputeSha256(localPath), StringComparison.OrdinalIgnoreCase) ? localMd5 : null;
        }

        private static string ComputeHash(string path, System.Security.Cryptography.HashAlgorithm algorithm)
        {
            using (algorithm)
            using (System.IO.FileStream stream = System.IO.File.OpenRead(path))
            {
                return System.BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>Custom Purge theo URL của Cloudflare nhận tối đa 30 URL mỗi lần.</summary>
        public static List<List<string>> BuildPurgeBatches(IList<string> urls, int batchSize = 30)
        {
            List<List<string>> batches = new List<List<string>>();
            if (urls == null || batchSize < 1) return batches;
            for (int i = 0; i < urls.Count; i += batchSize)
            {
                List<string> batch = new List<string>();
                for (int j = i; j < urls.Count && j < i + batchSize; j++) batch.Add(urls[j]);
                batches.Add(batch);
            }

            return batches;
        }
    }
}
