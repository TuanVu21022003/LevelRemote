using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Abi.Levels;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Kết quả đánh dấu entry. MissingLevels hoặc InvalidFiles (level production 1..max) khác rỗng thì không được build:
    /// người chơi sẽ gặp level thiếu hoặc hỏng. File test hỏng chỉ được báo (InvalidTestFiles), không chặn build.
    /// </summary>
    public class LevelEntryReport
    {
        public int MaxLevel;
        public int MainCount;
        public int SkippedAboveMax;
        public List<int> MissingLevels = new List<int>();
        public List<string> IgnoredFiles = new List<string>();

        /// <summary>File level production 1..max không giải mã được, hoặc giải mã ra level không chơi được.</summary>
        public List<string> InvalidFiles = new List<string>();

        /// <summary>File trong thư mục test không giải mã được. Chỉ báo: bộ test hỏng thì runtime rơi về bản production.</summary>
        public List<string> InvalidTestFiles = new List<string>();

        public Dictionary<string, int> TestPerVersion = new Dictionary<string, int>();

        /// <summary>Game chưa đăng ký ILevelHost ở Editor nên không kiểm tra được nội dung file level.</summary>
        public bool ValidationSkipped;

        /// <summary>Lỗi cấu hình (thiếu settings, thiếu thư mục level); khác null thì không có gì được đánh dấu.</summary>
        public string ConfigError;

        public bool IsComplete => ConfigError == null && MissingLevels.Count == 0 && InvalidFiles.Count == 0;

        public string Describe()
        {
            if (ConfigError != null) return ConfigError;
            string tests = string.Join(", ", TestPerVersion.Select(kv => $"{kv.Key}={kv.Value}"));
            string text = $"main={MainCount} (1..{MaxLevel}), bỏ qua {SkippedAboveMax} level > {MaxLevel}, test [{tests}]";
            if (MissingLevels.Count > 0) text += $", THIẾU FILE level: {string.Join(", ", MissingLevels)}";
            if (InvalidFiles.Count > 0) text += $", FILE LEVEL HỎNG: {string.Join(", ", InvalidFiles)}";
            if (InvalidTestFiles.Count > 0) text += $", {InvalidTestFiles.Count} file test không đọc được";
            if (IgnoredFiles.Count > 0) text += $", bỏ qua file sai chỗ / sai tên: {string.Join(", ", IgnoredFiles)}";
            if (ValidationSkipped) text += ", CHƯA kiểm tra nội dung file (game chưa đăng ký ILevelHost ở Editor)";
            return text;
        }
    }

    /// <summary>
    /// Tool level CDN, mô hình "game tự bake, CDN mirror toàn bộ":
    /// - Bản bake do game giữ (module không đụng tới). Hai group Levels_Main và Levels_Test của module KHÔNG nằm trong
    ///   build của app (IncludeInBuild = false) và app KHÔNG bật remote catalog.
    /// - Build Levels: tạm bật hai group đó, tắt mọi group khác, build remote (chunk theo label lvl_{n}) ra catalog RIÊNG
    ///   catalog_levels.bin mà LevelCatalog nạp tay lúc runtime, rồi trả mọi thứ về như cũ.
    /// Hàm trong class này KHÔNG mở dialog (điều khiển được qua script); dialog nằm ở LevelCdnWindow.
    /// </summary>
    public static class LevelCdnSetup
    {
        public const string MainGroupName = "Levels_Main";
        public const string TestGroupName = "Levels_Test";
        public const string SettingsAssetPath = "Assets/Resources/" + LevelCdnSettings.ResourceName + ".asset";
        private const string ProfileDefaultName = "Default";
        private const string ProfileLevelsName = "Levels";
        private const string MenuRoot = "Tools/Level CDN/";

        // Output "local" của lượt Build Levels (settings.json, catalog local, link.xml) đi vào đây để không đè output của app.
        private const string LevelsLocalBuildPath = "Library/com.unity.addressables/aa-levels/[BuildTarget]";

        // Trạng thái Addressables của game trước khi Build Levels đổi tạm; nằm trong Library nên không vào git.
        private const string SnapshotPath = "Library/LevelCdn/layout_snapshot.json";

        // Variant lấy từ scripting define của Build Profile đang active. Không có define thì không build / upload được.
#if CHEAT_ONLY
        public const string Variant = LevelCdn.VariantCheat;
#elif RELEASE_ONLY
        public const string Variant = LevelCdn.VariantRelease;
#else
        public const string Variant = null;
#endif

        public const string NoVariantMessage =
            "Build profile hiện tại không có define CHEAT_ONLY hoặc RELEASE_ONLY. Mở File > Build Profiles, chọn profile Cheat hoặc Release làm active rồi chờ editor recompile.";

        public const string NoSettingsMessage =
            "Chưa có asset LevelCdnSettings. Mở Tools/Level CDN/Open Window và bấm 'Tạo LevelCdnSettings'.";

        public static bool HasVariant => !string.IsNullOrEmpty(Variant);

        // ======================================================
        // ===================== SETTINGS =======================
        // ======================================================

        /// <summary>Asset cấu hình của game; null khi chưa tạo.</summary>
        public static LevelCdnSettings Settings
        {
            get
            {
                LevelCdnSettings settings = LevelCdnSettings.Instance;
                if (settings != null) return settings;
                foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(LevelCdnSettings)))
                {
                    settings = AssetDatabase.LoadAssetAtPath<LevelCdnSettings>(AssetDatabase.GUIDToAssetPath(guid));
                    if (settings != null) return settings;
                }

                return null;
            }
        }

        /// <summary>Tạo asset cấu hình ở Assets/Resources/ (runtime nạp bằng Resources.Load). Đã có thì trả asset đang có.</summary>
        public static LevelCdnSettings CreateSettings()
        {
            LevelCdnSettings existing = Settings;
            if (existing != null) return existing;

            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            LevelCdnSettings settings = ScriptableObject.CreateInstance<LevelCdnSettings>();
            AssetDatabase.CreateAsset(settings, SettingsAssetPath);
            AssetDatabase.SaveAssets();
            LevelCdnSettings.ResetCache();
            return settings;
        }

        /// <summary>Đủ cấu hình để đánh entry và build: có settings, prefix, nơi tải về, thư mục level.</summary>
        public static bool CheckBuildConfig(out string error)
        {
            LevelCdnSettings settings = Settings;
            if (settings == null)
            {
                error = NoSettingsMessage;
                return false;
            }

            if (!settings.IsRuntimeConfigured)
            {
                error = settings.DownloadSource == null
                    ? $"Không có nơi tải về nào tên '{settings.DownloadSourceId}'. Chọn lại trong Tools/Level CDN/Open Window."
                    : $"LevelCdnSettings chưa có 'Prefix game', hoặc chưa đủ thông tin cho nơi tải về '{settings.DownloadSource.DisplayName}'. Nhập trong Tools/Level CDN/Open Window.";
                return false;
            }

            if (settings.LevelFolder.Length == 0 || !AssetDatabase.IsValidFolder(settings.LevelFolder))
            {
                error = $"Thư mục level '{settings.LevelFolder}' không tồn tại. Chọn lại trong Tools/Level CDN/Open Window.";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>Kho upload đang chọn trong settings; null khi chưa có settings hoặc id không khớp kho nào.</summary>
        public static ILevelStorage Storage
        {
            get
            {
                LevelCdnSettings settings = Settings;
                return settings != null ? LevelStorages.Find(settings.UploadStorageId) : null;
            }
        }

        /// <summary>Đủ cấu hình công khai để nói chuyện với kho upload đang chọn. Khoá trên máy: <see cref="CheckMachine"/>.</summary>
        public static bool CheckUploadConfig(out string error)
        {
            LevelCdnSettings settings = Settings;
            if (settings == null)
            {
                error = NoSettingsMessage;
                return false;
            }

            ILevelStorage storage = Storage;
            if (storage == null)
            {
                error = $"Không có kho upload nào tên '{settings.UploadStorageId}'. Chọn lại trong Tools/Level CDN/Open Window.";
                return false;
            }

            if (settings.GamePrefix.Length == 0)
            {
                error = "LevelCdnSettings chưa có 'Prefix game'. Nhập trong Tools/Level CDN/Open Window.";
                return false;
            }

            return storage.CheckConfig(settings, out error);
        }

        /// <summary>Máy này có đủ công cụ và khoá cho kho đang chọn chưa.</summary>
        public static bool CheckMachine(out string error)
        {
            return CheckUploadConfig(out error) && Storage.CheckMachine(Settings, out error);
        }

        /// <summary>
        /// Lời cảnh báo khi game tải về từ một nơi không đọc kho đang upload (ví dụ upload lên CCD nhưng game tải từ host); null
        /// khi khớp. Chỉ cảnh báo: lúc chuyển kho, hoặc khi có CDN tự đồng bộ giữa hai kho, cấu hình lệch là cố ý.
        /// </summary>
        public static string DescribeStorageMismatch()
        {
            LevelCdnSettings settings = Settings;
            ILevelStorage storage = Storage;
            if (storage == null || settings.DownloadSource == null || storage.DownloadSourceId == settings.DownloadSourceId) return null;
            return $"Upload lên '{storage.DisplayName}' nhưng game tải về từ '{settings.DownloadSource.DisplayName}'. " +
                   "Người chơi sẽ KHÔNG thấy level vừa upload, trừ khi có gì đó tự đồng bộ hai kho.";
        }

        /// <summary>Tên build target đang active, đúng như Addressables thay vào [BuildTarget] (ServerData/[BuildTarget]).</summary>
        public static string ActiveBuildTargetName => EditorUserBuildSettings.activeBuildTarget.ToString();

        public static bool IsActiveBuildTargetSupported => LevelUploadPlan.IsSupportedLevelBuildTarget(ActiveBuildTargetName);

        public static string UnsupportedBuildTargetMessage =>
            $"Build target đang active là {ActiveBuildTargetName}: level CDN chỉ có cho Android và iOS. Mở File > Build Profiles, chuyển sang Android hoặc iOS rồi thử lại.";

        /// <summary>Điều kiện chung của Build Levels, Upload và dọn CDN: có variant và build target là Android / iOS.</summary>
        private static bool CheckVariantAndTarget(out string error)
        {
            error = !HasVariant ? NoVariantMessage : !IsActiveBuildTargetSupported ? UnsupportedBuildTargetMessage : null;
            return error == null;
        }

        private static bool IsUsable(LevelCdnSettings settings) => settings != null && settings.IsRuntimeConfigured;

        /// <summary>URL catalog mà runtime sẽ nạp cho variant + platform hiện tại.</summary>
        public static string RuntimeCatalogUrl
        {
            get
            {
                LevelCdnSettings settings = Settings;
                return HasVariant && IsUsable(settings) ? LevelCdn.BuildCatalogUrl(settings, Variant, ActiveBuildTargetName) : "";
            }
        }

        /// <summary>Thư mục trên kho cho variant + platform hiện tại. Chỉ gọi khi CheckUploadConfig và CheckVariantAndTarget đã qua.</summary>
        private static LevelStorageTarget Target => new LevelStorageTarget(Settings, Variant, ActiveBuildTargetName);

        /// <summary>Đích upload dạng người đọc được; "" khi chưa đủ cấu hình.</summary>
        public static string RemoteDest => HasVariant && CheckUploadConfig(out _) ? Storage.Describe(Target) : "";

        public static string ServerDataDir =>
            Path.Combine(Path.GetDirectoryName(Application.dataPath), "ServerData", ActiveBuildTargetName);

        public static string MarkerPath => Path.Combine(ServerDataDir, LevelUploadPlan.VariantMarkerFileName);

        // ======================================================
        // ======================= HOST =========================
        // ======================================================

        /// <summary>Game đã đăng ký ILevelHost ở Editor chưa (cần để biết max level và kiểm tra nội dung file).</summary>
        public static bool HasHost => LevelRemote.Host != null;

        /// <summary>Max level đã bake theo game; -1 khi game chưa đăng ký host hoặc host lỗi.</summary>
        public static int GetHostMaxLevel()
        {
            ILevelHost host = LevelRemote.Host;
            if (host == null) return -1;
            try
            {
                return host.BakedMaxLevel;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdnSetup] ILevelHost.BakedMaxLevel lỗi: {e.Message}");
                return -1;
            }
        }

        // ======================================================
        // ================= VARIANT MARKER =====================
        // ======================================================

        // Dòng 1: variant. Dòng 2: Remote.LoadPath đã ghi vào catalog (từ 1.1).

        /// <summary>ServerData hiện tại được build cho bản nào; null nếu chưa build hoặc build lỗi.</summary>
        public static string GetBuiltVariant() => ReadMarkerLine(MarkerPath, 0);

        /// <summary>ServerData có đúng là của variant và nơi tải về hiện tại không.</summary>
        public static bool CheckServerData(out string reason)
        {
            LevelCdnSettings settings = Settings;
            return LevelUploadPlan.CanUpload(GetBuiltVariant(), Variant, out reason) &&
                   LevelUploadPlan.IsBuiltForLoadPath(ReadMarkerLine(MarkerPath, 1),
                       settings != null ? LevelCdn.BuildRemoteLoadPath(settings, Variant) : "", out reason);
        }

        private static string ReadMarkerLine(string path, int line)
        {
            if (!File.Exists(path)) return null;
            string[] lines = File.ReadAllLines(path);
            return line < lines.Length ? lines[line].Trim() : null;
        }

        private static void ClearMarker(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // không xoá được thì lần ghi sau sẽ đè
            }
        }

        private static void WriteMarker(string path)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, $"{Variant}\n{LevelCdn.BuildRemoteLoadPath(Settings, Variant)}\n");
        }

        // Bundle tên theo hash nên file cũ trong ServerData không bao giờ bị ghi đè; dọn trước mỗi lần build
        // để Upload chỉ đẩy đúng file của lần build này.
        private static void CleanServerData()
        {
            if (!Directory.Exists(ServerDataDir)) return;
            foreach (string file in Directory.GetFiles(ServerDataDir))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[LevelCdnSetup] Không xoá được {file}: {e.Message}");
                }
            }
        }

        // ======================================================
        // ====================== LAYOUT ========================
        // ======================================================

        [Serializable]
        private class LayoutSnapshot
        {
            public bool buildRemoteCatalog;
            public string overridePlayerVersion;
            public string activeProfileId;
            public List<string> disabledGroupGuids = new List<string>();
        }

        /// <summary>
        /// Settings Addressables có đang ở trạng thái tạm của Build Levels không. Trạng thái đó chỉ hợp lệ trong lúc build;
        /// còn sót lại (Unity tắt giữa chừng) thì phải restore trước khi build app hay commit.
        /// </summary>
        public static bool IsLevelsLayoutActive
        {
            get
            {
                if (File.Exists(SnapshotPath)) return true;
                AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
                BundledAssetGroupSchema schema = settings?.FindGroup(MainGroupName)?.GetSchema<BundledAssetGroupSchema>();
                return schema != null && schema.IncludeInBuild;
            }
        }

        /// <summary>
        /// Chuyển sang trạng thái build level: hai group level được build remote, mọi group khác của game tạm không build,
        /// bật remote catalog catalog_levels.*, dùng profile "Levels". Trạng thái cũ được ghi lại để <see cref="RestoreAppLayout"/> trả về.
        /// </summary>
        private static void ApplyLevelsLayout(AddressableAssetSettings settings, LevelCdnSettings cdn)
        {
            EnsureProfiles(settings, cdn, true);
            AddressableAssetGroup main = EnsureGroup(settings, MainGroupName);
            AddressableAssetGroup test = EnsureGroup(settings, TestGroupName);

            // Snapshot còn từ lượt trước (Unity tắt giữa chừng) chính là trạng thái gốc: không được ghi đè bằng trạng thái tạm.
            LayoutSnapshot snapshot = LoadSnapshot();
            bool fresh = snapshot == null;
            if (fresh)
            {
                snapshot = new LayoutSnapshot
                {
                    buildRemoteCatalog = settings.BuildRemoteCatalog,
                    overridePlayerVersion = settings.OverridePlayerVersion,
                    activeProfileId = settings.activeProfileId,
                };
            }

            foreach (AddressableAssetGroup group in settings.groups)
            {
                if (group == null || group == main || group == test) continue;
                BundledAssetGroupSchema bundled = group.GetSchema<BundledAssetGroupSchema>();
                if (bundled == null || !bundled.IncludeInBuild) continue;
                if (!snapshot.disabledGroupGuids.Contains(group.Guid)) snapshot.disabledGroupGuids.Add(group.Guid);
                bundled.IncludeInBuild = false;
                EditorUtility.SetDirty(group);
            }

            SaveSnapshot(snapshot);

            ConfigureSchema(settings, main, includeInBuild: true);
            ConfigureSchema(settings, test, includeInBuild: true);

            string levelsId = settings.profileSettings.GetProfileId(ProfileLevelsName);
            if (!string.IsNullOrEmpty(levelsId)) settings.activeProfileId = levelsId;

            settings.BuildRemoteCatalog = true;
            settings.RemoteCatalogBuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
            settings.RemoteCatalogLoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
            settings.OverridePlayerVersion = LevelCdn.CatalogVersion;
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
        }

        /// <summary>
        /// Trả settings Addressables về trạng thái của app: hai group level không build, các group khác và các cờ catalog về
        /// đúng giá trị trước khi Build Levels đổi. Gọi lúc nào cũng an toàn.
        /// </summary>
        public static void RestoreAppLayout()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (settings == null) return;

            AddressableAssetGroup main = settings.FindGroup(MainGroupName);
            AddressableAssetGroup test = settings.FindGroup(TestGroupName);
            bool wasActive = IsLevelsLayoutActive;
            if (main != null) ConfigureSchema(settings, main, includeInBuild: false);
            if (test != null) ConfigureSchema(settings, test, includeInBuild: false);

            LevelCdnSettings cdn = Settings;
            if (IsUsable(cdn)) EnsureProfiles(settings, cdn, false);

            LayoutSnapshot snapshot = LoadSnapshot();
            if (snapshot != null)
            {
                foreach (AddressableAssetGroup group in settings.groups)
                {
                    if (group == null || !snapshot.disabledGroupGuids.Contains(group.Guid)) continue;
                    BundledAssetGroupSchema bundled = group.GetSchema<BundledAssetGroupSchema>();
                    if (bundled == null || bundled.IncludeInBuild) continue;
                    bundled.IncludeInBuild = true;
                    EditorUtility.SetDirty(group);
                }

                settings.BuildRemoteCatalog = snapshot.buildRemoteCatalog;
                settings.OverridePlayerVersion = snapshot.overridePlayerVersion;
                if (!string.IsNullOrEmpty(snapshot.activeProfileId)) settings.activeProfileId = snapshot.activeProfileId;
                DeleteSnapshot();
            }
            else if (wasActive)
            {
                // Không còn snapshot (Library bị xoá giữa chừng): về giá trị an toàn và báo để người dùng tự soát lại.
                settings.BuildRemoteCatalog = false;
                string defaultId = settings.profileSettings.GetProfileId(ProfileDefaultName);
                if (!string.IsNullOrEmpty(defaultId)) settings.activeProfileId = defaultId;
                Debug.LogWarning("[LevelCdnSetup] Restore không có snapshot: đã tắt remote catalog và về profile Default. " +
                                 "Hãy tự kiểm tra 'Include In Build' của các group khác và 'Player Version Override' trong Addressables settings.");
            }

            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
        }

        private static LayoutSnapshot LoadSnapshot()
        {
            try
            {
                return File.Exists(SnapshotPath) ? JsonUtility.FromJson<LayoutSnapshot>(File.ReadAllText(SnapshotPath)) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdnSetup] Không đọc được {SnapshotPath}: {e.Message}");
                return null;
            }
        }

        private static void SaveSnapshot(LayoutSnapshot snapshot)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath));
            File.WriteAllText(SnapshotPath, JsonUtility.ToJson(snapshot, true));
        }

        private static void DeleteSnapshot()
        {
            try
            {
                if (File.Exists(SnapshotPath)) File.Delete(SnapshotPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdnSetup] Không xoá được {SnapshotPath}: {e.Message}");
            }
        }

        /// <summary>
        /// Profile "Levels" riêng cho lượt Build Levels; profile đang dùng của game không bị đổi giá trị nào (chỉ được thêm
        /// biến Remote.* nếu còn thiếu). Ngoài lúc build, Remote.LoadPath của profile Levels giữ một giá trị cố định (bản
        /// Release) để file settings trong git không đổi qua lại theo máy.
        /// </summary>
        private static void EnsureProfiles(AddressableAssetSettings settings, LevelCdnSettings cdn, bool forBuild)
        {
            AddressableAssetProfileSettings profiles = settings.profileSettings;
            string levelsId = profiles.GetProfileId(ProfileLevelsName);
            string baseId = profiles.GetProfileId(ProfileDefaultName);
            if (string.IsNullOrEmpty(baseId) || baseId == levelsId) baseId = settings.activeProfileId;

            string neutral = LevelCdn.BuildRemoteLoadPath(cdn, LevelCdn.VariantRelease);
            string remoteLoadPath = forBuild && HasVariant ? LevelCdn.BuildRemoteLoadPath(cdn, Variant) : neutral;

            EnsureVariable(profiles, baseId, AddressableAssetSettings.kRemoteBuildPath, AddressableAssetSettings.kRemoteBuildPathValue);
            EnsureVariable(profiles, baseId, AddressableAssetSettings.kRemoteLoadPath, neutral);

            if (string.IsNullOrEmpty(levelsId)) levelsId = profiles.AddProfile(ProfileLevelsName, baseId);

            profiles.SetValue(levelsId, AddressableAssetSettings.kRemoteLoadPath, remoteLoadPath);
            profiles.SetValue(levelsId, AddressableAssetSettings.kRemoteBuildPath, AddressableAssetSettings.kRemoteBuildPathValue);
            // Addressables validate MỌI group (kể cả IncludeInBuild = false): Local.BuildPath và Local.LoadPath phải cùng
            // dùng dynamic-lookup hoặc cùng không. Lượt Build Levels không có group nào load local nên cả hai trỏ thư mục riêng.
            profiles.SetValue(levelsId, AddressableAssetSettings.kLocalBuildPath, LevelsLocalBuildPath);
            profiles.SetValue(levelsId, AddressableAssetSettings.kLocalLoadPath, LevelsLocalBuildPath);
        }

        private static void EnsureVariable(AddressableAssetProfileSettings profiles, string profileId, string name, string value)
        {
            if (profiles.GetValueByName(profileId, name) == null) profiles.CreateValue(name, value);
        }

        private static AddressableAssetGroup EnsureGroup(AddressableAssetSettings settings, string name)
        {
            AddressableAssetGroup group = settings.FindGroup(name);
            if (group != null) return group;
            group = settings.CreateGroup(name, false, false, false, null,
                typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
            ConfigureSchema(settings, group, includeInBuild: false);
            return group;
        }

        private static void ConfigureSchema(AddressableAssetSettings settings, AddressableAssetGroup group, bool includeInBuild)
        {
            BundledAssetGroupSchema bundled = group.GetSchema<BundledAssetGroupSchema>() ?? group.AddSchema<BundledAssetGroupSchema>();
            bundled.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
            bundled.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
            // Chunk theo label: mỗi label lvl_{n} là một bundle.
            bundled.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogetherByLabel;
            bundled.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
            bundled.IncludeInBuild = includeInBuild;
            bundled.UseAssetBundleCache = true;
            bundled.UseAssetBundleCrc = true;
            bundled.UseAssetBundleCrcForCachedBundles = true;
            bundled.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.AppendHash;
            // Số lần thử lại và timeout khi tải bundle (setting của Addressables).
            bundled.RetryCount = 3;
            bundled.Timeout = 10;
            EditorUtility.SetDirty(group);
        }

        // ======================================================
        // ===================== ENTRIES ========================
        // ======================================================

        /// <summary>
        /// Đảm bảo mọi file level 1..max là entry của Levels_Main, mọi file trong {testFolder}/{Version}/ là entry của
        /// Levels_Test. Entry trỏ file đã xoá bị gỡ; file ngoài dải, sai tên, hoặc đặt ở gốc thư mục test bị gỡ entry.
        /// Kết thúc ở trạng thái của app (hai group level không build).
        /// </summary>
        public static LevelEntryReport EnsureAllLevelEntries()
        {
            LevelEntryReport report = new LevelEntryReport();
            if (!CheckBuildConfig(out string configError))
            {
                report.ConfigError = configError;
                return report;
            }

            LevelCdnSettings cdn = Settings;
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            RestoreAppLayout();
            EnsureProfiles(settings, cdn, false);
            AddressableAssetGroup main = EnsureGroup(settings, MainGroupName);
            AddressableAssetGroup test = EnsureGroup(settings, TestGroupName);
            // Timeout tải catalog level (+ .hash), bake vào settings.json của app. Chỉ đặt khi game chưa tự đặt.
            if (settings.CatalogRequestsTimeout <= 0) settings.CatalogRequestsTimeout = 10;
            RemoveMissingLevelEntries(settings);

            string folder = cdn.LevelFolder;
            List<KeyValuePair<string, string>> candidates = new List<KeyValuePair<string, string>>();
            int highest = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:TextAsset", new[] { folder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                // FindAssets quét cả thư mục con; level production chỉ nằm ngay trong thư mục này.
                if (Path.GetDirectoryName(path)?.Replace('\\', '/') != folder) continue;
                candidates.Add(new KeyValuePair<string, string>(guid, path));
                if (LevelAddress.TryParseLevelFileName(Path.GetFileNameWithoutExtension(path), out int number)) highest = Math.Max(highest, number);
            }

            // Max theo game (ILevelHost); game chưa đăng ký host ở Editor thì lấy mọi file đang có.
            int hostMax = GetHostMaxLevel();
            report.MaxLevel = hostMax > 0 ? hostMax : highest;

            List<int> present = new List<int>();
            List<string> mainPaths = new List<string>();
            List<string> testPaths = new List<string>();

            foreach (KeyValuePair<string, string> candidate in candidates)
            {
                LevelFileClass file = LevelEntryPlanner.ClassifyMain(Path.GetFileNameWithoutExtension(candidate.Value), report.MaxLevel);
                switch (file.Kind)
                {
                    case LevelFileKind.Main:
                        ApplyEntry(settings, main, candidate.Key, file);
                        mainPaths.Add(candidate.Value);
                        present.Add(file.Level);
                        report.MainCount++;
                        break;
                    case LevelFileKind.MainAboveMax:
                        RemoveEntry(settings, candidate.Key);
                        report.SkippedAboveMax++;
                        break;
                    default:
                        RemoveEntry(settings, candidate.Key);
                        report.IgnoredFiles.Add(candidate.Value);
                        break;
                }
            }

            report.MissingLevels = LevelEntryPlanner.FindMissingLevels(present, report.MaxLevel);

            string testFolder = cdn.TestLevelFolder;
            if (testFolder.Length > 0 && AssetDatabase.IsValidFolder(testFolder))
            {
                foreach (string guid in AssetDatabase.FindAssets("t:TextAsset", new[] { testFolder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string relative = path.Substring(testFolder.Length).TrimStart('/');
                    LevelFileClass file = LevelEntryPlanner.ClassifyTest(relative);
                    if (file.Kind != LevelFileKind.Test)
                    {
                        RemoveEntry(settings, guid);
                        report.IgnoredFiles.Add(path);
                        continue;
                    }

                    ApplyEntry(settings, test, guid, file);
                    testPaths.Add(path);
                    report.TestPerVersion[file.Version] = report.TestPerVersion.TryGetValue(file.Version, out int count) ? count + 1 : 1;
                }
            }

            // Tên file đúng chưa đủ: file dính conflict marker sau khi merge, hoặc level lưu dở, vẫn sẽ được đóng gói và tới tay
            // người chơi nếu không chặn ở đây. Chỉ level production chặn build; bộ test hỏng thì runtime rơi về production.
            report.ValidationSkipped = !HasHost;
            report.InvalidFiles = FindUnreadableLevelFiles(mainPaths);
            report.InvalidTestFiles = FindUnreadableLevelFiles(testPaths);

            RemoveUnusedLevelLabels(settings);
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
            return report;
        }

        /// <summary>
        /// Các file mà game (ILevelHost.IsPlayable) báo không phải một level chơi được. Game chưa đăng ký host ở Editor thì
        /// không kiểm tra được và trả danh sách rỗng.
        /// </summary>
        public static List<string> FindUnreadableLevelFiles(IEnumerable<string> paths)
        {
            List<string> invalid = new List<string>();
            ILevelHost host = LevelRemote.Host;
            if (paths == null || host == null) return invalid;
            foreach (string path in paths)
            {
                bool playable;
                try
                {
                    playable = host.IsPlayable(File.ReadAllText(path));
                }
                catch (Exception)
                {
                    playable = false;
                }

                if (!playable) invalid.Add(path);
            }

            return invalid;
        }

        /// <summary>
        /// Gỡ entry của Levels_Main/Levels_Test mà file level đã bị xoá khỏi project. AssetDatabase vẫn nhớ path của asset
        /// đã xoá nên Addressables vẫn đưa entry vào build, SBP báo "is not a valid Asset or Scene" và build content fail.
        /// </summary>
        public static int RemoveMissingLevelEntries(AddressableAssetSettings settings)
        {
            int removed = 0;
            foreach (string groupName in new[] { MainGroupName, TestGroupName })
            {
                AddressableAssetGroup group = settings.FindGroup(groupName);
                if (group == null) continue;
                List<string> missing = group.entries
                    .Where(e => !File.Exists(AssetDatabase.GUIDToAssetPath(e.guid)))
                    .Select(e => e.guid)
                    .ToList();
                foreach (string guid in missing) settings.RemoveAssetEntry(guid, false);
                if (missing.Count == 0) continue;
                EditorUtility.SetDirty(group);
                removed += missing.Count;
                Debug.LogWarning($"[LevelCdnSetup] Gỡ {missing.Count} entry của {groupName} trỏ tới file level đã bị xoá.");
            }

            return removed;
        }

        private static void ApplyEntry(AddressableAssetSettings settings, AddressableAssetGroup group, string guid, LevelFileClass file)
        {
            AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group, false, false);
            entry.address = file.Address;
            settings.AddLabel(file.Label, false);

            // Mỗi entry giữ đúng một label chunk (PackTogetherByLabel pack theo tập label đầy đủ).
            foreach (string old in entry.labels.Where(l => l.StartsWith(LevelAddress.LabelPrefix) && l != file.Label).ToList())
            {
                entry.SetLabel(old, false, false, false);
            }

            entry.SetLabel(file.Label, true, true, false);
        }

        private static void RemoveEntry(AddressableAssetSettings settings, string guid)
        {
            AddressableAssetEntry entry = settings.FindAssetEntry(guid);
            if (entry == null) return;
            if (entry.parentGroup == null) return;
            if (entry.parentGroup.Name != MainGroupName && entry.parentGroup.Name != TestGroupName) return;
            settings.RemoveAssetEntry(guid, false);
        }

        // Label lvl_* không còn entry nào dùng (bộ test đã xoá, chunk đã rút) thì gỡ khỏi bảng label.
        private static void RemoveUnusedLevelLabels(AddressableAssetSettings settings)
        {
            HashSet<string> used = new HashSet<string>();
            foreach (string groupName in new[] { MainGroupName, TestGroupName })
            {
                AddressableAssetGroup group = settings.FindGroup(groupName);
                if (group == null) continue;
                foreach (AddressableAssetEntry entry in group.entries)
                {
                    foreach (string label in entry.labels) used.Add(label);
                }
            }

            foreach (string label in settings.GetLabels().Where(l => l.StartsWith(LevelAddress.LabelPrefix) && !used.Contains(l)).ToList())
            {
                settings.RemoveLabel(label, false);
            }
        }

        /// <summary>
        /// Đánh dấu entry, kết thúc ở trạng thái của app. false khi thiếu cấu hình, hoặc thiếu / hỏng file level production
        /// trong dải 1..max. Không cần variant.
        /// </summary>
        public static bool SetupAll(out string message)
        {
            LevelEntryReport report = EnsureAllLevelEntries();
            AssetDatabase.SaveAssets();
            message = report.Describe();
            if (report.IsComplete) Debug.Log($"[LevelCdnSetup] Setup xong: {message}");
            else Debug.LogError($"[LevelCdnSetup] Setup chưa đạt: {message}");
            if (report.IgnoredFiles.Count > 0)
            {
                Debug.LogWarning($"[LevelCdnSetup] Bỏ qua {report.IgnoredFiles.Count} file sai chỗ hoặc sai tên: {string.Join(", ", report.IgnoredFiles)}");
            }

            if (report.InvalidTestFiles.Count > 0)
            {
                Debug.LogWarning($"[LevelCdnSetup] {report.InvalidTestFiles.Count} file level test không đọc được (không chặn build): " +
                                 string.Join(", ", report.InvalidTestFiles));
            }

            return report.IsComplete;
        }

        // ======================================================
        // ================== BUILD LEVELS ======================
        // ======================================================

        /// <summary>
        /// Build toàn bộ level + bộ test thành bundle remote + catalog_levels.* vào ServerData/[target].
        /// Không phụ thuộc bản app nào. Luôn trả settings về trạng thái của app, kể cả khi lỗi.
        /// </summary>
        public static bool BuildLevels(out string message)
        {
            if (!CheckBuildConfig(out message) || !CheckVariantAndTarget(out message))
            {
                Debug.LogError($"[LevelCdnSetup] {message}");
                return false;
            }

            // Addressables hỏi "Unsaved Scenes" khi còn scene chưa lưu; hộp thoại đó chặn editor nên dừng từ đây.
            message = LevelEntryPlanner.DescribeUnsavedScenes(GetDirtySceneNames());
            if (message != null)
            {
                Debug.LogError($"[LevelCdnSetup] Build Levels LỖI: {message}");
                return false;
            }

            CleanServerData();
            bool ok = RunInLevelsLayout(RunAddressablesBuild, MarkerPath, out message);
            if (ok) Debug.Log($"[LevelCdnSetup] Build Levels xong cho bản {Variant}: {message} -> {ServerDataDir}");
            else Debug.LogError($"[LevelCdnSetup] Build Levels LỖI: {message}");
            return ok;
        }

        private static List<string> GetDirtySceneNames()
        {
            List<string> names = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty) names.Add(scene.name);
            }

            return names;
        }

        private static string RunAddressablesBuild()
        {
            AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
            return result != null ? result.Error : "BuildPlayerContent không trả kết quả";
        }

        /// <summary>
        /// Chạy build trong trạng thái build level rồi trả về trạng thái của app trong finally. Marker bị xoá TRƯỚC khi build
        /// và chỉ ghi lại SAU khi build thành công, để một lần build lỗi không để lại marker cũ khiến Upload tưởng
        /// ServerData còn hợp lệ. build trả chuỗi lỗi, null hoặc rỗng = thành công.
        /// </summary>
        public static bool RunInLevelsLayout(Func<string> build, string markerPath, out string message, bool saveAssets = true)
        {
            ClearMarker(markerPath);
            try
            {
                LevelEntryReport report = EnsureAllLevelEntries();
                if (!report.IsComplete)
                {
                    message = report.Describe();
                    return false;
                }

                ApplyLevelsLayout(AddressableAssetSettingsDefaultObject.GetSettings(true), Settings);
                string error = build();
                if (!string.IsNullOrEmpty(error))
                {
                    message = error;
                    return false;
                }

                WriteMarker(markerPath);
                message = report.Describe();
                return true;
            }
            catch (Exception e)
            {
                message = e.Message;
                return false;
            }
            finally
            {
                RestoreAppLayout();
                // Test truyền saveAssets = false: SaveAssets ghi MỌI asset đang dirty trong editor, kể cả việc dở của người dùng.
                if (saveAssets) AssetDatabase.SaveAssets();
            }
        }

        // ======================================================
        // ================== UPLOAD LÊN KHO ====================
        // ======================================================

        private static ILevelUploadJob uploadJob;
        private static Action<bool, string> uploadFinished;

        public static bool IsUploading => uploadJob != null;

        /// <summary>Số file và dung lượng sẽ upload theo phạm vi, để cửa sổ hỏi xác nhận.</summary>
        public static void DescribeUpload(LevelUploadScope scope, out int fileCount, out long totalBytes)
        {
            fileCount = 0;
            totalBytes = 0;
            if (!Directory.Exists(ServerDataDir)) return;
            foreach (FileInfo file in new DirectoryInfo(ServerDataDir).GetFiles())
            {
                if (!LevelUploadPlan.IsIncluded(file.Name, scope)) continue;
                totalBytes += file.Length;
                fileCount++;
            }
        }

        /// <summary>
        /// Bắt đầu upload, KHÔNG hỏi xác nhận (nơi gọi chịu trách nhiệm hỏi, kể cả chốt chặn ghi đè CheckOverwrite).
        /// Chạy nền theo thứ tự bundle, catalog .bin, catalog .hash. false kèm message khi chưa đủ điều kiện; onFinished báo kết quả.
        /// </summary>
        public static bool StartUpload(LevelUploadScope scope, Action<bool, string> onFinished, out string message)
        {
            if (IsUploading)
            {
                message = "Đang có một phiên upload chạy dở.";
                return false;
            }

            if (!CheckUploadConfig(out message)) return false;
            if (!CheckVariantAndTarget(out message)) return false;
            if (!CheckServerData(out message)) return false;
            if (!CheckMachine(out message)) return false;

            DescribeUpload(scope, out int fileCount, out long totalBytes);
            if (fileCount == 0)
            {
                message = $"Không có file nào trong {ServerDataDir} khớp phạm vi {LevelUploadPlan.ScopeLabel(scope)}.";
                return false;
            }

            uploadFinished = onFinished;
            Debug.Log($"[LevelCdnUpload] Bắt đầu upload bản {Variant} ({LevelUploadPlan.ScopeLabel(scope)}): {fileCount} file, {totalBytes / 1024} KB -> {RemoteDest}");
            message = "";
            uploadJob = Storage.StartUpload(Target, ServerDataDir, scope);
            EditorApplication.update += WatchUpload;
            return true;
        }

        private static void WatchUpload()
        {
            uploadJob.Tick();
            if (!uploadJob.IsDone) return;

            EditorApplication.update -= WatchUpload;
            ILevelUploadJob finished = uploadJob;
            uploadJob = null;
            if (finished.Succeeded) Debug.Log($"[LevelCdnUpload] {finished.Message}");
            else Debug.LogError($"[LevelCdnUpload] {finished.Message}");
            Action<bool, string> callback = uploadFinished;
            uploadFinished = null;
            callback?.Invoke(finished.Succeeded, finished.Message);
        }

        // ======================================================
        // ============ CHỐT CHẶN GHI ĐÈ BUNDLE TRÊN CDN =========
        // ======================================================
        // Với kho sau CDN, bundle được cache immutable 1 năm: ghi đè một bundle cùng tên khác nội dung trên kho không cập nhật bản ở
        // edge, người chơi nhận bundle cũ với CRC mới trong catalog -> "CRC Mismatch".
        // Kho có phiên bản (CCD) không dính cache ở edge, nhưng máy đã tải bundle cũ vẫn gặp đúng lỗi đó.

        public static List<string> BuildPurgeUrls(IEnumerable<string> bundleNames)
        {
            List<string> urls = new List<string>();
            LevelCdnSettings settings = Settings;
            if (!HasVariant || !IsUsable(settings)) return urls;
            string baseUrl = LevelCdn.BuildPublicBaseUrl(settings, Variant, ActiveBuildTargetName);
            foreach (string name in bundleNames) urls.Add($"{baseUrl}/{name}");
            return urls;
        }

        /// <summary>
        /// false = không kiểm tra được (error có nội dung). true + conflicts rỗng = an toàn.
        /// conflicts = bundle cùng tên trên kho nhưng khác nội dung với bản sắp upload.
        /// </summary>
        public static bool CheckOverwrite(LevelUploadScope scope, out List<string> conflicts, out string localRevision,
            out string remoteRevision, out string error)
        {
            conflicts = new List<string>();
            localRevision = null;
            remoteRevision = null;
            if (!TryListRemoteFiles(out List<RemoteFileInfo> remote, out error, withMd5: true)) return false;

            Dictionary<string, string> local = new Dictionary<string, string>();
            foreach (string file in Directory.GetFiles(ServerDataDir))
            {
                string name = Path.GetFileName(file);
                if (!LevelUploadPlan.IsBundle(name) || !LevelUploadPlan.IsIncluded(name, scope)) continue;
                local[name] = LevelUploadPlan.ComputeMd5(file);
            }

            Dictionary<string, string> remoteMd5 = new Dictionary<string, string>();
            foreach (RemoteFileInfo f in remote)
            {
                if (!local.TryGetValue(f.Path, out string md5)) continue;
                remoteMd5[f.Path] = LevelUploadPlan.ResolveRemoteMd5(f.Hashes, Path.Combine(ServerDataDir, f.Path), md5);
            }

            conflicts = LevelUploadPlan.FindOverwriteConflicts(local, remoteMd5);
            if (conflicts.Count == 0) return true;

            byte[] buffer = new byte[64];
            int read;
            using (FileStream stream = File.OpenRead(Path.Combine(ServerDataDir, conflicts[0]))) read = stream.Read(buffer, 0, buffer.Length);
            localRevision = LevelUploadPlan.ParseUnityRevision(System.Text.Encoding.ASCII.GetString(buffer, 0, read));
            if (Storage.TryReadText(Target, conflicts[0], 64, out string head, out _))
                remoteRevision = LevelUploadPlan.ParseUnityRevision(head);
            return true;
        }

        // ======================================================
        // ============== DỌN FILE CŨ TRÊN CDN ==================
        // ======================================================
        // Upload không bao giờ xoá trên đích; bundle tên theo hash nên mỗi lần sửa level là một chunk mới nằm cạnh chunk cũ.
        // Dọn là bước riêng, làm sau, vì xoá trong lúc upload là xoá trước khi catalog mới lên.

        /// <summary>Liệt kê file đang có trên CDN của variant + platform hiện tại. withMd5 = true lấy kèm MD5 (chốt chặn ghi đè).</summary>
        public static bool TryListRemoteFiles(out List<RemoteFileInfo> files, out string error, bool withMd5 = false)
        {
            files = new List<RemoteFileInfo>();
            if (!CheckUploadConfig(out error)) return false;
            if (!CheckVariantAndTarget(out error)) return false;

            return Storage.TryListFiles(Target, withMd5, out files, out error);
        }

        /// <summary>
        /// File trên CDN không có trong ServerData hiện tại và cũ hơn graceDays. null kèm lỗi nếu ServerData chưa được build
        /// cho đúng variant (không biết file nào đang dùng thì không được xoá gì).
        /// </summary>
        public static List<RemoteFileInfo> FindStaleRemoteFiles(List<RemoteFileInfo> remote, int graceDays, out string error)
        {
            if (!CheckUploadConfig(out error)) return null;
            if (!CheckVariantAndTarget(out error)) return null;

            if (!Directory.Exists(ServerDataDir) || Directory.GetFiles(ServerDataDir).Length == 0)
            {
                error = "Chưa có ServerData. Bấm 'Build Levels' trước để biết file nào đang được dùng.";
                return null;
            }

            if (!CheckServerData(out error)) return null;

            // ServerData phải chính là thứ đang chạy trên CDN, nếu không bundle đang dùng sẽ bị coi là rác.
            string hashPath = Path.Combine(ServerDataDir, LevelCdn.CatalogHashFileName);
            string localHash = File.Exists(hashPath) ? File.ReadAllText(hashPath) : "";
            Storage.TryReadText(Target, LevelCdn.CatalogHashFileName, 0, out string remoteHash, out _);
            if (!LevelUploadPlan.CanClean(localHash, remoteHash, out error)) return null;

            List<string> current = Directory.GetFiles(ServerDataDir).Select(Path.GetFileName).ToList();
            error = null;
            return LevelUploadPlan.FindStale(remote, current, graceDays, DateTime.UtcNow);
        }

        /// <summary>
        /// Xoá các file người dùng đã xác nhận, nhưng KIỂM TRA LẠI ngay trước khi xoá: liệt kê lại CDN, chạy lại
        /// FindStaleRemoteFiles (marker, hash catalog local == live, ân hạn graceDays = giá trị đã dùng lúc quét) và chỉ xoá
        /// giao của danh sách đã xác nhận với danh sách rác mới. Giữa lúc quét và lúc bấm xoá có thể đã có Build / Upload
        /// (của máy này hoặc người khác) làm catalog live dùng lại một bundle từng là rác.
        /// Kiểm tra lại thất bại thì không xoá gì, false kèm lý do. skipped = số file đã xác nhận nhưng không còn là rác.
        /// KHÔNG hỏi xác nhận (nơi gọi chịu trách nhiệm hỏi).
        /// </summary>
        public static bool DeleteRemoteFiles(List<RemoteFileInfo> confirmed, int graceDays, out int deleted, out int skipped,
            out string output)
        {
            deleted = 0;
            skipped = 0;
            output = "";
            if (confirmed == null || confirmed.Count == 0) return true;

            if (!TryListRemoteFiles(out List<RemoteFileInfo> remote, out string error))
            {
                output = $"Liệt kê lại CDN thất bại, không xoá gì: {error}";
                return false;
            }

            List<RemoteFileInfo> fresh = FindStaleRemoteFiles(remote, graceDays, out error);
            if (fresh == null)
            {
                output = $"Kiểm tra lại trước khi xoá thất bại, không xoá gì: {error}";
                return false;
            }

            List<RemoteFileInfo> toDelete = LevelUploadPlan.IntersectConfirmedStale(confirmed, fresh);
            skipped = confirmed.Count - toDelete.Count;
            if (skipped > 0)
            {
                Debug.LogWarning($"[LevelCdnCleanup] {skipped} file đã xác nhận không còn là rác khi kiểm tra lại, bỏ qua.");
            }

            if (toDelete.Count == 0) return true;

            bool ok = Storage.DeleteFiles(Target, toDelete, out output);
            Debug.Log($"[LevelCdnCleanup] Xoá {(ok ? "xong" : "LỖI")} ({toDelete.Count} file)\n{output}");
            if (ok) deleted = toDelete.Count;
            return ok;
        }

        // ======================================================
        // ================== THỬ NƠI TẢI VỀ ====================
        // ======================================================

        /// <summary>
        /// Tải catalog .hash qua đúng URL mà game dùng, rồi so với ServerData. false = game sẽ không tải được gì từ nơi này.
        /// </summary>
        public static bool TestDownload(out string message)
        {
            LevelCdnSettings settings = Settings;
            if (!HasVariant || !IsUsable(settings))
            {
                message = HasVariant ? "Chưa đủ cấu hình nơi tải về." : NoVariantMessage;
                return false;
            }

            string url = $"{LevelCdn.BuildPublicBaseUrl(settings, Variant, ActiveBuildTargetName)}/{LevelCdn.CatalogHashFileName}";
            if (!PublicUrlReader.TryRead(url, 0, out string remoteHash, out string error))
            {
                message = $"Không tải được catalog: {error}\n{url}\n\nChưa upload lần nào cho bản này, hoặc cấu hình nơi tải về sai.";
                return false;
            }

            string hashPath = Path.Combine(ServerDataDir, LevelCdn.CatalogHashFileName);
            string localHash = File.Exists(hashPath) ? File.ReadAllText(hashPath) : "";
            message = $"Tải được catalog (hash {remoteHash.Trim()}).\n{url}\n\n" +
                      (LevelUploadPlan.CanClean(localHash, remoteHash, out _)
                          ? "Đúng là bản build đang có trên máy này."
                          : "Khác bản build trên máy này: chưa upload, máy khác upload, hoặc CDN / badge chưa cập nhật (tối đa khoảng 5 phút).");
            return true;
        }

        // ======================================================
        // ================ MENU KHÔNG DIALOG ===================
        // ======================================================

        [MenuItem(MenuRoot + "Setup")]
        private static void SetupMenu() => SetupAll(out _);

        [MenuItem(MenuRoot + "Build Levels")]
        private static void BuildLevelsMenu() => BuildLevels(out _);

        [MenuItem(MenuRoot + "Restore App Layout")]
        private static void RestoreAppLayoutMenu()
        {
            RestoreAppLayout();
            AssetDatabase.SaveAssets();
            Debug.Log("[LevelCdnSetup] Đã trả Addressables settings về trạng thái của app.");
        }

        [MenuItem(MenuRoot + "Log Status")]
        private static void LogStatusMenu()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            int mainCount = settings?.FindGroup(MainGroupName)?.entries.Count ?? 0;
            int testCount = settings?.FindGroup(TestGroupName)?.entries.Count ?? 0;
            int serverFiles = Directory.Exists(ServerDataDir) ? Directory.GetFiles(ServerDataDir).Length : 0;
            Debug.Log($"[LevelCdnStatus] variant={Variant ?? "(none)"} target={ActiveBuildTargetName} levelsLayout={IsLevelsLayoutActive} " +
                      $"main={mainCount} test={testCount} hostMax={GetHostMaxLevel()} settings={(Settings != null ? "ok" : "(none)")} " +
                      $"serverData={serverFiles} built={GetBuiltVariant() ?? "(none)"} url={RuntimeCatalogUrl} upload={RemoteDest} machine={(CheckMachine(out string machineError) ? "ok" : machineError)}");
        }
    }
}
