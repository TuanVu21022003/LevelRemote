using System;
using Cysharp.Threading.Tasks;

namespace Abi.Levels
{
    /// <summary>Cổng level đang làm gì, để UI hiện loading phù hợp.</summary>
    public enum LevelRemotePhase
    {
        Idle,
        Waiting,
        Downloading,
    }

    /// <summary>
    /// Nội dung level lấy từ server. <see cref="HasText"/> = false nghĩa là "server không có gì dùng được": game chơi bản
    /// bake của mình. Text vẫn ở dạng file gốc (mã hoá hay JSON thường); game tự giải mã.
    /// </summary>
    public readonly struct LevelRemoteText
    {
        public readonly string Text;

        /// <summary>Tên nguồn để ghi log, ví dụ "cdn" hoặc "test:VersionA".</summary>
        public readonly string Source;

        public LevelRemoteText(string text, string source)
        {
            Text = text;
            Source = source ?? "";
        }

        public bool HasText => !string.IsNullOrEmpty(Text);
    }

    /// <summary>
    /// Việc một module lấy level từ server phải làm được. Game chỉ gọi qua <see cref="LevelRemote.Current"/> và không biết
    /// module nào đứng sau. Mọi hàm đều KHÔNG được ném exception ra ngoài và không được chặn người chơi khi server hỏng.
    ///
    /// level = số hiển thị cho người chơi; sourceLevel = level thật dùng để lấy nội dung (khác nhau khi game mượn level cũ).
    /// </summary>
    public interface ILevelRemote
    {
        /// <summary>Tên module, chỉ để ghi log.</summary>
        string Name { get; }

        /// <summary>Gọi trong màn loading lúc mở app: đợi tải xong level mới, có giới hạn thời gian, hết giờ thì thôi.</summary>
        UniTask WaitReadyForFirstLevelAsync();

        /// <summary>Gọi một lần lúc mở app: tải nền những gì quanh level hiện tại.</summary>
        void StartBootSync(int currentLevel);

        /// <summary>
        /// Gọi TRƯỚC khi vào level. true = level đã chơi được (bản bake hoặc bản server đã nằm trên máy).
        /// false = level không có ở đâu cả và không tải được. onPhase luôn kết thúc bằng Idle.
        /// </summary>
        UniTask<bool> EnsureReadyAsync(int level, int sourceLevel, bool waitForRemote, Action<LevelRemotePhase> onPhase);

        /// <summary>Lấy nội dung level từ server nếu có bản dùng được; không thì trả struct rỗng.</summary>
        UniTask<LevelRemoteText> LoadLevelTextAsync(int level, int sourceLevel);

        /// <summary>
        /// Như <see cref="LoadLevelTextAsync"/> nhưng trả ngay, chỉ đọc bản đã tải về máy và không gọi mạng. Gọi được ở
        /// bất kỳ đâu sau màn loading; server không có hoặc chưa tải xong thì trả struct rỗng.
        /// </summary>
        LevelRemoteText GetLevelText(int level, int sourceLevel);

        /// <summary>Gọi sau mỗi lần nạp level: tải nền phần sắp chơi tới.</summary>
        void PrefetchUpcoming(int level);

        /// <summary>Gọi mỗi lần về Home: kiểm tra server có bản level mới không. force = true bỏ qua giãn cách.</summary>
        void CheckForUpdate(bool force);
    }

    /// <summary>
    /// Những gì module cần biết về game. Game cài interface này MỘT lần và đăng ký qua <see cref="LevelRemote.SetHost"/>.
    /// Phải dùng được cả ngoài Play mode: tool editor của module gọi <see cref="BakedMaxLevel"/> và <see cref="IsPlayable"/>.
    /// </summary>
    public interface ILevelHost
    {
        /// <summary>Level người chơi đang ở (bắt đầu từ 1).</summary>
        int CurrentLevel { get; }

        /// <summary>Level lớn nhất có sẵn trong bản build.</summary>
        int BakedMaxLevel { get; }

        /// <summary>Bản build có sẵn nội dung của level này không.</summary>
        bool HasBakedLevel(int sourceLevel);

        /// <summary>Text này có giải mã ra được một level chơi được không. Không được ném exception.</summary>
        bool IsPlayable(string levelText);

        /// <summary>Remote Config đã đọc xong chưa. Game không dùng Remote Config thì trả true.</summary>
        bool IsRemoteConfigLoaded { get; }

        /// <summary>Tên bộ level test mà Remote Config đang bật; "" = không bật bộ nào.</summary>
        string RemoteTestVersion { get; }
    }
}
