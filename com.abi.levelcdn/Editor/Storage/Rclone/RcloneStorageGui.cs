using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Form chung cho kho dùng rclone: bucket, tên remote, cài rclone, nhập khoá. Khoá chỉ nằm trong RAM tới khi bấm Lưu (ghi
    /// vào rclone.conf của máy), KHÔNG vào project, EditorPrefs hay log.
    /// </summary>
    public abstract class RcloneStorageGui : ILevelStorageGui
    {
        private const string Title = "Khoá truy cập kho";

        private string accessKey = "";
        private string secretKey = "";

        public abstract string StorageId { get; }

        public virtual void DrawConfig(SerializedObject settings)
        {
            EditorGUILayout.PropertyField(settings.FindProperty(nameof(LevelCdnSettings.bucketName)), new GUIContent("Bucket"));
            EditorGUILayout.PropertyField(settings.FindProperty(nameof(LevelCdnSettings.rcloneRemote)), new GUIContent("rclone remote"));
        }

        public void Refresh() => RcloneRemotes.Refresh();

        /// <summary>Chỉ dẫn lấy khoá và các ô riêng của loại kho.</summary>
        protected abstract void DrawExtraKeyFields(LevelCdnSettings settings);

        protected abstract bool AreExtraKeysFilled(LevelCdnSettings settings);

        /// <summary>false khi người dùng chọn không lưu nữa.</summary>
        protected virtual bool ConfirmSave() => true;

        /// <summary>Tham số "provider=... endpoint=..." cho rclone config create.</summary>
        protected abstract string BuildProviderArgs(LevelCdnSettings settings);

        public void DrawMachineSetup(LevelCdnSettings settings)
        {
            if (!RcloneRemotes.IsInstalled)
            {
                DrawInstall();
                return;
            }

            EditorGUILayout.LabelField($"rclone: {RcloneRunner.RclonePath}", EditorStyles.miniLabel);
            if (settings.RcloneRemote.Length == 0 || settings.BucketName.Length == 0)
            {
                EditorGUILayout.HelpBox("Nhập 'Bucket' và 'rclone remote' ở phần Cấu hình kết nối trước.", MessageType.Warning);
                return;
            }

            DrawExtraKeyFields(settings);
            accessKey = EditorGUILayout.TextField("Access Key ID", accessKey);
            secretKey = EditorGUILayout.PasswordField("Secret Access Key", secretKey);
            EditorGUILayout.LabelField("Khoá chỉ được ghi vào rclone.conf của máy này, không lưu vào project hay git.", EditorStyles.miniLabel);

            bool missing = string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || !AreExtraKeysFilled(settings);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(missing))
                {
                    if (GUILayout.Button("Lưu khoá vào rclone", GUILayout.Height(26))) SaveKeys(settings);
                }

                using (new EditorGUI.DisabledScope(!RcloneRemotes.IsConfigured(settings.RcloneRemote)))
                {
                    if (GUILayout.Button("Test kết nối bucket", GUILayout.Height(26))) TestConnection(settings);
                }
            }
        }

        private void DrawInstall()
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

                if (GUILayout.Button("Kiểm tra lại", GUILayout.Height(26))) Refresh();
            }
        }

        private void SaveKeys(LevelCdnSettings settings)
        {
            if (!ConfirmSave()) return;

            string secret = secretKey.Trim();
            string remote = settings.RcloneRemote;
            string args = $"config create {remote} s3 access_key_id={accessKey.Trim()} secret_access_key={secret} " +
                          $"no_check_bucket=true {BuildProviderArgs(settings)}";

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
                Refresh();
                EditorUtility.DisplayDialog(Title, $"Đã lưu remote '{remote}' vào rclone.conf.\nBấm 'Test kết nối bucket' để kiểm tra.", "OK");
            }
            else
            {
                EditorUtility.DisplayDialog(Title, $"Lưu thất bại:\n{output.Replace(secret, "***")}", "OK");
            }
        }

        private static void TestConnection(LevelCdnSettings settings)
        {
            bool ok = RcloneRunner.Run($"lsjson {RcloneStorage.BucketPath(settings)} --max-depth 1", out string output);
            EditorUtility.DisplayDialog("Test kết nối",
                ok
                    ? $"Kết nối bucket {settings.BucketName} OK!"
                    : $"Kết nối thất bại:\n{output}\n\nKiểm tra lại Access Key / Secret / Account ID (hoặc endpoint) và token có scope đúng bucket không.",
                "OK");
        }
    }

    public sealed class CloudflareR2StorageGui : RcloneStorageGui
    {
        private string accountId = "";

        public override string StorageId => LevelCdnSettings.StorageR2;

        protected override void DrawExtraKeyFields(LevelCdnSettings settings)
        {
            EditorGUILayout.LabelField($"Lấy 3 giá trị từ Cloudflare: R2 > Manage R2 API Tokens (token Object Read & Write của bucket {settings.BucketName}).", EditorStyles.wordWrappedMiniLabel);
            accountId = EditorGUILayout.TextField("Account ID", accountId);
        }

        protected override bool AreExtraKeysFilled(LevelCdnSettings settings) => !string.IsNullOrWhiteSpace(accountId);

        protected override bool ConfirmSave()
        {
            int length = accountId.Trim().Length;
            return length == 32 || EditorUtility.DisplayDialog("Khoá truy cập kho",
                $"Account ID thường là chuỗi hex 32 ký tự, bạn nhập {length} ký tự.\nVẫn lưu?", "Lưu", "Huỷ");
        }

        protected override string BuildProviderArgs(LevelCdnSettings settings) =>
            $"provider=Cloudflare endpoint=https://{accountId.Trim()}.r2.cloudflarestorage.com";
    }

    public sealed class S3StorageGui : RcloneStorageGui
    {
        public override string StorageId => LevelCdnSettings.StorageS3;

        public override void DrawConfig(SerializedObject settings)
        {
            base.DrawConfig(settings);
            EditorGUILayout.PropertyField(settings.FindProperty(nameof(LevelCdnSettings.s3Endpoint)), new GUIContent("S3 endpoint"));
            EditorGUILayout.PropertyField(settings.FindProperty(nameof(LevelCdnSettings.s3Region)), new GUIContent("S3 region"));
        }

        protected override void DrawExtraKeyFields(LevelCdnSettings settings)
        {
            EditorGUILayout.LabelField($"Access key của kho S3 tại {settings.s3Endpoint}, có quyền đọc ghi bucket {settings.BucketName}.", EditorStyles.wordWrappedMiniLabel);
            if (!AreExtraKeysFilled(settings))
            {
                EditorGUILayout.HelpBox("Nhập 'S3 endpoint' ở phần Cấu hình kết nối trước.", MessageType.Warning);
            }
        }

        protected override bool AreExtraKeysFilled(LevelCdnSettings settings) => !string.IsNullOrWhiteSpace(settings.s3Endpoint);

        protected override string BuildProviderArgs(LevelCdnSettings settings)
        {
            string region = (settings.s3Region ?? "").Trim();
            return $"provider=Other endpoint={settings.s3Endpoint.Trim()}" + (region.Length > 0 ? $" region={region}" : "");
        }
    }
}
