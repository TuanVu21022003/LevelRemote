using System.Linq;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Trạng thái rclone trên máy, có cache vì cửa sổ hỏi mỗi lần vẽ.</summary>
    public static class RcloneRemotes
    {
        private static bool? installed;
        private static string checkedRemote;
        private static bool checkedResult;

        // Nhớ cả kết quả "chưa cài": RcloneRunner dò lại từ đầu mỗi lần hỏi khi chưa tìm thấy.
        public static bool IsInstalled => installed ?? (installed = RcloneRunner.RclonePath != null).Value;

        /// <summary>rclone.conf của máy có remote tên này chưa.</summary>
        public static bool IsConfigured(string remote)
        {
            if (string.IsNullOrEmpty(remote)) return false;
            if (checkedRemote == remote) return checkedResult;
            checkedResult = IsInstalled && RcloneRunner.Run("listremotes", out string remotes) &&
                            remotes.Split('\n').Any(line => line.Trim() == remote + ":");
            checkedRemote = remote;
            return checkedResult;
        }

        public static void Refresh()
        {
            RcloneRunner.InvalidateCache();
            installed = null;
            checkedRemote = null;
        }
    }
}
