using System;
using UnityEngine;

namespace Abi.LevelCdn
{
    /// <summary>
    /// Địa chỉ một bucket Unity Cloud Content Delivery. Mọi giá trị ở đây đều công khai (chúng nằm trong URL tải về).
    /// Khoá service account để upload KHÔNG nằm ở đây: tool lưu riêng trên máy build.
    /// </summary>
    [Serializable]
    public class CcdSettings
    {
        public const string LatestBadge = "latest";

        [Tooltip("Project ID trên Unity Dashboard (dạng GUID).")]
        public string projectId = "";

        [Tooltip("Tên environment, ví dụ production.")]
        public string environmentName = "production";

        [Tooltip("Bucket ID (dạng GUID). Bucket phải công khai (không private) để game tải được mà không cần token.")]
        public string bucketId = "";

        [Tooltip("Badge mà game đọc. CCD tự gắn 'latest' cho release mới nhất; badge khác thì tool gắn sau mỗi lần upload.")]
        public string badge = LatestBadge;

        public string ProjectId => (projectId ?? "").Trim();

        public string EnvironmentName => (environmentName ?? "").Trim();

        public string BucketId => (bucketId ?? "").Trim();

        public string Badge
        {
            get
            {
                string trimmed = (badge ?? "").Trim();
                return trimmed.Length > 0 ? trimmed : LatestBadge;
            }
        }

        public bool IsConfigured => ProjectId.Length > 0 && EnvironmentName.Length > 0 && BucketId.Length > 0;
    }
}
