namespace Abi.LevelCdn
{
    /// <summary>
    /// Tải từ Unity Cloud Content Delivery qua Client API, theo badge. Cùng dạng URL mà Addressables dùng cho CCD: đường dẫn
    /// file nằm sau "?path=", nên nối "/{tên file}" vào cuối vẫn ra URL đúng.
    /// </summary>
    public sealed class CcdDownloadSource : ILevelDownloadSource
    {
        public const string SourceId = "unity-ccd";

        public string Id => SourceId;

        public string DisplayName => "Unity Cloud Content Delivery (CCD)";

        public bool IsConfigured(LevelCdnSettings settings) => settings.Ccd.IsConfigured;

        public string BuildFolderUrl(LevelCdnSettings settings, string folder)
        {
            CcdSettings ccd = settings.Ccd;
            return $"https://{ccd.ProjectId}.client-api.unity3dusercontent.com/client_api/v1/environments/{ccd.EnvironmentName}" +
                   $"/buckets/{ccd.BucketId}/release_by_badge/{ccd.Badge}/entry_by_path/content/?path={folder}";
        }
    }
}
