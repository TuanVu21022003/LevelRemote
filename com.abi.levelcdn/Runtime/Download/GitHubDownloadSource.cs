namespace Abi.LevelCdn
{
    /// <summary>Tải từ GitHub Releases của một repo public. GitHub redirect sang nơi chứa file thật.</summary>
    public sealed class GitHubDownloadSource : ILevelDownloadSource
    {
        public const string SourceId = "github-releases";

        public string Id => SourceId;

        public string DisplayName => "GitHub Releases";

        public bool IsConfigured(LevelCdnSettings settings) => settings.GitHub.IsConfigured;

        public string BuildFolderUrl(LevelCdnSettings settings, string folder)
        {
            return $"https://github.com/{settings.GitHub.Repository}/releases/download/{GitHubSettings.BuildTag(folder)}";
        }
    }
}
