using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Repo GitHub chứa level trong các release. Giá trị ở đây công khai (nằm trong URL tải về).
    /// Token để upload KHÔNG nằm ở đây: tool lưu riêng trên máy build.
    /// </summary>
    [Serializable]
    public class GitHubSettings
    {
        private const string WebPrefix = "github.com/";

        [Tooltip("Repo PUBLIC chứa level, dạng chủ/tên-repo. Dán cả link GitHub cũng được.")]
        public string repository = "";

        /// <summary>Dạng "chủ/tên-repo", kể cả khi người dùng dán nguyên link.</summary>
        public string Repository
        {
            get
            {
                string value = (repository ?? "").Trim();
                int web = value.IndexOf(WebPrefix, StringComparison.OrdinalIgnoreCase);
                if (web >= 0) value = value.Substring(web + WebPrefix.Length);
                value = value.Trim('/');
                return value.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? value.Substring(0, value.Length - 4) : value;
            }
        }

        public bool IsConfigured => Regex.IsMatch(Repository, "^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$");

        /// <summary>
        /// Release không có thư mục con, nên mỗi thư mục trên kho là một release riêng: "MyGame/Release/Android" thành tag
        /// "MyGame-Release-Android".
        /// </summary>
        public static string BuildTag(string folder) => folder.Replace('/', '-');
    }
}
