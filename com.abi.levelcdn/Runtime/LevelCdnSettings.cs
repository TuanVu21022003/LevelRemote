using UnityEngine;

namespace Abi.LevelCdn
{
    /// <summary>Loại kho lưu trữ mà rclone đẩy level lên. Chỉ tool editor dùng.</summary>
    public enum LevelCdnStorageProvider
    {
        /// <summary>Cloudflare R2: endpoint suy ra từ Account ID.</summary>
        CloudflareR2 = 0,

        /// <summary>Kho S3 tương thích bất kỳ: tự nhập endpoint.</summary>
        S3Compatible = 1,
    }

    /// <summary>
    /// Cấu hình của module, lưu thành asset trong một thư mục Resources (tool tự tạo ở Assets/Resources/) và commit vào git.
    /// Mọi giá trị ở đây đều công khai. Khoá bí mật (Access Key, Secret) KHÔNG nằm ở đây: tool chỉ ghi chúng vào
    /// rclone.conf của máy.
    /// </summary>
    public class LevelCdnSettings : ScriptableObject
    {
        public const string ResourceName = "LevelCdnSettings";

        [Header("CDN (game dùng lúc chạy)")]
        [Tooltip("Địa chỉ công khai của CDN, ví dụ https://cdn-mygame.example.com (không có dấu / ở cuối).")]
        public string host = "";

        [Tooltip("Thư mục gốc của game trên bucket, ví dụ MyGame. Level nằm ở {prefix}/{Cheat|Release}/{Android|iOS}/.")]
        public string gamePrefix = "";

        [Tooltip("Level từ 1 tới số này LUÔN chơi bản bake trong app, bỏ qua server (giữ tutorial khớp với code bản app). 0 = tắt.")]
        public int bakedOnlyMaxLevel = 2;

        [Header("Upload (chỉ tool editor dùng)")]
        public LevelCdnStorageProvider provider = LevelCdnStorageProvider.CloudflareR2;

        [Tooltip("Tên bucket chứa level.")]
        public string bucketName = "";

        [Tooltip("Tên remote trong rclone.conf của máy. Mỗi game một remote riêng để không dùng nhầm token của game khác.")]
        public string rcloneRemote = "";

        [Tooltip("Chỉ với S3 tương thích: endpoint của kho, ví dụ https://s3.ap-southeast-1.amazonaws.com.")]
        public string s3Endpoint = "";

        [Tooltip("Chỉ với S3 tương thích: region của bucket, ví dụ ap-southeast-1. Để trống nếu kho không cần.")]
        public string s3Region = "";

        [Tooltip("Thư mục chứa file Level_{n} của game, ví dụ Assets/_Game/TextAssets/NewLevel/Encrypt/ANDROID.")]
        public string levelFolder = "";

        [Tooltip("Tuỳ chọn: thư mục chứa các bộ level test, mỗi bộ một thư mục con {Version}/Level_{n}. Để trống nếu không dùng.")]
        public string testLevelFolder = "";

        public string Host => (host ?? "").Trim().TrimEnd('/');

        public string GamePrefix => (gamePrefix ?? "").Trim().Trim('/');

        public string BucketName => (bucketName ?? "").Trim();

        public string RcloneRemote => (rcloneRemote ?? "").Trim().TrimEnd(':');

        public string LevelFolder => (levelFolder ?? "").Trim().Replace('\\', '/').TrimEnd('/');

        public string TestLevelFolder => (testLevelFolder ?? "").Trim().Replace('\\', '/').TrimEnd('/');

        /// <summary>Đủ thông tin để game nạp catalog từ CDN.</summary>
        public bool IsRuntimeConfigured => Host.Length > 0 && GamePrefix.Length > 0;

        /// <summary>Đủ thông tin để tool upload.</summary>
        public bool IsUploadConfigured => IsRuntimeConfigured && BucketName.Length > 0 && RcloneRemote.Length > 0;

        private static LevelCdnSettings cached;

        /// <summary>Asset cấu hình; null khi game chưa tạo (module khi đó không hoạt động, game chơi level bake).</summary>
        public static LevelCdnSettings Instance
        {
            get
            {
                if (cached == null) cached = Resources.Load<LevelCdnSettings>(ResourceName);
                return cached;
            }
        }

        public static void ResetCache() => cached = null;
    }
}
