using System;
using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Form của CCD, dùng cho cả hai phía: upload và tải về trỏ vào cùng một bucket.</summary>
    public sealed class CcdStorageGui : ILevelStorageGui, ILevelDownloadSourceGui
    {
        private const string Title = "Khoá truy cập kho";

        private string keyId = "";
        private string secretKey = "";

        public string StorageId => CcdStorage.StorageId;

        public string SourceId => CcdDownloadSource.SourceId;

        void ILevelStorageGui.DrawConfig(SerializedObject settings)
        {
            // Nơi tải về cũng là CCD thì các ô đã vẽ ở phần trên, không vẽ hai lần cùng một giá trị.
            if (((LevelCdnSettings)settings.targetObject).DownloadSourceId == SourceId)
            {
                EditorGUILayout.LabelField("Dùng chung project, environment, bucket và badge với phần tải về ở trên.", EditorStyles.miniLabel);
                return;
            }

            DrawFields(settings);
        }

        void ILevelDownloadSourceGui.DrawConfig(SerializedObject settings) => DrawFields(settings);

        private static void DrawFields(SerializedObject settings)
        {
            SerializedProperty ccd = settings.FindProperty(nameof(LevelCdnSettings.ccd));
            SerializedProperty projectId = ccd.FindPropertyRelative(nameof(CcdSettings.projectId));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(projectId, new GUIContent("Project ID"));
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(CloudProjectSettings.projectId)))
                {
                    if (GUILayout.Button(new GUIContent("Lấy từ project", "Project ID mà Unity project này đã liên kết (Project Settings > Services)."), GUILayout.Width(100)))
                    {
                        projectId.stringValue = CloudProjectSettings.projectId;
                    }
                }
            }

            EditorGUILayout.PropertyField(ccd.FindPropertyRelative(nameof(CcdSettings.environmentName)), new GUIContent("Environment"));
            SerializedProperty bucketId = ccd.FindPropertyRelative(nameof(CcdSettings.bucketId));
            EditorGUILayout.PropertyField(bucketId, new GUIContent("Bucket ID"));
            EditorGUILayout.PropertyField(ccd.FindPropertyRelative(nameof(CcdSettings.badge)), new GUIContent("Badge"));

            WarnIfNotGuid(projectId.stringValue, "Project ID");
            WarnIfNotGuid(bucketId.stringValue, "Bucket ID");
        }

        private static void WarnIfNotGuid(string value, string label)
        {
            if (string.IsNullOrWhiteSpace(value) || Guid.TryParse(value.Trim(), out _)) return;
            EditorGUILayout.HelpBox($"{label} phải là GUID (copy từ Unity Dashboard), không phải tên.", MessageType.Error);
        }

        public void Refresh() => MachineCcdCredentialStore.Default.Refresh();

        public void DrawMachineSetup(LevelCdnSettings settings)
        {
            if (!settings.Ccd.IsConfigured)
            {
                EditorGUILayout.HelpBox("Nhập 'Project ID', 'Environment' và 'Bucket ID' ở phần Cấu hình kết nối trước.", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField(
                "Lấy từ Unity Dashboard: Administration > Service accounts. Tạo key, rồi gán role organization 'Cloud Content Delivery API Public Editor' và role project 'Unity Environments Viewer'.",
                EditorStyles.wordWrappedMiniLabel);
            keyId = EditorGUILayout.TextField("Key ID", keyId);
            secretKey = EditorGUILayout.PasswordField("Secret key", secretKey);
            EditorGUILayout.LabelField($"Khoá chỉ được ghi vào {MachineCcdCredentialStore.Default.FilePath} trên máy này, không lưu vào project hay git.",
                EditorStyles.wordWrappedMiniLabel);

            CcdStorage storage = new CcdStorage();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!new CcdCredentials(keyId, secretKey).IsValid))
                {
                    if (GUILayout.Button("Lưu khoá", GUILayout.Height(26))) SaveKeys(settings);
                }

                using (new EditorGUI.DisabledScope(!storage.CheckMachine(settings, out _)))
                {
                    if (GUILayout.Button("Test kết nối bucket", GUILayout.Height(26))) TestConnection(storage, settings);
                }
            }
        }

        private void SaveKeys(LevelCdnSettings settings)
        {
            string message;
            try
            {
                MachineCcdCredentialStore.Default.Save(settings.Ccd.ProjectId, new CcdCredentials(keyId, secretKey));
                message = "Đã lưu khoá trên máy này.\nBấm 'Test kết nối bucket' để kiểm tra.";
            }
            catch (Exception e)
            {
                message = $"Lưu thất bại:\n{e.Message}";
            }
            finally
            {
                // Lưu được hay không cũng xoá khoá khỏi form: muốn thử lại thì nhập lại.
                keyId = "";
                secretKey = "";
            }

            EditorUtility.DisplayDialog(Title, message, "OK");
        }

        private static void TestConnection(CcdStorage storage, LevelCdnSettings settings)
        {
            string message = !storage.TryGetBucket(settings, out CcdBucket bucket, out string error)
                ? $"Kết nối thất bại:\n{error}"
                : bucket.@private
                    ? $"Khoá đúng, nhưng bucket '{bucket.name}' đang để PRIVATE: game không có token nên sẽ không tải được. CCD không cho đổi sau khi tạo: tạo bucket mới, không tick Enable Bucket Privacy."
                    : $"Kết nối bucket '{bucket.name}' OK!";
            EditorUtility.DisplayDialog("Test kết nối", message, "OK");
        }
    }
}
