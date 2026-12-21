using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Abi.Levels
{
    /// <summary>
    /// Điểm nối duy nhất giữa game và module lấy level từ server.
    ///
    /// Game gọi <see cref="Current"/> ở các cổng nối (boot, trước khi vào level, lúc nạp level, lúc về Home) mà không cần
    /// kiểm tra gì: chưa có module nào đăng ký thì Current là bản rỗng, mọi lệnh gọi xong ngay và game chơi level bake.
    /// Module tự đăng ký lúc khởi động qua <see cref="Register"/>; game không bao giờ nhắc tên module.
    /// </summary>
    public static class LevelRemote
    {
        private static readonly ILevelRemote Null = new NullLevelRemote();
        private static ILevelRemote current = Null;

        /// <summary>Module đang hoạt động; không bao giờ null.</summary>
        public static ILevelRemote Current => current;

        /// <summary>Có module thật đang đăng ký không (false = đang dùng bản rỗng).</summary>
        public static bool HasModule => !ReferenceEquals(current, Null);

        /// <summary>Thông tin của game; null khi game chưa đăng ký.</summary>
        public static ILevelHost Host { get; private set; }

        public static void SetHost(ILevelHost host)
        {
            Host = host;
        }

        /// <summary>Module gọi lúc khởi động. Đăng ký sau thay bản đăng ký trước.</summary>
        public static void Register(ILevelRemote remote)
        {
            if (remote == null) return;
            if (HasModule && !ReferenceEquals(current, remote))
            {
                Debug.LogWarning($"[LevelRemote] '{remote.Name}' thay cho '{current.Name}' đã đăng ký trước đó.");
            }

            current = remote;
        }

        /// <summary>Gỡ module; chỉ có tác dụng khi đó đúng là module đang đăng ký.</summary>
        public static void Unregister(ILevelRemote remote)
        {
            if (ReferenceEquals(current, remote)) current = Null;
        }

        private sealed class NullLevelRemote : ILevelRemote
        {
            public string Name => "none";

            public UniTask WaitReadyForFirstLevelAsync() => UniTask.CompletedTask;

            public void StartBootSync(int currentLevel)
            {
            }

            public UniTask<bool> EnsureReadyAsync(int level, int sourceLevel, bool waitForRemote, Action<LevelRemotePhase> onPhase)
            {
                return UniTask.FromResult(true);
            }

            public UniTask<LevelRemoteText> LoadLevelTextAsync(int level, int sourceLevel)
            {
                return UniTask.FromResult(default(LevelRemoteText));
            }

            public LevelRemoteText GetLevelText(int level, int sourceLevel) => default;

            public void PrefetchUpcoming(int level)
            {
            }

            public void CheckForUpdate(bool force)
            {
            }
        }
    }
}
