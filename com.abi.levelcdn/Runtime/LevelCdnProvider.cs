using System;
using System.Collections.Generic;
using Abi.Levels;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Lấy level từ CDN qua một catalog Addressables riêng (xem <see cref="LevelCatalog"/>). CDN mirror toàn bộ level, pack
    /// theo chunk (label lvl_{n}); bundle tên theo hash nên chỉ chunk đổi mới phải tải lại.
    ///
    /// Bản bake do GAME giữ và tự nạp; module chỉ hỏi game "có bản bake không" qua ILevelHost. Quy tắc chọn bản: bản server
    /// đã tải về, rồi bản bake, rồi bản server chưa tải (chỉ với level app không có). Các level đầu (LevelSourceRule)
    /// luôn chơi bản bake. Trong Editor, khi chưa bật "nạp catalog CDN", module đứng ngoài và game chơi level của mình.
    /// </summary>
    public static class LevelCdnProvider
    {
        public const float BootRemoteWaitSeconds = 10f;
        public const float GateRemoteWaitSeconds = 3f;
        public const float GateTestDownloadSeconds = 10f;

        // Màn loading lúc mở app đợi tối đa chừng này để tải xong level. Không có gì mới thì chỉ mất một lượt hỏi .hash; mạng
        // chậm hay CDN hỏng thì hết giờ là vào game, phần còn lại tải tiếp ở nền.
        public const float FirstLevelWaitSeconds = 5f;

        // Số lượt tải đang chặn người chơi; sync nền nhường băng thông bằng cách dừng giữa các chunk.
        private static int gateDownloadCount;
        private static bool syncRunning;
        private static bool syncRequested;
        private static bool initialized;
        private static bool loadBusy;
        private static string reportedMissingVersion;

        // Prefetch cùng một label đang chạy thì dùng chung task, không tải trùng.
        private static readonly Dictionary<string, UniTask> prefetchInFlight = new Dictionary<string, UniTask>();

        // Text đã đọc ra khỏi gói, theo address, để hỏi lại cùng một level không phải mở gói lần nữa. Bỏ hết khi đổi catalog.
        private static readonly Dictionary<string, string> readTexts = new Dictionary<string, string>();
        private static IResourceLocator readTextsLocator;

        internal static void ResetState()
        {
            readTexts.Clear();
            readTextsLocator = null;
            gateDownloadCount = 0;
            syncRunning = false;
            syncRequested = false;
            initialized = false;
            loadBusy = false;
            reportedMissingVersion = null;
            prefetchInFlight.Clear();
        }

        /// <summary>
        /// Module có đang đứng ngoài không: Editor chưa bật "nạp catalog CDN", hoặc game chưa đăng ký ILevelHost. Khi đứng
        /// ngoài, mọi lệnh gọi trả "không có gì từ server" và game chơi level bake.
        /// </summary>
        public static bool IsPassive
        {
            get
            {
#if UNITY_EDITOR
                if (!LevelCatalog.EditorCdnEnabled) return true;
#endif
                return LevelRemote.Host == null;
            }
        }

        private static bool IsOnline => Application.internetReachability != NetworkReachability.NotReachable;

        private static bool IsRemoteConfigRead
        {
            get
            {
                ILevelHost host = LevelRemote.Host;
                return host == null || host.IsRemoteConfigLoaded;
            }
        }

        private static bool HasBaked(int sourceLevel)
        {
            ILevelHost host = LevelRemote.Host;
            return host != null && host.HasBakedLevel(sourceLevel);
        }

        private static bool IsBakedOnly(int sourceLevel)
        {
            LevelCdnSettings settings = LevelCdnSettings.Instance;
            int max = settings != null ? settings.bakedOnlyMaxLevel : 0;
            return LevelSourceRule.IsBakedOnly(sourceLevel, max) && HasBaked(sourceLevel);
        }

        private static string GetTestVersionFor(LevelRequest request)
        {
            return request.AllowTest ? LevelTestSelector.ActiveVersion : "";
        }

        // ================== RESOLVE ==================

        /// <summary>
        /// Tra level trên catalog CDN, đã tính bộ test: chỉ dùng bản test khi chunk test đã tải về; chưa thì trả bản gốc
        /// và tải nền chunk test.
        /// </summary>
        public static async UniTask<LevelLocation> ResolveAsync(LevelRequest request)
        {
            if (!request.IsValid) return default;
            if (IsBakedOnly(request.SourceLevel)) return new LevelLocation(null, true, false, "");

            string version = GetTestVersionFor(request);
            if (version.Length > 0)
            {
                LevelLocation test = await LocateAsync(LevelAddress.GetTestAddress(request.SourceLevel, version), request.SourceLevel, version);
                if (test.RemoteCached) return test;
                if (test.Remote != null) PrefetchChunkAsync(LevelAddress.GetTestLabel(version)).Forget();
            }

            return await LocateAsync(request.Address, request.SourceLevel, "");
        }

        private static async UniTask<LevelLocation> LocateAsync(string address, int sourceLevel, string testVersion)
        {
            await EnsureInitializedAsync();
            IResourceLocation remote = LevelCatalog.TryLocate(address);
            // Bộ test chỉ có trên CDN: bản bake của game không thay được cho một level test.
            bool baked = string.IsNullOrEmpty(testVersion) && HasBaked(sourceLevel);
            bool cached = remote != null && await GetDownloadSizeAsync(remote) == 0;
            return new LevelLocation(remote, baked, cached, testVersion);
        }

        private static async UniTask EnsureInitializedAsync()
        {
            if (initialized) return;
            AsyncOperationHandle<IResourceLocator> handle = Addressables.InitializeAsync(false);
            try
            {
                await handle.ToUniTask();
            }
            catch (Exception e)
            {
                Debug.LogError($"[LevelCdn] Addressables init failed: {e.Message}");
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }

            initialized = true;
        }

        // ================== LOAD ==================

        /// <summary>
        /// Lấy text level từ server theo quy tắc chọn bản. Struct rỗng = game dùng bản bake (server không có, chưa tải về,
        /// hoặc bản server hỏng). Server có bản chưa tải mà app đã có bản bake thì tải nền cho lần sau.
        /// </summary>
        public static async UniTask<LevelRemoteText> LoadLevelTextAsync(LevelRequest request)
        {
            if (!request.IsValid || IsPassive) return default;

            LevelLocation location = await ResolveAsync(request);
            if (location.Remote == null) return default;

            if (!location.UseRemote)
            {
                PrefetchChunkAsync(LevelAddress.GetChunkLabelForAddress(location.Remote.PrimaryKey)).Forget();
                return default;
            }

            string text = await LoadRemoteTextAsync(location.Remote);
            string source = location.RemoteSource;
            if (text == null && location.TestVersion.Length > 0)
            {
                // Bản test hỏng: người chơi vẫn phải vào được level, dùng bản production.
                Debug.LogWarning($"[LevelCdn] Bản test '{location.TestVersion}' của level {request.Level} không dùng được, chuyển sang bản production.");
                LevelLocation production = await LocateAsync(request.Address, request.SourceLevel, "");
                if (production.UseRemote)
                {
                    text = await LoadRemoteTextAsync(production.Remote);
                    source = production.RemoteSource;
                }
            }

            if (text == null)
            {
                Debug.LogWarning($"[LevelCdn] Level {request.Level} ({request.Address}): bản server không dùng được, game dùng bản bake.");
                return default;
            }

            Debug.Log($"[LevelCdn] Level {request.Level} (nguồn level {request.SourceLevel}) nạp từ '{source}'.");
            return new LevelRemoteText(text, source);
        }

        /// <summary>null khi bundle không nạp được hoặc game báo text không phải một level chơi được.</summary>
        private static async UniTask<string> LoadRemoteTextAsync(IResourceLocation location)
        {
            // Hàng đợi tuần tự: không mở cùng lúc hai lượt nạp trên cùng một bundle chunk.
            while (loadBusy) await UniTask.Yield();
            loadBusy = true;

            AsyncOperationHandle<TextAsset> handle = default;
            try
            {
                handle = Addressables.LoadAssetAsync<TextAsset>(location);
                TextAsset textAsset = await handle.ToUniTask();
                if (textAsset == null) return null;
                string text = textAsset.text;
                if (string.IsNullOrEmpty(text)) return null;
                ILevelHost host = LevelRemote.Host;
                // Một lần upload lỗi không được chặn level mà bản cài vẫn có sẵn: hỏi game trước khi trả.
                if (host != null && !host.IsPlayable(text)) return null;
                return text;
            }
            catch (Exception e)
            {
                Debug.LogError($"[LevelCdn] Load '{location.PrimaryKey}' failed: {e.Message}");
                return null;
            }
            finally
            {
                // Text đã copy ra string thuần C#, release bundle ngay được.
                if (handle.IsValid()) Addressables.Release(handle);
                loadBusy = false;
            }
        }

        // ================== ĐỌC NGAY (KHÔNG AWAIT) ==================

        /// <summary>
        /// Cùng quy tắc chọn bản với <see cref="LoadLevelTextAsync"/> nhưng trả ngay: chỉ đọc gói đã nằm trên máy. Gói chưa
        /// có thì tải nền cho lần sau và trả struct rỗng.
        /// </summary>
        public static LevelRemoteText GetLevelText(LevelRequest request)
        {
            if (!request.IsValid || IsPassive || !LevelCatalog.IsLoaded || IsBakedOnly(request.SourceLevel)) return default;

            string version = GetTestVersionFor(request);
            if (version.Length > 0)
            {
                string testText = ReadCachedText(LevelAddress.GetTestAddress(request.SourceLevel, version), request);
                if (testText != null) return new LevelRemoteText(testText, new LevelLocation(null, false, true, version).RemoteSource);
            }

            string text = ReadCachedText(request.Address, request);
            return text != null ? new LevelRemoteText(text, new LevelLocation(null, false, true, "").RemoteSource) : default;
        }

        private static string ReadCachedText(string address, LevelRequest request)
        {
            if (!ReferenceEquals(readTextsLocator, LevelCatalog.Locator))
            {
                readTexts.Clear();
                readTextsLocator = LevelCatalog.Locator;
            }

            if (readTexts.TryGetValue(address, out string known)) return known;

            IResourceLocation location = LevelCatalog.TryLocate(address);
            if (location == null) return null;
            // Chỉ chờ tại chỗ khi gói chắc chắn đã ở trên máy: chờ một lượt tải mạng ở đây sẽ làm đứng game.
            if (!IsCachedNow(location))
            {
                PrefetchChunkAsync(LevelAddress.GetChunkLabelForAddress(location.PrimaryKey)).Forget();
                return null;
            }

            AsyncOperationHandle<TextAsset> handle = Addressables.LoadAssetAsync<TextAsset>(location);
            try
            {
                TextAsset asset = handle.WaitForCompletion();
                string text = asset != null ? asset.text : null;
                ILevelHost host = LevelRemote.Host;
                if (string.IsNullOrEmpty(text) || (host != null && !host.IsPlayable(text)))
                {
                    Debug.LogWarning($"[LevelCdn] Level {request.Level} ({address}): bản server không dùng được.");
                    text = null;
                }
                else
                {
                    Debug.Log($"[LevelCdn] Level {request.Level} (nguồn level {request.SourceLevel}) đọc từ gói đã tải '{address}'.");
                }

                readTexts[address] = text;
                return text;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        private static bool IsCachedNow(IResourceLocation location)
        {
            AsyncOperationHandle<long> handle = Addressables.GetDownloadSizeAsync(location);
            try
            {
                return handle.WaitForCompletion() == 0 && handle.Status == AsyncOperationStatus.Succeeded;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        // ================== GATE ==================

        /// <summary>
        /// Gọi TRƯỚC khi vào level. true = level đã sẵn trên máy (kể cả bản test nếu bộ test đang bật và tải được).
        /// waitForRemote = false ở đường vào level lúc mở app, để không làm chậm lần mở đầu.
        /// onPhase báo cho UI biết lúc nào cần hiện loading; luôn kết thúc bằng Idle.
        /// </summary>
        public static async UniTask<bool> EnsureReadyAsync(LevelRequest request, bool waitForRemote, Action<LevelRemotePhase> onPhase)
        {
            if (!request.IsValid) return false;
            // Module đứng ngoài: quyết định thuộc về game, không chặn gì.
            if (IsPassive) return true;

            try
            {
                // Level chỉ chơi bản bake có sẵn trong app: vào ngay, không đợi Remote Config / catalog, không tải bộ test.
                if (IsBakedOnly(request.SourceLevel)) return true;

                LevelLocation location = await LocateAsync(request.Address, request.SourceLevel, "");

                if (waitForRemote)
                {
                    // Chỉ đợi khi câu trả lời có thể đổi kết quả: CDN hỏng không được làm chậm level đã nằm trên máy.
                    LevelGateWait wait = LevelGateRule.Decide(IsOnline, location.IsReadyOffline, IsRemoteConfigRead,
                        GetTestVersionFor(request).Length > 0, LevelCatalog.IsLoaded, LevelCatalog.IsRetryAllowed);
                    if (wait != LevelGateWait.None)
                    {
                        onPhase?.Invoke(LevelRemotePhase.Waiting);
                        await SettleRemoteStateAsync(wait, GateRemoteWaitSeconds);
                    }
                }

                // Hỏi lại sau khi đợi: Remote Config vừa đọc xong có thể bật một bộ test.
                string version = GetTestVersionFor(request);
                if (version.Length > 0 && IsOnline)
                {
                    LevelLocation test = await LocateAsync(LevelAddress.GetTestAddress(request.SourceLevel, version), request.SourceLevel, version);
                    if (test.Remote != null && !test.RemoteCached)
                    {
                        onPhase?.Invoke(LevelRemotePhase.Downloading);
                        // Tải lỗi hoặc quá giờ thì bỏ qua: level vào bằng bản production, chunk test tải tiếp ở nền.
                        await UniTask.WhenAny(DownloadAsync(test.Remote).AsUniTask(),
                            UniTask.Delay(TimeSpan.FromSeconds(GateTestDownloadSeconds), ignoreTimeScale: true));
                    }
                }

                if (location.IsReadyOffline) return true;

                if (!LevelCatalog.IsLoaded && LevelCatalog.IsRetryAllowed)
                {
                    onPhase?.Invoke(LevelRemotePhase.Waiting);
                    await LevelCatalog.LoadAsync();
                }

                location = await LocateAsync(request.Address, request.SourceLevel, "");
                if (location.IsReadyOffline) return true;
                if (location.Remote == null) return false;

                onPhase?.Invoke(LevelRemotePhase.Downloading);
                return await DownloadAsync(location.Remote);
            }
            finally
            {
                onPhase?.Invoke(LevelRemotePhase.Idle);
            }
        }

        /// <summary>
        /// Đợi catalog và/hoặc Remote Config, TỔNG CỘNG tối đa <paramref name="seconds"/>. Hết giờ thì thôi đợi: lượt nạp
        /// catalog đang chạy vẫn tiếp tục ở nền (LevelCatalog.LoadAsync dùng chung), vòng chờ Remote Config dừng hẳn.
        /// </summary>
        private static async UniTask SettleRemoteStateAsync(LevelGateWait wait, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            if ((wait & LevelGateWait.Catalog) != 0 && !LevelCatalog.IsLoaded)
            {
                await UniTask.WhenAny(LevelCatalog.LoadAsync().AsUniTask(),
                    UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true));
            }

            if ((wait & LevelGateWait.RemoteConfig) == 0) return;
            await WaitRemoteConfigAsync(Mathf.Max(0f, deadline - Time.realtimeSinceStartup));
        }

        private static async UniTask WaitRemoteConfigAsync(float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!IsRemoteConfigRead && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        /// <summary>Tải bundle remote của một location. false = lỗi mạng.</summary>
        private static async UniTask<bool> DownloadAsync(IResourceLocation remote)
        {
            if (remote == null) return false;
            gateDownloadCount++;
            AsyncOperationHandle handle = default;
            try
            {
                handle = Addressables.DownloadDependenciesAsync(new List<IResourceLocation> { remote }, false);
                await handle.ToUniTask();
                return handle.Status == AsyncOperationStatus.Succeeded;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] Download '{remote.PrimaryKey}' failed (offline?): {e.Message}");
                return false;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
                gateDownloadCount--;
            }
        }

        private static async UniTask<long> GetDownloadSizeAsync(object locationOrList)
        {
            AsyncOperationHandle<long> handle = default;
            try
            {
                handle = Addressables.GetDownloadSizeAsync(locationOrList);
                return await handle.ToUniTask();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] GetDownloadSize failed: {e.Message}");
                return -1;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        // ================== PREFETCH / SYNC ==================

        /// <summary>
        /// Gọi một lần lúc loading: nạp catalog (không chặn loading), đợi Remote Config để biết bộ test nào đang bật,
        /// rồi tải chunk quanh người chơi và sync toàn bộ chunk đã đổi.
        /// </summary>
        public static void StartBootSync(int currentLevel)
        {
            if (IsPassive) return;
            BootSyncAsync(currentLevel).Forget();
        }

        /// <summary>
        /// Gọi trong màn loading lúc mở app: nạp catalog rồi tải mọi chunk mới hoặc đã đổi, đợi TỐI ĐA
        /// <see cref="FirstLevelWaitSeconds"/>. Hết giờ hay lỗi thì thôi, không ném: phần đang dở chạy tiếp ở nền và
        /// StartBootSync đợi chung lượt đó.
        /// </summary>
        public static async UniTask PrepareForFirstLevelAsync()
        {
            if (IsPassive) return;
            try
            {
                await UniTask.WhenAny(DownloadAllAsync(),
                    UniTask.Delay(TimeSpan.FromSeconds(FirstLevelWaitSeconds), ignoreTimeScale: true));
            }
            catch (Exception)
            {
                // Các bước bên trong tự bắt lỗi và log; phòng hờ thì cũng không được chặn hay làm hỏng boot.
            }
        }

        private static async UniTask DownloadAllAsync()
        {
            if (!await LevelCatalog.LoadAsync()) return;
            // Sync tự xếp chunk quanh level hiện tại lên trước, nên hết giờ giữa chừng thì phần cần nhất đã có.
            RequestSyncAllChunks();
            await UniTask.WaitWhile(() => syncRunning);
        }

        private static async UniTask BootSyncAsync(int currentLevel)
        {
            if (!await LevelCatalog.LoadAsync()) return;

            await WaitRemoteConfigAsync(BootRemoteWaitSeconds);

            await PrefetchChunkAsync(LevelAddress.GetChunkLabel(currentLevel));
            await PrefetchChunkAsync(LevelAddress.GetChunkLabel(currentLevel + LevelAddress.ChunkSize));
            string version = LevelTestSelector.ActiveVersion;
            if (version.Length > 0) await PrefetchChunkAsync(LevelAddress.GetTestLabel(version));
            RequestSyncAllChunks();
        }

        /// <summary>Tải nền chunk hiện tại + kế tiếp (gọi sau mỗi lần load level).</summary>
        public static void PrefetchUpcoming(int level)
        {
            if (IsPassive) return;
            PrefetchChunkAsync(LevelAddress.GetChunkLabel(level)).Forget();
            PrefetchChunkAsync(LevelAddress.GetChunkLabel(level + LevelAddress.ChunkSize)).Forget();
        }

        /// <summary>
        /// Quét mọi chunk trong catalog level, tải chunk nào chưa có trong cache (chunk mới hoặc đã đổi hash).
        /// Gọi trong lúc đang chạy thì chạy thêm một vòng sau khi xong (catalog hoặc bộ test vừa đổi).
        /// </summary>
        public static void RequestSyncAllChunks()
        {
            if (IsPassive) return;
            if (syncRunning)
            {
                syncRequested = true;
                return;
            }

            SyncAllChunksAsync().Forget();
        }

        private static async UniTask SyncAllChunksAsync()
        {
            syncRunning = true;
            try
            {
                do
                {
                    syncRequested = false;
                    if (!LevelCatalog.IsLoaded) return;
                    VerifyRemoteTestVersion();

                    List<string> labels = LevelCatalog.GetChunkLabels();
                    ILevelHost host = LevelRemote.Host;
                    int currentLevel = host != null ? host.CurrentLevel : 1;
                    int currentChunk = (Mathf.Max(1, currentLevel) - 1) / LevelAddress.ChunkSize;
                    labels.Sort((a, b) => LevelAddress.SyncOrder(a, currentChunk).CompareTo(LevelAddress.SyncOrder(b, currentChunk)));

                    // Bộ test: chỉ tải bộ đang bật, không tải bộ của nhóm khác.
                    string version = LevelTestSelector.ActiveVersion;
                    string activeTestLabel = version.Length > 0 ? LevelAddress.GetTestLabel(version) : null;

                    foreach (string label in labels)
                    {
                        if (LevelAddress.IsTestLabel(label) && label != activeTestLabel) continue;

                        // Mất mạng thì dừng; lần về Home sau (CheckForUpdateAsync) sẽ sync tiếp.
                        if (!IsOnline) return;

                        // Gate đang tải chặn người chơi thì nhường, xong mới tải tiếp.
                        while (gateDownloadCount > 0)
                        {
                            await UniTask.Delay(TimeSpan.FromMilliseconds(500), ignoreTimeScale: true);
                        }

                        await PrefetchChunkAsync(label);
                    }

                    Debug.Log("[LevelCdn] Sync chunk xong.");
                } while (syncRequested);
            }
            finally
            {
                syncRunning = false;
            }
        }

        private static UniTask PrefetchChunkAsync(string label)
        {
            if (string.IsNullOrEmpty(label)) return UniTask.CompletedTask;
            if (prefetchInFlight.TryGetValue(label, out UniTask running)) return running;
            UniTask task = PrefetchChunkCoreAsync(label).Preserve();
            // Thân hàm xong đồng bộ (catalog chưa có label, offline...) thì finally đã chạy TRƯỚC dòng gán: không giữ lại
            // task đã xong, kẻo label đó không bao giờ được prefetch nữa.
            if (task.Status == UniTaskStatus.Pending) prefetchInFlight[label] = task;
            return task;
        }

        private static async UniTask PrefetchChunkCoreAsync(string label)
        {
            try
            {
                await PrefetchChunkBodyAsync(label);
            }
            finally
            {
                prefetchInFlight.Remove(label);
            }
        }

        private static async UniTask PrefetchChunkBodyAsync(string label)
        {
            if (!LevelCatalog.TryLocateAll(label, out IList<IResourceLocation> locations)) return; // chunk không có trên CDN
            if (!IsOnline) return;

            AsyncOperationHandle handle = default;
            try
            {
                long size = await GetDownloadSizeAsync(locations);
                if (size <= 0) return; // đã cache, hoặc không xác định được
                handle = Addressables.DownloadDependenciesAsync(locations, false);
                await handle.ToUniTask();
                Debug.Log($"[LevelCdn] Chunk '{label}' downloaded ({size / 1024f:F0} KB).");
            }
            catch (Exception)
            {
                // Mất mạng giữa chừng: bỏ qua, lần sync sau (về Home) thử lại.
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        // ================== BỘ TEST ==================

        /// <summary>
        /// Danh sách bộ test có đáng tin không. Catalog chưa nạp được thì danh sách rỗng chỉ có nghĩa là "chưa biết",
        /// không phải "không có bộ nào".
        /// </summary>
        public static bool AreTestVersionsAuthoritative => LevelCatalog.IsLoaded;

        /// <summary>
        /// Khi đã có cả catalog lẫn Remote Config: bộ test mà Remote Config chỉ định không có trong catalog (sai tên, sai
        /// hoa thường, chưa upload) thì cảnh báo, vì người chơi thực tế chơi bản production.
        /// </summary>
        private static void VerifyRemoteTestVersion()
        {
            if (!LevelCatalog.IsLoaded || !IsRemoteConfigRead) return;
            string remoteVersion = LevelTestSelector.RemoteVersion;
            if (remoteVersion.Length == 0 || reportedMissingVersion == remoteVersion) return;

            if (!LevelTestSelector.IsVersionAvailable(remoteVersion, GetAvailableTestVersions()))
            {
                reportedMissingVersion = remoteVersion;
                Debug.LogWarning($"[LevelCdn] Remote Config bật bộ test '{remoteVersion}' nhưng catalog không có bộ này " +
                                 "(sai tên, sai hoa thường, hoặc chưa upload). Người chơi dùng bản production.");
            }
        }

        /// <summary>Các bộ test đang có, theo label trong catalog CDN.</summary>
        public static List<string> GetAvailableTestVersions()
        {
            List<string> versions = new List<string>();
            foreach (string label in LevelCatalog.GetChunkLabels())
            {
                if (LevelAddress.IsTestLabel(label)) versions.Add(LevelAddress.GetVersionFromTestLabel(label));
            }

            versions.Sort(StringComparer.Ordinal);
            return versions;
        }
    }
}
