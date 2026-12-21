using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    public sealed class HostDownloadSourceGui : ILevelDownloadSourceGui
    {
        public string SourceId => HostDownloadSource.SourceId;

        public void DrawConfig(SerializedObject settings)
        {
            SerializedProperty host = settings.FindProperty(nameof(LevelCdnSettings.host));
            EditorGUILayout.PropertyField(host, new GUIContent("Host CDN"));
            string value = host.stringValue.Trim();
            if (value.Length > 0 && !value.StartsWith("https://"))
            {
                EditorGUILayout.HelpBox("Host CDN nên bắt đầu bằng https:// (Android chặn http theo mặc định).", MessageType.Warning);
            }
        }
    }
}
