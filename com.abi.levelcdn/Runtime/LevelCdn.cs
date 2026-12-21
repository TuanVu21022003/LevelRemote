namespace Abi.LevelCdn
{
    /// <summary>
    /// Địa chỉ của level trên kho. Đây là chỗ DUY NHẤT quyết định layout {prefix}/{Cheat|Release}/{Android|iOS}/, runtime và
    /// editor dùng chung, mọi kho dùng chung. Phần đứng trước layout do <see cref="ILevelDownloadSource"/> (tải về) hoặc
    /// ILevelStorage trong Editor (upload) quyết định.
    /// </summary>
    public static class LevelCdn
    {
#if CHEAT_ONLY && RELEASE_ONLY
#error CHEAT_ONLY va RELEASE_ONLY khong duoc cung bat: ban Release se doc nham thu muc CDN cua ban Cheat.
#endif

        public const string CatalogVersion = "levels";
        public const string CatalogFileName = "catalog_" + CatalogVersion + ".bin";
        public const string CatalogHashFileName = "catalog_" + CatalogVersion + ".hash";
        public const string VariantCheat = "Cheat";
        public const string VariantRelease = "Release";

#if CHEAT_ONLY
        public const string Variant = VariantCheat;
#else
        public const string Variant = VariantRelease;
#endif

#if UNITY_IOS
        public const string Platform = "iOS";
#else
        public const string Platform = "Android";
#endif

        /// <summary>URL catalog mà bản app này nạp; "" khi chưa cấu hình.</summary>
        public static string CatalogUrl
        {
            get
            {
                LevelCdnSettings settings = LevelCdnSettings.Instance;
                return settings != null && settings.IsRuntimeConfigured ? BuildCatalogUrl(settings, Variant, Platform) : "";
            }
        }

        /// <summary>Thư mục level trên kho: {prefix}/{variant}/{platform}.</summary>
        public static string BuildFolder(LevelCdnSettings settings, string variant, string platform)
        {
            return $"{settings.GamePrefix}/{variant}/{platform}";
        }

        /// <summary>URL công khai của thư mục level; "" khi nơi tải trong settings không tồn tại.</summary>
        public static string BuildPublicBaseUrl(LevelCdnSettings settings, string variant, string platform)
        {
            ILevelDownloadSource source = settings.DownloadSource;
            return source != null ? source.BuildFolderUrl(settings, BuildFolder(settings, variant, platform)) : "";
        }

        public static string BuildCatalogUrl(LevelCdnSettings settings, string variant, string platform)
        {
            return $"{BuildPublicBaseUrl(settings, variant, platform)}/{CatalogFileName}";
        }

        /// <summary>
        /// Giá trị Remote.LoadPath của profile Addressables; [BuildTarget] do Addressables thay lúc build. Giá trị này được ghi
        /// CỨNG vào catalog: đổi nơi tải thì phải build lại level.
        /// </summary>
        public static string BuildRemoteLoadPath(LevelCdnSettings settings, string variant)
        {
            return BuildPublicBaseUrl(settings, variant, "[BuildTarget]");
        }
    }
}
