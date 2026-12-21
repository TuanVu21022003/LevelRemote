using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Kho nói chuyện qua rclone. R2 và S3 chỉ khác nhau ở cách tạo remote (form nhập khoá); mọi thao tác trên file giống hệt.
    /// </summary>
    public abstract class RcloneStorage : ILevelStorage
    {
        public abstract string Id { get; }

        public abstract string DisplayName { get; }

        public string DownloadSourceId => HostDownloadSource.SourceId;

        public bool NeedsPurgeAfterOverwrite => true;

        public bool CheckConfig(LevelCdnSettings settings, out string error)
        {
            error = settings.BucketName.Length > 0 && settings.RcloneRemote.Length > 0
                ? null
                : $"Kho {DisplayName} chưa có 'Bucket' hoặc 'rclone remote'. Nhập trong Tools/Level CDN/Open Window.";
            return error == null;
        }

        public bool CheckMachine(LevelCdnSettings settings, out string error)
        {
            error = !RcloneRemotes.IsInstalled
                ? "Chưa tìm thấy rclone trên máy. Mở phần 'Khoá truy cập kho' trong cửa sổ Level CDN để cài."
                : !RcloneRemotes.IsConfigured(settings.RcloneRemote)
                    ? $"rclone trên máy chưa có remote '{settings.RcloneRemote}'. Nhập khoá ở phần 'Khoá truy cập kho'."
                    : null;
            return error == null;
        }

        /// <summary>"remote:bucket" cho rclone.</summary>
        public static string BucketPath(LevelCdnSettings settings) => $"{settings.RcloneRemote}:{settings.BucketName}";

        /// <summary>"remote:bucket/{prefix}/{variant}/{platform}" cho rclone.</summary>
        public static string RemotePath(LevelStorageTarget target) => $"{BucketPath(target.Settings)}/{target.Folder}";

        public string Describe(LevelStorageTarget target) => RemotePath(target);

        public ILevelUploadJob StartUpload(LevelStorageTarget target, string sourceDir, LevelUploadScope scope)
        {
            return new RcloneUploadJob(RcloneUploadSteps.Build(sourceDir, RemotePath(target), scope));
        }

        [Serializable]
        private class FileList
        {
            public RemoteFileInfo[] items;
        }

        public bool TryListFiles(LevelStorageTarget target, bool withMd5, out List<RemoteFileInfo> files, out string error)
        {
            files = new List<RemoteFileInfo>();
            error = null;
            string hashArgs = withMd5 ? " --hash --hash-type md5" : "";
            if (!RcloneRunner.RunSplit($"lsjson \"{RemotePath(target)}\" --files-only{hashArgs}", out string stdout, out string stderr, 60000))
            {
                error = string.IsNullOrEmpty(stderr) ? stdout : stderr;
                return false;
            }

            string json = stdout.Trim();
            if (string.IsNullOrEmpty(json) || json == "[]") return true;

            try
            {
                FileList list = JsonUtility.FromJson<FileList>("{\"items\":" + json + "}");
                if (list?.items != null) files.AddRange(list.items.Where(f => f != null && !f.IsDir && !string.IsNullOrEmpty(f.Path)));
                return true;
            }
            catch (Exception e)
            {
                error = $"Không parse được output lsjson: {e.Message}";
                return false;
            }
        }

        public bool TryReadText(LevelStorageTarget target, string fileName, int maxBytes, out string text, out string error)
        {
            string count = maxBytes > 0 ? $"--count {maxBytes} " : "";
            return RcloneRunner.RunSplit($"cat {count}\"{RemotePath(target)}/{fileName}\"", out text, out error, 60000);
        }

        public bool DeleteFiles(LevelStorageTarget target, IReadOnlyList<RemoteFileInfo> files, out string output)
        {
            string listPath = Path.Combine(Path.GetTempPath(), $"levelcdn_cleanup_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            File.WriteAllLines(listPath, files.Select(f => f.Path));
            try
            {
                return RcloneRunner.Run($"delete \"{RemotePath(target)}\" --files-from \"{listPath}\" -v", out output, 300000);
            }
            finally
            {
                try
                {
                    File.Delete(listPath);
                }
                catch
                {
                    // file tạm, hệ điều hành tự dọn
                }
            }
        }
    }

    public sealed class CloudflareR2Storage : RcloneStorage
    {
        public override string Id => LevelCdnSettings.StorageR2;

        public override string DisplayName => "Cloudflare R2";
    }

    public sealed class S3Storage : RcloneStorage
    {
        public override string Id => LevelCdnSettings.StorageS3;

        public override string DisplayName => "S3 tương thích";
    }
}
