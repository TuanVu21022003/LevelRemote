using System;
using System.Collections.Generic;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Danh sách nơi tải level. Các nơi có sẵn được liệt kê thẳng (không dò bằng reflection, để IL2CPP không strip mất).
    /// Nơi tự viết thì gọi <see cref="Register"/> trước BeforeSceneLoad: [RuntimeInitializeOnLoadMethod(SubsystemRegistration)]
    /// cho game, và [InitializeOnLoadMethod] cho tool trong Editor.
    /// </summary>
    public static class LevelDownloadSources
    {
        private static readonly List<ILevelDownloadSource> Sources = new List<ILevelDownloadSource>
        {
            new HostDownloadSource(),
            new CcdDownloadSource(),
            new GitHubDownloadSource(),
        };

        public static IReadOnlyList<ILevelDownloadSource> All => Sources;

        /// <summary>Đăng ký thêm một nơi tải; trùng Id thì thay bản cũ.</summary>
        public static void Register(ILevelDownloadSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int index = Sources.FindIndex(s => s.Id == source.Id);
            if (index >= 0) Sources[index] = source;
            else Sources.Add(source);
        }

        /// <summary>null khi không có nơi tải nào mang id này.</summary>
        public static ILevelDownloadSource Find(string id) => Sources.Find(s => s.Id == id);
    }
}
