using System;
using Abi.Levels;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Scripting;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Chỗ module cắm vào game. Tự đăng ký vào <see cref="LevelRemote"/> lúc khởi động, game không cần gọi gì.
    /// Chưa có asset LevelCdnSettings (hoặc chưa nhập prefix và nơi tải về) thì KHÔNG đăng ký: game chơi level bake như khi
    /// chưa cài module. Mọi hàm ở đây nuốt exception, vì một lỗi của CDN không được làm hỏng luồng vào level của game.
    /// </summary>
    public sealed class LevelCdnRemote : ILevelRemote
    {
        private static readonly LevelCdnRemote Instance = new LevelCdnRemote();

        public string Name => "level-cdn";

        // Chạy trước BeforeSceneLoad: xoá static còn sống từ phiên Play trước (Enter Play Mode không reload domain).
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            LevelRemote.Unregister(Instance);
            LevelCdnSettings.ResetCache();
            LevelCatalog.ResetState();
            LevelCdnProvider.ResetState();
        }

        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterOnBoot()
        {
            LevelCdnSettings settings = LevelCdnSettings.Instance;
            if (settings != null && settings.disableRemoteLevels)
            {
                Debug.Log("[LevelCdn] Đang tắt tải level từ server (LevelCdnSettings): game dùng level bake.");
                return;
            }

            if (settings == null || !settings.IsRuntimeConfigured)
            {
                Debug.Log("[LevelCdn] Chưa cấu hình (thiếu asset LevelCdnSettings, prefix, hoặc thông tin nơi tải về): game dùng level bake.");
                return;
            }

            LevelRemote.Register(Instance);
        }

        public async UniTask WaitReadyForFirstLevelAsync()
        {
            try
            {
                await LevelCdnProvider.PrepareForFirstLevelAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] WaitReadyForFirstLevel lỗi: {e.Message}");
            }
        }

        public void StartBootSync(int currentLevel)
        {
            try
            {
                LevelCdnProvider.StartBootSync(Mathf.Max(1, currentLevel));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] StartBootSync lỗi: {e.Message}");
            }
        }

        public async UniTask<bool> EnsureReadyAsync(int level, int sourceLevel, bool waitForRemote, Action<LevelRemotePhase> onPhase)
        {
            try
            {
                return await LevelCdnProvider.EnsureReadyAsync(new LevelRequest(level, sourceLevel), waitForRemote, onPhase);
            }
            catch (Exception e)
            {
                // Gate hỏng thì không được khoá level mà app đã có sẵn.
                Debug.LogWarning($"[LevelCdn] EnsureReady level {level} lỗi: {e.Message}");
                ILevelHost host = LevelRemote.Host;
                return host == null || host.HasBakedLevel(sourceLevel);
            }
        }

        public async UniTask<LevelRemoteText> LoadLevelTextAsync(int level, int sourceLevel)
        {
            try
            {
                return await LevelCdnProvider.LoadLevelTextAsync(new LevelRequest(level, sourceLevel));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] LoadLevelText level {level} lỗi, game dùng bản bake: {e.Message}");
                return default;
            }
        }

        public LevelRemoteText GetLevelText(int level, int sourceLevel)
        {
            try
            {
                return LevelCdnProvider.GetLevelText(new LevelRequest(level, sourceLevel));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] GetLevelText level {level} lỗi, game dùng bản bake: {e.Message}");
                return default;
            }
        }

        public void PrefetchUpcoming(int level)
        {
            try
            {
                LevelCdnProvider.PrefetchUpcoming(Mathf.Max(1, level));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] PrefetchUpcoming lỗi: {e.Message}");
            }
        }

        public void CheckForUpdate(bool force)
        {
            if (LevelCdnProvider.IsPassive) return;
            LevelCatalog.CheckForUpdateAsync(force).Forget();
        }
    }
}
