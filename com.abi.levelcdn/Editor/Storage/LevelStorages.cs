using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>
    /// Mọi kho và form đang có trong project, tự tìm qua TypeCache: thêm một class là xong, không có danh sách nào phải sửa.
    /// </summary>
    public static class LevelStorages
    {
        private static List<ILevelStorage> storages;
        private static List<ILevelStorageGui> storageGuis;
        private static List<ILevelDownloadSourceGui> sourceGuis;

        /// <summary>Sắp theo tên hiển thị.</summary>
        public static IReadOnlyList<ILevelStorage> All =>
            storages ?? (storages = CreateAll<ILevelStorage>().OrderBy(s => s.DisplayName, StringComparer.Ordinal).ToList());

        /// <summary>null khi không có kho nào mang id này.</summary>
        public static ILevelStorage Find(string id) => All.FirstOrDefault(s => s.Id == id);

        public static ILevelStorageGui FindGui(string storageId) =>
            (storageGuis ?? (storageGuis = CreateAll<ILevelStorageGui>())).FirstOrDefault(g => g.StorageId == storageId);

        public static ILevelDownloadSourceGui FindSourceGui(string sourceId) =>
            (sourceGuis ?? (sourceGuis = CreateAll<ILevelDownloadSourceGui>())).FirstOrDefault(g => g.SourceId == sourceId);

        private static List<T> CreateAll<T>() where T : class
        {
            List<T> result = new List<T>();
            foreach (Type type in TypeCache.GetTypesDerivedFrom<T>())
            {
                if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null) continue;
                try
                {
                    result.Add((T)Activator.CreateInstance(type));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[LevelCdn] Không tạo được {type.FullName}: {(e.InnerException ?? e).Message}");
                }
            }

            return result;
        }
    }
}
