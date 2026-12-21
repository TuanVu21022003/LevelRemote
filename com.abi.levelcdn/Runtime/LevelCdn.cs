namespace Abi.LevelCdn
{
    /// <summary>
    /// Địa chỉ CDN của level. Host, prefix, bucket và tên remote lấy từ <see cref="LevelCdnSettings"/>; đây là chỗ DUY NHẤT
    /// ghép chúng thành URL / đường dẫn, runtime và editor dùng chung.
    /// Layout trên bucket: {prefix}/{Cheat|Release}/{Android|iOS}/.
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

        public static string BuildPublicBaseUrl(LevelCdnSettings settings, string variant, string platform)
        {
            return $"{settings.Host}/{settings.GamePrefix}/{variant}/{platform}";
        }

        public static string BuildCatalogUrl(LevelCdnSettings settings, string variant, string platform)
        {
            return $"{BuildPublicBaseUrl(settings, variant, platform)}/{CatalogFileName}";
        }

        /// <summary>Giá trị Remote.LoadPath của profile Addressables; [BuildTarget] do Addressables thay lúc build.</summary>
        public static string BuildRemoteLoadPath(LevelCdnSettings settings, string variant)
        {
            return $"{settings.Host}/{settings.GamePrefix}/{variant}/[BuildTarget]";
        }

        public static string BuildUploadPrefix(LevelCdnSettings settings, string variant)
        {
            return $"{settings.GamePrefix}/{variant}";
        }

        /// <summary>"remote:bucket" cho rclone.</summary>
        public static string BuildRemoteBucket(LevelCdnSettings settings)
        {
            return $"{settings.RcloneRemote}:{settings.BucketName}";
        }

        public static string BuildRemoteDest(LevelCdnSettings settings, string variant, string platform)
        {
            return $"{BuildRemoteBucket(settings)}/{BuildUploadPrefix(settings, variant)}/{platform}";
        }
    }
}
