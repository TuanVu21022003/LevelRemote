using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Cửa sổ quản lý level CDN: nhập cấu hình kết nối, Setup, Build Levels (bundle + catalog_levels.*), upload, dọn CDN.
    /// Variant (Cheat / Release) tự nhận từ scripting define của Build Profile đang active, KHÔNG cho chọn tay để không thể
    /// build bản này upload nhầm bản kia. Đây là nơi duy nhất mở dialog; mọi việc thật nằm ở LevelCdnSetup.
    /// </summary>
    public class LevelCdnWindow : EditorWindow
    {
        // Không đặt thẳng "Tools/Level CDN": đường đó đã là submenu (Setup, Build Levels... của LevelCdnSetup), Unity không
        // cho một mục vừa là lệnh vừa là submenu.
        [MenuItem("Tools/Level CDN/Open Window", priority = -10)]
        public static void Open()
        {
            LevelCdnWindow window = GetWindow<LevelCdnWindow>("Level CDN");
            window.minSize = new Vector2(480, 600);
        }

        // Trạng thái rclone (null = chưa kiểm tra).
        private static bool? rcloneInstalled;
        private static bool? remoteConfigured;
        private static string checkedRemoteName;

        // Form nhập khoá chỉ nằm trong RAM tới khi bấm Lưu (ghi vào rclone.conf), KHÔNG lưu vào EditorPrefs hay project.
        // NonSerialized: Unity không ghi các field này vào layout cửa sổ (Library) hay giữ chúng qua domain reload.
        [System.NonSerialized] private string accountId = "";
        [System.NonSerialized] private string accessKey = "";
        [System.NonSerialized] private string secretKey = "";
        private bool showConnection = true;
        private bool showKeys;

        private bool showCleanup;
        private int cleanupGraceDays = 7;
        private Vector2 scroll;

        // Kết quả quét chỉ đúng tại thời điểm quét: static để RunBuild / RunUpload (static) xoá được, và nhớ kèm số ngày ân
        // hạn đã dùng. Lúc bấm xoá, LevelCdnSetup.DeleteRemoteFiles vẫn kiểm tra lại với đúng giá trị này.
        private static List<RemoteFileInfo> staleFiles;
        private static int scannedGraceDays;
        private static string cleanupStatus;
        private Vector2 cleanupScroll;

        private static readonly string[] UploadScopeLabels = { "Cả level gốc + test", "Chỉ level gốc", "Chỉ level test" };
        private static int uploadScopeIndex;

        // Nhắc purge cache của lần upload đang chạy, nối vào thông báo khi upload xong.
        private static string pendingPurgeNote;

        private void OnInspectorUpdate() => Repaint();

        private void OnEnable()
        {
            RefreshRcloneStatus();
            LevelCdnSettings settings = LevelCdnSetup.Settings;
            showConnection = settings == null || !settings.IsUploadConfigured;
            showKeys = remoteConfigured != true;
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Space(8);
            DrawVariantBanner();
            GUILayout.Space(8);

            LevelCdnSettings settings = LevelCdnSetup.Settings;
            if (settings == null)
            {
                DrawCreateSettings();
                EditorGUILayout.EndScrollView();
                return;
            }

            DrawConnection(settings);
            GUILayout.Space(4);
            DrawKeys(settings);
            GUILayout.Space(8);

            if (!LevelCdnSetup.HasVariant)
            {
                EditorGUILayout.HelpBox(LevelCdnSetup.NoVariantMessage, MessageType.Error);
                EditorGUILayout.EndScrollView();
                return;
            }

            DrawInfo(settings);
            GUILayout.Space(12);
            DrawButtons(settings);
            GUILayout.Space(12);
            DrawCleanup(settings);
            EditorGUILayout.EndScrollView();
        }

        private void DrawVariantBanner()
        {
            bool isCheat = LevelCdnSetup.Variant == LevelCdn.VariantCheat;
            bool isRelease = LevelCdnSetup.Variant == LevelCdn.VariantRelease;
            Color background = isCheat ? new Color(0.95f, 0.65f, 0.1f, 0.45f)
                : isRelease ? new Color(0.25f, 0.75f, 0.35f, 0.45f)
                : new Color(0.9f, 0.2f, 0.2f, 0.45f);
            string label = LevelCdnSetup.HasVariant
                ? $"BẢN {LevelCdnSetup.Variant.ToUpperInvariant()}"
                : "CHƯA CHỌN BUILD PROFILE";

            Rect rect = GUILayoutUtility.GetRect(0, 42, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect, background);
            GUIStyle style = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(rect, label, style);
        }

        // =========================================================
        // Cấu hình kết nối (công khai, lưu vào asset LevelCdnSettings)
        // =========================================================

        private static void DrawCreateSettings()
        {
            EditorGUILayout.HelpBox(
                "Game chưa có asset LevelCdnSettings. Khi chưa có asset này module không hoạt động và game chơi level bake như thường.\n" +
                $"Bấm nút dưới để tạo ở {LevelCdnSetup.SettingsAssetPath}, rồi nhập thông tin kết nối.",
                MessageType.Info);
            if (GUILayout.Button("Tạo LevelCdnSettings", GUILayout.Height(30)))
            {
                LevelCdnSettings created = LevelCdnSetup.CreateSettings();
                EditorGUIUtility.PingObject(created);
            }
        }

        private void DrawConnection(LevelCdnSettings settings)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string status = settings.IsUploadConfigured ? "đủ" : settings.IsRuntimeConfigured ? "thiếu phần upload" : "CHƯA nhập";
                showConnection = EditorGUILayout.Foldout(showConnection, $"Cấu hình kết nối  ({status})", true);
                if (!showConnection) return;

                EditorGUILayout.LabelField("Các giá trị dưới đây là công khai, lưu vào asset LevelCdnSettings và commit được.", EditorStyles.miniLabel);

                SerializedObject serialized = new SerializedObject(settings);
                serialized.Update();

                EditorGUILayout.LabelField("Game dùng lúc chạy", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.host)), new GUIContent("Host CDN"));
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.gamePrefix)), new GUIContent("Prefix game"));
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.bakedOnlyMaxLevel)), new GUIContent("Level đầu chỉ dùng bản bake"));

                GUILayout.Space(4);
                EditorGUILayout.LabelField("Kho lưu trữ (upload)", EditorStyles.boldLabel);
                SerializedProperty provider = serialized.FindProperty(nameof(LevelCdnSettings.provider));
                EditorGUILayout.PropertyField(provider, new GUIContent("Loại kho"));
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.bucketName)), new GUIContent("Bucket"));
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.rcloneRemote)), new GUIContent("rclone remote"));
                if (provider.enumValueIndex == (int)LevelCdnStorageProvider.S3Compatible)
                {
                    EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.s3Endpoint)), new GUIContent("S3 endpoint"));
                    EditorGUILayout.PropertyField(serialized.FindProperty(nameof(LevelCdnSettings.s3Region)), new GUIContent("S3 region"));
                }

                GUILayout.Space(4);
                EditorGUILayout.LabelField("File level của game", EditorStyles.boldLabel);
                DrawFolderField(serialized.FindProperty(nameof(LevelCdnSettings.levelFolder)), "Thư mục level");
                DrawFolderField(serialized.FindProperty(nameof(LevelCdnSettings.testLevelFolder)), "Thư mục level test");

                if (serialized.ApplyModifiedProperties())
                {
                    EditorUtility.SetDirty(settings);
                    LevelCdnSettings.ResetCache();
                    RefreshRcloneStatus();
                }

                if (!string.IsNullOrEmpty(settings.Host) && !settings.Host.StartsWith("https://"))
                {
                    EditorGUILayout.HelpBox("Host CDN nên bắt đầu bằng https:// (Android chặn http theo mặc định).", MessageType.Warning);
                }

                if (settings.LevelFolder.Length > 0 && !AssetDatabase.IsValidFolder(settings.LevelFolder))
                {
                    EditorGUILayout.HelpBox($"Thư mục level '{settings.LevelFolder}' không tồn tại trong project.", MessageType.Error);
                }
            }
        }

        private static void DrawFolderField(SerializedProperty property, string label)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(property, new GUIContent(label));
                if (!GUILayout.Button("Chọn...", GUILayout.Width(60))) return;

                string start = AssetDatabase.IsValidFolder(property.stringValue) ? property.stringValue : "Assets";
                string picked = EditorUtility.OpenFolderPanel(label, start, "");
                if (string.IsNullOrEmpty(picked)) return;

                string projectRoot = Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/') ?? "";
                picked = picked.Replace('\\', '/');
                if (!picked.StartsWith(projectRoot + "/Assets"))
                {
                    EditorUtility.DisplayDialog(label, "Thư mục phải nằm trong Assets/ của project.", "OK");
                    return;
                }

                property.stringValue = picked.Substring(projectRoot.Length + 1);
                // OpenFolderPanel làm hỏng layout của lượt OnGUI này; thoát để Unity vẽ lại từ đầu.
                property.serializedObject.ApplyModifiedProperties();
                GUIUtility.ExitGUI();
            }
        }

        // =========================================================
        // Khoá truy cập kho (bí mật): ghi vào rclone.conf của máy
        // =========================================================

        private void DrawKeys(LevelCdnSettings settings)
        {
            string remote = settings.RcloneRemote;
            if (checkedRemoteName != remote) RefreshRcloneStatus();

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string status = rcloneInstalled != true
                    ? "rclone: CHƯA CÀI"
                    : remote.Length == 0 ? "chưa đặt tên rclone remote ở trên"
                    : remoteConfigured == true ? $"rclone: OK, remote '{remote}' sẵn sàng" : $"rclone: đã cài, remote '{remote}' CHƯA cấu hình";
                showKeys = EditorGUILayout.Foldout(showKeys, $"Khoá truy cập kho  ({status})", true);
                if (!showKeys) return;

                if (rcloneInstalled != true)
                {
                    DrawInstallRclone();
                    return;
                }

                EditorGUILayout.LabelField($"rclone: {RcloneRunner.RclonePath}", EditorStyles.miniLabel);
                if (remote.Length == 0 || settings.BucketName.Length == 0)
                {
                    EditorGUILayout.HelpBox("Nhập 'Bucket' và 'rclone remote' ở phần Cấu hình kết nối trước.", MessageType.Warning);
                    return;
                }

                bool isR2 = settings.provider == LevelCdnStorageProvider.CloudflareR2;
                if (isR2)
                {
                    EditorGUILayout.LabelField($"Lấy 3 giá trị từ Cloudflare: R2 > Manage R2 API Tokens (token Object Read & Write của bucket {settings.BucketName}).", EditorStyles.wordWrappedMiniLabel);
                    accountId = EditorGUILayout.TextField("Account ID", accountId);
                }
                else
                {
                    EditorGUILayout.LabelField($"Access key của kho S3 tại {settings.s3Endpoint}, có quyền đọc ghi bucket {settings.BucketName}.", EditorStyles.wordWrappedMiniLabel);
                    if (string.IsNullOrWhiteSpace(settings.s3Endpoint))
                    {
                        EditorGUILayout.HelpBox("Nhập 'S3 endpoint' ở phần Cấu hình kết nối trước.", MessageType.Warning);
                    }
                }

                accessKey = EditorGUILayout.TextField("Access Key ID", accessKey);
                secretKey = EditorGUILayout.PasswordField("Secret Access Key", secretKey);
                EditorGUILayout.LabelField("Khoá chỉ được ghi vào rclone.conf của máy này, không lưu vào project hay git.", EditorStyles.miniLabel);

                bool missing = string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey)
                               || (isR2 ? string.IsNullOrWhiteSpace(accountId) : string.IsNullOrWhiteSpace(settings.s3Endpoint));
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(missing))
                    {
                        if (GUILayout.Button("Lưu khoá vào rclone", GUILayout.Height(26))) SaveRcloneConfig(settings);
                    }

                    using (new EditorGUI.DisabledScope(remoteConfigured != true))
                    {
                        if (GUILayout.Button("Test kết nối bucket", GUILayout.Height(26))) TestRcloneConnection(settings);
                    }
                }
            }

            if (remoteConfigured != true)
            {
                EditorGUILayout.HelpBox("Upload sẽ thất bại cho tới khi khoá truy cập kho được lưu ở trên.", MessageType.Warning);
            }
        }

        private void DrawInstallRclone()
        {
            bool isWindows = RcloneRunner.IsWindowsEditor;
            string installCommand = isWindows ? "winget install Rclone.Rclone" : "brew install rclone";
            EditorGUILayout.HelpBox(
                "Chưa tìm thấy rclone trên máy.\n" +
                (isWindows
                    ? "Bấm 'Cài rclone' bên dưới (mở cửa sổ cmd chạy winget, chờ nó báo xong), "
                    : $"Bấm nút bên dưới để copy lệnh '{installCommand}', dán vào Terminal chạy xong, ") +
                "rồi quay lại bấm 'Kiểm tra lại'. Không cần khởi động lại Unity.",
                MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (isWindows)
                {
                    if (GUILayout.Button("Cài rclone (winget)", GUILayout.Height(26)))
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = "/k " + installCommand,
                            UseShellExecute = true,
                        });
                    }
                }
                else if (GUILayout.Button("Copy lệnh cài (brew)", GUILayout.Height(26)))
                {
                    EditorGUIUtility.systemCopyBuffer = installCommand;
                    EditorUtility.DisplayDialog("Cài rclone",
                        $"Đã copy lệnh:\n{installCommand}\n\nMở Terminal, dán và chạy. Xong quay lại bấm 'Kiểm tra lại'.", "OK");
                }

                if (GUILayout.Button("Kiểm tra lại", GUILayout.Height(26))) RefreshRcloneStatus();
            }
        }

        private static void RefreshRcloneStatus()
        {
            RcloneRunner.InvalidateCache();
            LevelCdnSettings settings = LevelCdnSetup.Settings;
            string remote = settings != null ? settings.RcloneRemote : "";
            checkedRemoteName = remote;
            rcloneInstalled = RcloneRunner.RclonePath != null;
            remoteConfigured = rcloneInstalled == true && remote.Length > 0
                               && RcloneRunner.Run("listremotes", out string remotes)
                               && remotes.Split('\n').Any(line => line.Trim() == remote + ":");
        }

        private void SaveRcloneConfig(LevelCdnSettings settings)
        {
            string id = accountId.Trim();
            string key = accessKey.Trim();
            string secret = secretKey.Trim();
            string remote = settings.RcloneRemote;
            bool isR2 = settings.provider == LevelCdnStorageProvider.CloudflareR2;

            if (isR2 && id.Length != 32 &&
                !EditorUtility.DisplayDialog("Khoá truy cập kho",
                    $"Account ID thường là chuỗi hex 32 ký tự, bạn nhập {id.Length} ký tự.\nVẫn lưu?", "Lưu", "Huỷ"))
            {
                return;
            }

            string args;
            if (isR2)
            {
                args = $"config create {remote} s3 provider=Cloudflare access_key_id={key} secret_access_key={secret} " +
                       $"endpoint=https://{id}.r2.cloudflarestorage.com no_check_bucket=true";
            }
            else
            {
                string region = (settings.s3Region ?? "").Trim();
                args = $"config create {remote} s3 provider=Other access_key_id={key} secret_access_key={secret} " +
                       $"endpoint={settings.s3Endpoint.Trim()} no_check_bucket=true" +
                       (region.Length > 0 ? $" region={region}" : "");
            }

            // KHÔNG Debug.Log args hay output của lệnh này: chúng chứa secret key.
            bool saved;
            string output;
            try
            {
                saved = RcloneRunner.Run(args, out output);
            }
            finally
            {
                // Lưu được hay không cũng xoá khoá khỏi form: muốn thử lại thì nhập lại.
                accessKey = "";
                secretKey = "";
            }

            if (saved)
            {
                RefreshRcloneStatus();
                EditorUtility.DisplayDialog("Khoá truy cập kho", $"Đã lưu remote '{remote}' vào rclone.conf.\nBấm 'Test kết nối bucket' để kiểm tra.", "OK");
            }
            else
            {
                string scrubbed = string.IsNullOrEmpty(secret) ? output : output.Replace(secret, "***");
                EditorUtility.DisplayDialog("Khoá truy cập kho", $"Lưu thất bại:\n{scrubbed}", "OK");
            }
        }

        private static void TestRcloneConnection(LevelCdnSettings settings)
        {
            if (RcloneRunner.Run($"lsjson {LevelCdn.BuildRemoteBucket(settings)} --max-depth 1", out string output))
            {
                EditorUtility.DisplayDialog("Test kết nối", $"Kết nối bucket {settings.BucketName} OK!", "OK");
            }
            else
            {
                EditorUtility.DisplayDialog("Test kết nối",
                    $"Kết nối thất bại:\n{output}\n\nKiểm tra lại Access Key / Secret / Account ID (hoặc endpoint) và token có scope đúng bucket không.", "OK");
            }
        }

        // =========================================================
        // Thông tin
        // =========================================================

        private static void DrawInfo(LevelCdnSettings settings)
        {
            string target = LevelCdnSetup.ActiveBuildTargetName;
            EditorGUILayout.LabelField("Build target", target);
            if (!LevelCdnSetup.IsActiveBuildTargetSupported)
            {
                EditorGUILayout.HelpBox(LevelCdnSetup.UnsupportedBuildTargetMessage, MessageType.Error);
            }

            EditorGUILayout.LabelField("Catalog runtime", LevelCdnSetup.RuntimeCatalogUrl);
            EditorGUILayout.LabelField("Upload tới", $"{settings.BucketName}/{LevelCdnSetup.UploadPrefix}/{target}");

            int hostMax = LevelCdnSetup.GetHostMaxLevel();
            if (hostMax > 0)
            {
                EditorGUILayout.LabelField("Level upload", $"1..{hostMax} (theo max level của game)");
            }
            else
            {
                EditorGUILayout.LabelField("Level upload", "mọi file Level_{n} trong thư mục level");
                EditorGUILayout.HelpBox(
                    "Game chưa đăng ký ILevelHost ở Editor (LevelRemote.SetHost): tool không biết max level và KHÔNG kiểm tra được nội dung file level trước khi build.",
                    MessageType.Warning);
            }

            if (LevelCdnSetup.IsLevelsLayoutActive)
            {
                EditorGUILayout.HelpBox(
                    "Addressables settings đang ở trạng thái tạm của Build Levels (build remote + remote catalog), chỉ hợp lệ trong lúc build.\n" +
                    "Hãy restore ngay để không build app hay commit nhầm.",
                    MessageType.Error);
                if (GUILayout.Button("Restore về trạng thái của app", GUILayout.Height(26)))
                {
                    LevelCdnSetup.RestoreAppLayout();
                    AssetDatabase.SaveAssets();
                }
            }

            bool editorCatalog = EditorPrefs.GetBool(LevelCatalog.EditorEnabledPrefKey, false);
            bool newEditorCatalog = EditorGUILayout.ToggleLeft(
                new GUIContent("Editor play mode nạp catalog CDN",
                    "Bật khi muốn thử đúng đường CDN trong Editor. Tắt (mặc định) thì Play mode chơi thẳng level của game, module đứng ngoài."),
                editorCatalog);
            if (newEditorCatalog != editorCatalog) EditorPrefs.SetBool(LevelCatalog.EditorEnabledPrefKey, newEditorCatalog);

            string dir = LevelCdnSetup.ServerDataDir;
            if (Directory.Exists(dir) && Directory.GetFiles(dir).Length > 0)
            {
                FileInfo[] files = new DirectoryInfo(dir).GetFiles();
                long sizeKb = files.Sum(f => f.Length) / 1024;
                EditorGUILayout.LabelField("ServerData", $"{files.Length} file, {sizeKb} KB, build lúc {Directory.GetLastWriteTime(dir):HH:mm dd/MM}");

                if (!LevelUploadPlan.CanUpload(LevelCdnSetup.GetBuiltVariant(), LevelCdnSetup.Variant, out string reason))
                {
                    EditorGUILayout.HelpBox(reason, MessageType.Warning);
                }
            }
            else
            {
                EditorGUILayout.HelpBox("Chưa có ServerData. Bấm 'Build Levels'.", MessageType.Info);
            }
        }

        // =========================================================
        // Nút chính
        // =========================================================

        private void DrawButtons(LevelCdnSettings settings)
        {
            bool uploading = LevelCdnSetup.IsUploading;
            if (!LevelCdnSetup.CheckBuildConfig(out string configError))
            {
                EditorGUILayout.HelpBox(configError, MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(uploading || configError != null))
            {
                if (GUILayout.Button("1. Setup  (đánh dấu entry 1..Max cho group level)", GUILayout.Height(30)))
                {
                    EditorApplication.delayCall += RunSetup;
                }

                if (GUILayout.Button("2. Build Levels  (bundle remote + catalog_levels, máy nào cũng build được)", GUILayout.Height(30)))
                {
                    EditorApplication.delayCall += () => RunBuild(null);
                }

                GUILayout.Space(6);

                uploadScopeIndex = EditorGUILayout.Popup("Phạm vi upload", uploadScopeIndex, UploadScopeLabels);
                LevelUploadScope scope = (LevelUploadScope)uploadScopeIndex;
                if (scope != LevelUploadScope.All)
                {
                    EditorGUILayout.HelpBox(
                        "Catalog luôn upload kèm. Chỉ dùng phạm vi một phần khi phần còn lại KHÔNG thay đổi so với lần upload trước.",
                        MessageType.Warning);
                }

                using (new EditorGUI.DisabledScope(!settings.IsUploadConfigured))
                {
                    if (GUILayout.Button($"3. Upload lên kho  (bản {LevelCdnSetup.Variant})", GUILayout.Height(30)))
                    {
                        EditorApplication.delayCall += () => RunUpload(scope);
                    }

                    GUILayout.Space(8);

                    GUIStyle accent = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 13 };
                    if (GUILayout.Button($"Build Levels + Upload\n(bản {LevelCdnSetup.Variant}, cập nhật level cho mọi bản app)", accent, GUILayout.Height(44)))
                    {
                        EditorApplication.delayCall += () => RunBuild(() => RunUpload(scope));
                    }
                }
            }

            if (uploading)
            {
                EditorGUILayout.HelpBox("Đang upload... theo dõi Console (tag [LevelCdnUpload]).", MessageType.Info);
            }
        }

        private static void RunSetup()
        {
            bool ok = LevelCdnSetup.SetupAll(out string message);
            EditorUtility.DisplayDialog("Setup", (ok ? "Setup xong.\n\n" : "Setup CHƯA ĐẠT.\n\n") + message, "OK");
        }

        private static void RunBuild(System.Action onSuccess)
        {
            InvalidateStaleScan("ServerData vừa được build lại, kết quả quét cũ không còn đúng. Bấm 'Quét file cũ' lại.");
            if (!LevelCdnSetup.BuildLevels(out string message))
            {
                EditorUtility.DisplayDialog("Build Levels", $"Build lỗi:\n{message}", "OK");
                return;
            }

            if (onSuccess != null) onSuccess();
            else EditorUtility.DisplayDialog("Build Levels", $"Build xong.\n\n{message}", "OK");
        }

        private static void RunUpload(LevelUploadScope scope)
        {
            InvalidateStaleScan("Vừa upload lên CDN, kết quả quét cũ không còn đúng. Bấm 'Quét file cũ' lại.");
            if (!LevelCdnSetup.CheckUploadConfig(out string configError))
            {
                EditorUtility.DisplayDialog("Upload", configError, "OK");
                return;
            }

            if (!LevelCdnSetup.IsActiveBuildTargetSupported)
            {
                EditorUtility.DisplayDialog("Upload", LevelCdnSetup.UnsupportedBuildTargetMessage, "OK");
                return;
            }

            if (!LevelUploadPlan.CanUpload(LevelCdnSetup.GetBuiltVariant(), LevelCdnSetup.Variant, out string reason))
            {
                EditorUtility.DisplayDialog("Upload", reason, "OK");
                return;
            }

            LevelCdnSettings settings = LevelCdnSetup.Settings;
            LevelCdnSetup.DescribeUpload(scope, out int fileCount, out long totalBytes);
            string scopeWarning = scope == LevelUploadScope.All
                ? ""
                : "\n\nCatalog luôn upload kèm. Chỉ dùng phạm vi này khi phần còn lại KHÔNG đổi so với lần upload trước.";
            if (!EditorUtility.DisplayDialog($"Upload, bản {LevelCdnSetup.Variant}",
                    $"Upload {fileCount} file ({totalBytes / 1024} KB), phạm vi: {LevelUploadPlan.ScopeLabel(scope)}\n\n" +
                    $"ServerData/{LevelCdnSetup.ActiveBuildTargetName}  ->  {settings.BucketName}/{LevelCdnSetup.UploadPrefix}/{LevelCdnSetup.ActiveBuildTargetName}{scopeWarning}",
                    $"Upload bản {LevelCdnSetup.Variant}", "Huỷ"))
            {
                return;
            }

            if (!ConfirmNoBundleOverwrite(scope, out string purgeNote)) return;

            pendingPurgeNote = purgeNote;
            if (!LevelCdnSetup.StartUpload(scope, OnUploadFinished, out string message))
            {
                pendingPurgeNote = null;
                EditorUtility.DisplayDialog("Upload", message, "OK");
            }
        }

        private static bool ConfirmNoBundleOverwrite(LevelUploadScope scope, out string purgeNote)
        {
            purgeNote = null;
            EditorUtility.DisplayProgressBar("Upload", "Đang so bundle với file đã có trên CDN...", 0.5f);
            bool checkedOk;
            List<string> conflicts;
            string localRevision, remoteRevision, error;
            try
            {
                checkedOk = LevelCdnSetup.CheckOverwrite(scope, out conflicts, out localRevision, out remoteRevision, out error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (!checkedOk)
            {
                // Nút mặc định (OK) là huỷ: không chứng minh được an toàn thì không upload.
                return !EditorUtility.DisplayDialog("Upload",
                    $"Không kiểm tra được bundle đang có trên CDN:\n{error}\n\n" +
                    "Ghi đè bundle cùng tên khác nội dung làm người chơi lỗi \"CRC Mismatch\".",
                    "Huỷ upload", "Vẫn upload");
            }

            if (conflicts.Count == 0) return true;

            const int maxShown = 8;
            string names = string.Join("\n", conflicts.Take(maxShown).Select(n => "• " + n));
            if (conflicts.Count > maxShown) names += $"\n… và {conflicts.Count - maxShown} file khác";
            string advice = localRevision != null && remoteRevision != null && localRevision != remoteRevision
                ? $"Bản trên CDN build bằng Unity {remoteRevision}, bản này build bằng {localRevision}.\nNên: build lại bằng Unity {remoteRevision} rồi upload."
                : "Nên: build lại cho ra đúng bundle đã có trên CDN (cùng phiên bản Unity, cùng setting Addressables).";
            if (EditorUtility.DisplayDialog("Upload — bundle sẽ bị ghi đè",
                    $"Trên CDN đã có {conflicts.Count} bundle CÙNG TÊN nhưng KHÁC nội dung:\n{names}\n\n" +
                    "CDN cache bundle immutable 1 năm: ghi đè trên kho không cập nhật bản ở edge.\n\n" +
                    $"{advice}\n\nNếu vẫn upload: phải purge cache các URL này trên CDN ngay sau khi upload xong.",
                    "Huỷ upload", "Vẫn upload"))
                return false;

            List<string> urls = LevelCdnSetup.BuildPurgeUrls(conflicts);
            EditorGUIUtility.systemCopyBuffer = string.Join("\n", urls);
            List<List<string>> batches = LevelUploadPlan.BuildPurgeBatches(urls);
            for (int i = 0; i < batches.Count; i++)
            {
                Debug.LogWarning($"[LevelCdnUpload] Cần purge cache trên CDN — lô {i + 1}/{batches.Count}:\n{string.Join("\n", batches[i])}");
            }

            purgeNote = $"Nhớ purge cache {urls.Count} URL bundle vừa bị ghi đè trên CDN (danh sách trong Console, đã copy clipboard).";
            return true;
        }

        private static void OnUploadFinished(bool ok, string message)
        {
            string note = pendingPurgeNote;
            pendingPurgeNote = null;
            if (ok && !string.IsNullOrEmpty(note)) message += "\n\n" + note;
            EditorUtility.DisplayDialog("Upload", message, "OK");
        }

        // =========================================================
        // Dọn file cũ trên CDN
        // =========================================================

        private void DrawCleanup(LevelCdnSettings settings)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showCleanup = EditorGUILayout.Foldout(showCleanup, "Dọn file cũ trên CDN", true);
                if (!showCleanup) return;

                EditorGUILayout.HelpBox(
                    "Upload chỉ thêm file, không xoá. Quét sẽ liệt kê file trên CDN KHÔNG có trong ServerData của lần Build Levels " +
                    "hiện tại và cũ hơn số ngày ân hạn (client còn cầm catalog cũ vẫn tải được chunk cũ trong thời gian đó).",
                    MessageType.Info);

                int graceDays = Mathf.Max(0, EditorGUILayout.IntField(
                    new GUIContent("Ân hạn (ngày)", "Chỉ xoá file cũ hơn số ngày này. 0 = xoá mọi file không còn dùng (không khuyến nghị)."),
                    cleanupGraceDays));
                if (graceDays != cleanupGraceDays)
                {
                    cleanupGraceDays = graceDays;
                    InvalidateStaleScan("Đã đổi số ngày ân hạn, bấm 'Quét file cũ' lại.");
                }

                using (new EditorGUI.DisabledScope(LevelCdnSetup.IsUploading || remoteConfigured != true))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Quét file cũ", GUILayout.Height(26))) ScanStaleRemoteFiles();

                        using (new EditorGUI.DisabledScope(staleFiles == null || staleFiles.Count == 0))
                        {
                            long staleBytes = staleFiles?.Sum(f => f.Size) ?? 0;
                            if (GUILayout.Button($"Xoá {staleFiles?.Count ?? 0} file ({staleBytes / 1024} KB)", GUILayout.Height(26)))
                            {
                                DeleteStaleRemoteFiles();
                            }
                        }
                    }
                }

                if (remoteConfigured != true)
                {
                    EditorGUILayout.HelpBox($"Cần lưu khoá cho remote '{settings.RcloneRemote}' ở phần Khoá truy cập kho trước.", MessageType.Warning);
                }

                if (!string.IsNullOrEmpty(cleanupStatus))
                {
                    EditorGUILayout.LabelField(cleanupStatus, EditorStyles.wordWrappedMiniLabel);
                }

                if (staleFiles == null || staleFiles.Count == 0) return;

                cleanupScroll = EditorGUILayout.BeginScrollView(cleanupScroll, GUILayout.MaxHeight(160));
                foreach (RemoteFileInfo file in staleFiles)
                {
                    EditorGUILayout.LabelField($"{file.Path}  ({file.Size / 1024} KB, {file.ModTime})", EditorStyles.miniLabel);
                }

                EditorGUILayout.EndScrollView();
            }
        }

        private void ScanStaleRemoteFiles()
        {
            staleFiles = null;
            if (!LevelCdnSetup.TryListRemoteFiles(out List<RemoteFileInfo> remote, out string error))
            {
                cleanupStatus = "Liệt kê thất bại: " + error;
                return;
            }

            List<RemoteFileInfo> stale = LevelCdnSetup.FindStaleRemoteFiles(remote, cleanupGraceDays, out error);
            if (stale == null)
            {
                cleanupStatus = error;
                return;
            }

            staleFiles = stale;
            scannedGraceDays = cleanupGraceDays;
            cleanupStatus = $"CDN ({LevelCdnSetup.RemoteDest}) có {remote.Count} file, {remote.Sum(f => f.Size) / 1024} KB. " +
                            $"Không còn dùng và cũ hơn {scannedGraceDays} ngày: {stale.Count} file, {stale.Sum(f => f.Size) / 1024} KB.";
        }

        private static void InvalidateStaleScan(string reason)
        {
            if (staleFiles == null) return;
            staleFiles = null;
            cleanupStatus = reason;
        }

        private void DeleteStaleRemoteFiles()
        {
            if (staleFiles == null || staleFiles.Count == 0) return;

            List<RemoteFileInfo> confirmed = staleFiles;
            int graceDays = scannedGraceDays;
            long staleBytes = confirmed.Sum(f => f.Size);
            if (!EditorUtility.DisplayDialog($"Xoá file cũ trên CDN, bản {LevelCdnSetup.Variant}",
                    $"Xoá {confirmed.Count} file ({staleBytes / 1024} KB) khỏi\n{LevelCdnSetup.RemoteDest}\n\n" +
                    $"Chỉ xoá file không có trong ServerData hiện tại và cũ hơn {graceDays} ngày (giá trị lúc quét). " +
                    "CDN sẽ được kiểm tra lại ngay trước khi xoá; file nào không còn là rác sẽ được giữ lại.",
                    "Xoá", "Huỷ"))
            {
                return;
            }

            bool ok = LevelCdnSetup.DeleteRemoteFiles(confirmed, graceDays, out int deleted, out int skipped, out string output);
            // Dù thành công hay không, danh sách cũ không còn dùng được nữa.
            staleFiles = null;
            string skippedNote = skipped > 0 ? $"\nBỏ qua {skipped} file không còn là rác khi kiểm tra lại." : "";
            cleanupStatus = ok
                ? $"Đã xoá {deleted} file.{skippedNote} Bấm 'Quét file cũ' để kiểm tra lại."
                : $"Không xoá: {output}";
            EditorUtility.DisplayDialog("Dọn file cũ",
                ok ? $"Xoá xong {deleted}/{confirmed.Count} file.{skippedNote}" : $"Không xoá được:\n{output}", "OK");
        }
    }
}
