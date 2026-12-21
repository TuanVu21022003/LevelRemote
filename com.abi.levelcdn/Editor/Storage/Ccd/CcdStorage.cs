using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Kho Unity Cloud Content Delivery. Mỗi lần upload hoặc dọn là một release mới của bucket.</summary>
    public sealed class CcdStorage : ILevelStorage
    {
        public const string StorageId = "unity-ccd";

        private readonly ICcdCredentialStore credentials;
        private readonly Func<CcdSettings, CcdCredentials, ICcdClient> createClient;

        public CcdStorage() : this(MachineCcdCredentialStore.Default, (settings, keys) => new CcdClient(settings, keys))
        {
        }

        public CcdStorage(ICcdCredentialStore credentials, Func<CcdSettings, CcdCredentials, ICcdClient> createClient)
        {
            this.credentials = credentials;
            this.createClient = createClient;
        }

        public string Id => StorageId;

        public string DisplayName => "Unity Cloud Content Delivery (CCD)";

        public string DownloadSourceId => CcdDownloadSource.SourceId;

        public bool NeedsPurgeAfterOverwrite => false;

        public bool CheckConfig(LevelCdnSettings settings, out string error)
        {
            error = settings.Ccd.IsConfigured
                ? null
                : "Kho CCD chưa có 'Project ID', 'Environment' hoặc 'Bucket ID'. Nhập trong Tools/Level CDN/Open Window.";
            return error == null;
        }

        public bool CheckMachine(LevelCdnSettings settings, out string error)
        {
            error = credentials.TryLoad(settings.Ccd.ProjectId, out _)
                ? null
                : "Máy này chưa có khoá service account cho CCD. Nhập ở phần 'Khoá truy cập kho'.";
            return error == null;
        }

        public string Describe(LevelStorageTarget target)
        {
            CcdSettings ccd = target.Settings.Ccd;
            return $"ccd:{ccd.EnvironmentName}/{ccd.BucketId}/{target.Folder} (badge {ccd.Badge})";
        }

        public ILevelUploadJob StartUpload(LevelStorageTarget target, string sourceDir, LevelUploadScope scope)
        {
            string folder = target.Folder;
            string badge = target.Settings.Ccd.Badge;
            return new TaskUploadJob(Run(target.Settings, client =>
                new CcdUploader(client, line => Debug.Log($"[LevelCdnUpload] {line}"))
                    .UploadAsync(sourceDir, folder, scope, badge, $"Level {folder}")),
                "Upload THẤT BẠI, bản mới chưa được phát hành");
        }

        public bool TryListFiles(LevelStorageTarget target, bool withMd5, out List<RemoteFileInfo> files, out string error)
        {
            files = new List<RemoteFileInfo>();
            if (!StorageTasks.TryWait(Run(target.Settings, client => client.ListEntriesAsync()), out List<CcdEntry> entries, out error)) return false;

            string prefix = target.Folder + "/";
            foreach (CcdEntry entry in entries)
            {
                // Entry chưa đủ nội dung là vết của một lần upload đứt giữa chừng: coi như chưa có.
                if (!entry.complete || !entry.path.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string name = entry.path.Substring(prefix.Length);
                if (name.Length == 0 || name.Contains("/")) continue;
                files.Add(new RemoteFileInfo
                {
                    Path = name,
                    Name = name,
                    Size = entry.content_size,
                    ModTime = entry.last_modified,
                    Hashes = new RemoteHashes { md5 = entry.content_hash },
                });
            }

            return true;
        }

        /// <summary>
        /// Đọc qua đúng URL công khai mà game dùng, không qua Management API: entry trong bucket có thể mới hơn release mà
        /// badge đang trỏ tới, còn việc dọn file phải so với bản người chơi thật sự thấy.
        /// </summary>
        public bool TryReadText(LevelStorageTarget target, string fileName, int maxBytes, out string text, out string error)
        {
            string folderUrl = LevelDownloadSources.Find(DownloadSourceId).BuildFolderUrl(target.Settings, target.Folder);
            return PublicUrlReader.TryRead($"{folderUrl}/{fileName}", maxBytes, out text, out error);
        }

        public bool DeleteFiles(LevelStorageTarget target, IReadOnlyList<RemoteFileInfo> files, out string output)
        {
            string folder = target.Folder;
            string badge = target.Settings.Ccd.Badge;
            List<string> names = files.Select(f => f.Path).ToList();
            bool ok = StorageTasks.TryWait(Run(target.Settings, client => new CcdUploader(client, _ => { }).DeleteAsync(folder, names, badge, $"Cleanup {folder}")),
                out string message, out string error);
            output = ok ? message : error;
            return ok;
        }

        /// <summary>Đọc thông tin bucket, để kiểm tra khoá và cấu hình.</summary>
        public bool TryGetBucket(LevelCdnSettings settings, out CcdBucket bucket, out string error)
        {
            return StorageTasks.TryWait(Run(settings, client => client.GetBucketAsync()), out bucket, out error);
        }

        private Task<T> Run<T>(LevelCdnSettings settings, Func<ICcdClient, Task<T>> action)
        {
            if (!credentials.TryLoad(settings.Ccd.ProjectId, out CcdCredentials keys))
            {
                return Task.FromException<T>(new InvalidOperationException("Máy này chưa có khoá service account cho CCD."));
            }

            // Chụp lại cấu hình trên luồng chính: asset có thể bị sửa trong lúc upload chạy nền.
            CcdSettings snapshot = JsonUtility.FromJson<CcdSettings>(JsonUtility.ToJson(settings.Ccd));
            return StorageTasks.Run(() => createClient(snapshot, keys), action);
        }
    }
}
