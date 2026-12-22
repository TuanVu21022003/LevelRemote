using UnityEngine;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Loại kho của bản 1.0. Chỉ còn để đọc asset cũ; từ 1.1 kho upload chọn bằng <see cref="LevelCdnSettings.uploadStorage"/>.
    /// </summary>
    public enum LevelCdnStorageProvider
    {
        /// <summary>Cloudflare R2: endpoint suy ra từ Account ID.</summary>
        CloudflareR2 = 0,

        /// <summary>Kho S3 tương thích bất kỳ: tự nhập endpoint.</summary>
        S3Compatible = 1,
    }

    /// <summary>
    /// Cấu hình của module, lưu thành asset trong một thư mục Resources (tool tự tạo ở Assets/Resources/) và commit vào git.
    /// Mọi giá trị ở đây đều công khai. Khoá bí mật (Access Key, Secret) KHÔNG nằm ở đây: tool chỉ ghi chúng
    /// trên máy build (rclone.conf, hoặc file khoá của CCD / GitHub trong thư mục người dùng).
    /// </summary>
    public class LevelCdnSettings : ScriptableObject
    {
        public const string ResourceName = "LevelCdnSettings";

        public const string StorageR2 = "r2";
        public const string StorageS3 = "s3";

        [Header("Tải về (game dùng lúc chạy)")]
        [Tooltip("Bật: bản build này KHÔNG lấy level từ server, chỉ chơi level bake. Tool build / upload vẫn dùng được bình thường.")]
        public bool disableRemoteLevels;

        [Tooltip("Id của nơi game tải level về (xem LevelDownloadSources). Trống = host.")]
        public string downloadSource = "";

        [Tooltip("Địa chỉ công khai của CDN, ví dụ https://cdn-mygame.example.com (không có dấu / ở cuối).")]
        public string host = "";

        [Tooltip("Thư mục gốc của game trên bucket, ví dụ MyGame. Level nằm ở {prefix}/{Cheat|Release}/{Android|iOS}/.")]
        public string gamePrefix = "";

        [Tooltip("Level từ 1 tới số này LUÔN chơi bản bake trong app, bỏ qua server (giữ tutorial khớp với code bản app). 0 = tắt.")]
        public int bakedOnlyMaxLevel = 2;

        [Header("Upload (chỉ tool editor dùng)")]
        [Tooltip("Id của kho nhận file upload. Trống = suy từ 'provider' của bản 1.0.")]
        public string uploadStorage = "";

        [HideInInspector]
        public LevelCdnStorageProvider provider = LevelCdnStorageProvider.CloudflareR2;

        [Tooltip("Tên bucket chứa level.")]
        public string bucketName = "";

        [Tooltip("Tên remote trong rclone.conf của máy. Mỗi game một remote riêng để không dùng nhầm token của game khác.")]
        public string rcloneRemote = "";

        [Tooltip("Chỉ với S3 tương thích: endpoint của kho, ví dụ https://s3.ap-southeast-1.amazonaws.com.")]
        public string s3Endpoint = "";

        [Tooltip("Chỉ với S3 tương thích: region của bucket, ví dụ ap-southeast-1. Để trống nếu kho không cần.")]
        public string s3Region = "";

        [Header("Unity Cloud Content Delivery")]
        public CcdSettings ccd = new CcdSettings();

        [Header("GitHub Releases")]
        public GitHubSettings gitHub = new GitHubSettings();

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

        public CcdSettings Ccd => ccd ?? (ccd = new CcdSettings());

        public GitHubSettings GitHub => gitHub ?? (gitHub = new GitHubSettings());

        /// <summary>Id nơi tải về; asset của bản 1.0 chưa có trường này thì dùng host như cũ.</summary>
        public string DownloadSourceId => string.IsNullOrWhiteSpace(downloadSource) ? HostDownloadSource.SourceId : downloadSource.Trim();

        /// <summary>Id kho upload; asset của bản 1.0 chưa có trường này thì lấy theo provider.</summary>
        public string UploadStorageId => !string.IsNullOrWhiteSpace(uploadStorage) ? uploadStorage.Trim()
            : provider == LevelCdnStorageProvider.S3Compatible ? StorageS3 : StorageR2;

        /// <summary>Nơi game tải level; null khi id trong settings không khớp nơi nào đã đăng ký.</summary>
        public ILevelDownloadSource DownloadSource => LevelDownloadSources.Find(DownloadSourceId);

        /// <summary>Đủ thông tin để game nạp catalog từ nơi tải đang chọn.</summary>
        public bool IsRuntimeConfigured
        {
            get
            {
                ILevelDownloadSource source = DownloadSource;
                return GamePrefix.Length > 0 && source != null && source.IsConfigured(this);
            }
        }

        /// <summary>
        /// Game có nạp level từ server lúc chạy không: đủ cấu hình và không bị tắt bằng <see cref="disableRemoteLevels"/>.
        /// Tool editor không hỏi cờ này, nên tắt ở đây vẫn build và upload level được.
        /// </summary>
        public bool IsRuntimeEnabled => !disableRemoteLevels && IsRuntimeConfigured;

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
