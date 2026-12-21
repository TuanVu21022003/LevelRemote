using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Token GitHub. Bí mật: không log, không ghi vào project.</summary>
    public interface IGitHubTokenStore
    {
        bool TryLoad(string repository, out string token);

        void Save(string repository, string token);
    }

    /// <summary>
    /// Token nằm trên máy, ngoài project: biến môi trường nếu có (cho máy build CI), không thì một file trong thư mục người
    /// dùng, mỗi repo một token. File là văn bản thường, cùng mức bảo vệ với rclone.conf.
    /// </summary>
    public sealed class MachineGitHubTokenStore : IGitHubTokenStore
    {
        /// <summary>Tên riêng, không dùng GITHUB_TOKEN: biến đó thường là token của việc khác, không có quyền ghi repo level.</summary>
        public const string TokenVariable = "LEVELCDN_GITHUB_TOKEN";

        public static readonly MachineGitHubTokenStore Default = new MachineGitHubTokenStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LevelCdn", "github_tokens.json"),
            Environment.GetEnvironmentVariable);

        [Serializable]
        private class Item
        {
            public string repository;
            public string token;
        }

        [Serializable]
        private class Content
        {
            public List<Item> items = new List<Item>();
        }

        private readonly Func<string, string> readVariable;

        // Cửa sổ hỏi mỗi lần vẽ nên không đọc lại file từ đĩa mỗi lần.
        private Content cached;

        public MachineGitHubTokenStore(string filePath, Func<string, string> readVariable)
        {
            FilePath = filePath;
            this.readVariable = readVariable;
        }

        public string FilePath { get; }

        public void Refresh() => cached = null;

        public bool TryLoad(string repository, out string token)
        {
            token = (readVariable(TokenVariable) ?? "").Trim();
            if (token.Length > 0) return true;
            token = Read().items.Find(i => IsSame(i, repository))?.token ?? "";
            return token.Length > 0;
        }

        public void Save(string repository, string token)
        {
            Refresh();
            Content content = Read();
            content.items.RemoveAll(i => IsSame(i, repository));
            content.items.Add(new Item { repository = repository, token = token.Trim() });
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonUtility.ToJson(content, true));
        }

        // GitHub không phân biệt hoa thường trong tên repo.
        private static bool IsSame(Item item, string repository) => string.Equals(item.repository, repository, StringComparison.OrdinalIgnoreCase);

        private Content Read()
        {
            if (cached != null) return cached;
            try
            {
                cached = File.Exists(FilePath) ? JsonUtility.FromJson<Content>(File.ReadAllText(FilePath)) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] Không đọc được file token GitHub: {e.Message}");
            }

            return cached ?? (cached = new Content());
        }
    }
}
