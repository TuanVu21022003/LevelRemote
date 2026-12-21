namespace Abi.LevelCdn
{
    /// <summary>Tải qua một host công khai: domain gắn với bucket R2 / S3, hoặc CDN bất kỳ đứng trước kho.</summary>
    public sealed class HostDownloadSource : ILevelDownloadSource
    {
        public const string SourceId = "host";

        public string Id => SourceId;

        public string DisplayName => "Host công khai (R2, S3, CDN khác)";

        public bool IsConfigured(LevelCdnSettings settings) => settings.Host.Length > 0;

        public string BuildFolderUrl(LevelCdnSettings settings, string folder) => $"{settings.Host}/{folder}";
    }
}
