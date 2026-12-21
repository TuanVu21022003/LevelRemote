using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Khoá của một Unity service account. Bí mật: không log, không ghi vào project.</summary>
    public readonly struct CcdCredentials
    {
        public readonly string KeyId;
        public readonly string SecretKey;

        public CcdCredentials(string keyId, string secretKey)
        {
            KeyId = (keyId ?? "").Trim();
            SecretKey = (secretKey ?? "").Trim();
        }

        public bool IsValid => !string.IsNullOrEmpty(KeyId) && !string.IsNullOrEmpty(SecretKey);
    }

    public interface ICcdCredentialStore
    {
        bool TryLoad(string projectId, out CcdCredentials credentials);

        void Save(string projectId, CcdCredentials credentials);
    }

    /// <summary>
    /// Khoá nằm trên máy, ngoài project: biến môi trường của UGS CLI nếu có (tiện cho máy build CI), không thì một file trong
    /// thư mục người dùng, mỗi Project ID một khoá. File là văn bản thường, cùng mức bảo vệ với rclone.conf.
    /// </summary>
    public sealed class MachineCcdCredentialStore : ICcdCredentialStore
    {
        public const string KeyIdVariable = "UGS_CLI_SERVICE_KEY_ID";
        public const string SecretKeyVariable = "UGS_CLI_SERVICE_SECRET_KEY";

        public static readonly MachineCcdCredentialStore Default = new MachineCcdCredentialStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LevelCdn", "ccd_credentials.json"),
            Environment.GetEnvironmentVariable);

        [Serializable]
        private class Item
        {
            public string projectId;
            public string keyId;
            public string secretKey;
        }

        [Serializable]
        private class Content
        {
            public List<Item> items = new List<Item>();
        }

        private readonly Func<string, string> readVariable;

        // Cửa sổ hỏi mỗi lần vẽ nên không đọc lại file từ đĩa mỗi lần.
        private Content cached;

        public MachineCcdCredentialStore(string filePath, Func<string, string> readVariable)
        {
            FilePath = filePath;
            this.readVariable = readVariable;
        }

        public string FilePath { get; }

        public void Refresh() => cached = null;

        public bool TryLoad(string projectId, out CcdCredentials credentials)
        {
            credentials = new CcdCredentials(readVariable(KeyIdVariable), readVariable(SecretKeyVariable));
            if (credentials.IsValid) return true;

            Item item = Read().items.Find(i => i.projectId == projectId);
            credentials = item != null ? new CcdCredentials(item.keyId, item.secretKey) : default;
            return credentials.IsValid;
        }

        public void Save(string projectId, CcdCredentials credentials)
        {
            Refresh();
            Content content = Read();
            content.items.RemoveAll(i => i.projectId == projectId);
            content.items.Add(new Item { projectId = projectId, keyId = credentials.KeyId, secretKey = credentials.SecretKey });
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonUtility.ToJson(content, true));
        }

        private Content Read()
        {
            if (cached != null) return cached;
            try
            {
                cached = File.Exists(FilePath) ? JsonUtility.FromJson<Content>(File.ReadAllText(FilePath)) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LevelCdn] Không đọc được file khoá CCD: {e.Message}");
            }

            return cached ?? (cached = new Content());
        }
    }
}
