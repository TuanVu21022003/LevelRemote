using UnityEditor;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Form của một kho trong cửa sổ Level CDN. Tách khỏi ILevelStorage để kho dùng được từ script không cần cửa sổ.</summary>
    public interface ILevelStorageGui
    {
        /// <summary>Id của ILevelStorage mà form này phục vụ.</summary>
        string StorageId { get; }

        /// <summary>Các ô cấu hình công khai (lưu vào LevelCdnSettings).</summary>
        void DrawConfig(SerializedObject settings);

        /// <summary>Công cụ và khoá bí mật của máy này. Khoá KHÔNG được ghi vào project, EditorPrefs hay log.</summary>
        void DrawMachineSetup(LevelCdnSettings settings);

        /// <summary>Bỏ mọi trạng thái đã cache (vừa cài công cụ, vừa đổi cấu hình).</summary>
        void Refresh();
    }

    /// <summary>Các ô cấu hình của một nơi tải về trong cửa sổ Level CDN.</summary>
    public interface ILevelDownloadSourceGui
    {
        /// <summary>Id của ILevelDownloadSource mà form này phục vụ.</summary>
        string SourceId { get; }

        void DrawConfig(SerializedObject settings);
    }
}
