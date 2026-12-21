using UnityEngine.ResourceManagement.ResourceLocations;

namespace Abi.LevelCdn
{
    /// <summary>Tên nguồn của level lấy từ server, ghi vào log.</summary>
    public static class LevelSource
    {
        public const string Cdn = "cdn";
        public const string TestPrefix = "test:";
    }

    /// <summary>
    /// Yêu cầu nạp một level. Level = số hiển thị cho người chơi, SourceLevel = level thật dùng để nạp nội dung
    /// (khác nhau khi game đã vượt max và đang mượn level cũ).
    /// </summary>
    public readonly struct LevelRequest
    {
        public readonly int Level;
        public readonly int SourceLevel;

        public LevelRequest(int level, int sourceLevel)
        {
            Level = level;
            SourceLevel = sourceLevel;
        }

        public string Address => LevelAddress.GetLevelAddress(SourceLevel);

        /// <summary>Bộ test thay level theo SỐ; level đang mượn nội dung thì không áp bộ test.</summary>
        public bool AllowTest => Level == SourceLevel;

        public bool IsValid => SourceLevel >= 1;
    }

    /// <summary>Kết quả tra một level: bản trên CDN (catalog level) và bản bake trong app (do game giữ).</summary>
    public readonly struct LevelLocation
    {
        /// <summary>Location trong catalog level trên CDN; null nếu catalog chưa nạp hoặc không có address.</summary>
        public readonly IResourceLocation Remote;

        /// <summary>Bản build có sẵn level này (game tự nạp, module không đụng tới).</summary>
        public readonly bool HasBaked;

        /// <summary>Bundle remote đã nằm trong cache máy, load không cần mạng.</summary>
        public readonly bool RemoteCached;

        private readonly string testVersion;

        public LevelLocation(IResourceLocation remote, bool hasBaked, bool remoteCached, string testVersion)
        {
            Remote = remote;
            HasBaked = hasBaked;
            RemoteCached = remoteCached;
            this.testVersion = testVersion;
        }

        /// <summary>Tên bộ test của location này; "" = level production.</summary>
        public string TestVersion => testVersion ?? "";

        public bool HasAny => Remote != null || HasBaked;

        /// <summary>Chơi được NGAY, không cần mạng.</summary>
        public bool IsReadyOffline => RemoteCached || HasBaked;

        /// <summary>
        /// Có dùng bản server không. Thứ tự ưu tiên: bản server đã tải, rồi bản bake, rồi bản server phải tải
        /// (chỉ khi app không có bản bake).
        /// </summary>
        public bool UseRemote => Remote != null && (RemoteCached || !HasBaked);

        public string RemoteSource => TestVersion.Length > 0 ? LevelSource.TestPrefix + TestVersion : LevelSource.Cdn;
    }
}
