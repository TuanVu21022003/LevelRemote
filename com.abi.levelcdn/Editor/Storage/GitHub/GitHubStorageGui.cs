using System;
using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Form của GitHub Releases, dùng cho cả hai phía: upload và tải về trỏ vào cùng một repo.</summary>
    public sealed class GitHubStorageGui : ILevelStorageGui, ILevelDownloadSourceGui
    {
        private const string Title = "Khoá truy cập kho";
        private const string NewTokenUrl = "https://github.com/settings/personal-access-tokens/new";

        private string token = "";

        public string StorageId => GitHubStorage.StorageId;

        public string SourceId => GitHubDownloadSource.SourceId;

        void ILevelStorageGui.DrawConfig(SerializedObject settings)
        {
            // Nơi tải về cũng là GitHub thì ô này đã vẽ ở phần trên, không vẽ hai lần cùng một giá trị.
            if (((LevelCdnSettings)settings.targetObject).DownloadSourceId == SourceId)
            {
                EditorGUILayout.LabelField("Dùng chung repository với phần tải về ở trên.", EditorStyles.miniLabel);
                return;
            }

            DrawFields(settings);
        }

        void ILevelDownloadSourceGui.DrawConfig(SerializedObject settings) => DrawFields(settings);

        private static void DrawFields(SerializedObject settings)
        {
            SerializedProperty repository = settings.FindProperty(nameof(LevelCdnSettings.gitHub)).FindPropertyRelative(nameof(GitHubSettings.repository));
            EditorGUILayout.PropertyField(repository, new GUIContent("Repository"));
            if (!string.IsNullOrWhiteSpace(repository.stringValue) && !new GitHubSettings { repository = repository.stringValue }.IsConfigured)
            {
                EditorGUILayout.HelpBox("Nhập dạng chủ/tên-repo, hoặc dán link của repo.", MessageType.Error);
            }

            EditorGUILayout.LabelField("Repo phải PUBLIC: ai cũng tải được file level. Dùng repo riêng, đừng dùng repo code game.", EditorStyles.wordWrappedMiniLabel);
        }

        public void Refresh() => MachineGitHubTokenStore.Default.Refresh();

        public void DrawMachineSetup(LevelCdnSettings settings)
        {
            if (!settings.GitHub.IsConfigured)
            {
                EditorGUILayout.HelpBox("Nhập 'Repository' ở phần Cấu hình kết nối trước.", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField(
                "Tạo fine-grained token: Repository access > Only select repositories > chọn repo này; Repository permissions > Contents > Read and write.",
                EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Mở trang tạo token")) Application.OpenURL(NewTokenUrl);

            token = EditorGUILayout.PasswordField("Token", token);
            EditorGUILayout.LabelField($"Token chỉ được ghi vào {MachineGitHubTokenStore.Default.FilePath} trên máy này, không lưu vào project hay git.",
                EditorStyles.wordWrappedMiniLabel);

            GitHubStorage storage = new GitHubStorage();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(token)))
                {
                    if (GUILayout.Button("Lưu token", GUILayout.Height(26))) SaveToken(settings);
                }

                using (new EditorGUI.DisabledScope(!storage.CheckMachine(settings, out _)))
                {
                    if (GUILayout.Button("Test kết nối repo", GUILayout.Height(26)))
                    {
                        bool ok = storage.TestConnection(settings, out string message);
                        EditorUtility.DisplayDialog("Test kết nối", (ok ? "" : "KHÔNG ĐẠT:\n") + message, "OK");
                    }
                }
            }
        }

        private void SaveToken(LevelCdnSettings settings)
        {
            string message;
            try
            {
                MachineGitHubTokenStore.Default.Save(settings.GitHub.Repository, token);
                message = "Đã lưu token trên máy này.\nBấm 'Test kết nối repo' để kiểm tra.";
            }
            catch (Exception e)
            {
                message = $"Lưu thất bại:\n{e.Message}";
            }
            finally
            {
                // Lưu được hay không cũng xoá token khỏi form: muốn thử lại thì nhập lại.
                token = "";
            }

            EditorUtility.DisplayDialog(Title, message, "OK");
        }
    }
}
