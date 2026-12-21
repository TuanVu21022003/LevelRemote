using System.Collections.Generic;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Tham số rclone cho từng bước upload. Hàm thuần, tách ra để test.</summary>
    public static class RcloneUploadSteps
    {
        private const string LogArgs = "--stats-one-line --stats 10s -v";

        /// <summary>
        /// Ba bước upload, theo đúng thứ tự phải chạy:
        /// 1. Bundle, cache 1 năm immutable (tên có hash nên không bao giờ bị ghi đè).
        /// 2. catalog_*.bin với no-cache.
        /// 3. catalog_*.hash với max-age=300.
        /// Client chỉ tải .bin khi thấy .hash đổi. Nếu .bin cũng được cache ở edge thì có khoảng thời gian client thấy .hash mới
        /// nhưng nhận .bin CŨ, rồi lưu catalog cũ dưới hash mới và bỏ qua cả lần phát hành đó. Vì vậy .bin không cache ở edge,
        /// và .hash lên sau cùng, khi mọi thứ nó trỏ tới đã sẵn sàng.
        /// </summary>
        public static List<string> Build(string serverDataDir, string remoteDest, LevelUploadScope scope)
        {
            string copy = $"copy \"{serverDataDir}\" \"{remoteDest}\"";
            return new List<string>
            {
                $"{copy} {BundleFilterArgs(scope)} --header-upload \"Cache-Control: public, max-age=31536000, immutable\" {LogArgs}",
                $"{copy} --include \"catalog_*.bin\" --header-upload \"Cache-Control: no-cache\" {LogArgs}",
                $"{copy} --include \"catalog_*.hash\" --header-upload \"Cache-Control: public, max-age=300\" {LogArgs}",
            };
        }

        /// <summary>Filter rclone cho bước 1 (bundle). rclone xét filter theo thứ tự, filter cuối loại mọi thứ còn lại.</summary>
        public static string BundleFilterArgs(LevelUploadScope scope)
        {
            switch (scope)
            {
                case LevelUploadScope.TestOnly:
                    return "--filter \"+ *lvl_test*.bundle\" --filter \"- *\"";
                case LevelUploadScope.OriginOnly:
                    return "--filter \"- *lvl_test*\" --filter \"+ *.bundle\" --filter \"- *\"";
                default:
                    return "--filter \"+ *.bundle\" --filter \"- *\"";
            }
        }
    }
}
