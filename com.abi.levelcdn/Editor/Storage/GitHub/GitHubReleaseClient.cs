using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Abi.LevelCdn.Editor
{
    // Tên field của các class dưới đây phải khớp JSON của GitHub REST API để JsonUtility đọc được.

    [Serializable]
    public class GitHubRepo
    {
        public string full_name;
        public bool @private;
    }

    [Serializable]
    public class GitHubRelease
    {
        public long id;
        public string tag_name;
        public bool immutable;
    }

    [Serializable]
    public class GitHubAsset
    {
        private const string Sha256Prefix = "sha256:";

        public long id;
        public string name;
        public string state;
        public long size;
        public string digest;
        public string updated_at;

        /// <summary>false với asset rỗng còn sót lại khi GitHub lỗi giữa chừng lúc upload.</summary>
        public bool IsComplete => state == "uploaded";

        public string Sha256 => digest != null && digest.StartsWith(Sha256Prefix, StringComparison.Ordinal) ? digest.Substring(Sha256Prefix.Length) : "";
    }

    /// <summary>Các lệnh GitHub mà kho cần, trong phạm vi một repo.</summary>
    public interface IGitHubReleaseClient
    {
        Task<GitHubRepo> GetRepoAsync();

        /// <summary>Repo chưa có commit nào thì không tạo được release.</summary>
        Task<bool> HasCommitsAsync();

        /// <summary>null khi repo có thật nhưng chưa có release mang tag này.</summary>
        Task<GitHubRelease> FindReleaseAsync(string tag);

        Task<GitHubRelease> CreateReleaseAsync(string tag);

        Task<List<GitHubAsset>> ListAssetsAsync(long releaseId);

        Task<GitHubAsset> UploadAssetAsync(long releaseId, string name, string filePath);

        Task RenameAssetAsync(long assetId, string name);

        Task DeleteAssetAsync(long assetId);
    }

    /// <summary>GitHub REST API qua HTTP. Không cần cài git hay GitHub CLI. https://docs.github.com/en/rest/releases</summary>
    public sealed class GitHubReleaseClient : IGitHubReleaseClient, IDisposable
    {
        private const int PageSize = 100;

        private readonly string repoUrl;
        private readonly string uploadUrl;
        private readonly string token;
        private readonly StorageHttp http;

        public GitHubReleaseClient(string repository, string token, HttpMessageHandler handler = null, Func<TimeSpan, Task> delay = null)
        {
            repoUrl = $"https://api.github.com/repos/{repository}";
            uploadUrl = $"https://uploads.github.com/repos/{repository}";
            this.token = token;
            http = new StorageHttp("GitHub", Explain, handler, delay);
        }

        public void Dispose() => http.Dispose();

        public async Task<GitHubRepo> GetRepoAsync()
        {
            return JsonUtility.FromJson<GitHubRepo>(await SendAsync(HttpMethod.Get, repoUrl).ConfigureAwait(false));
        }

        public async Task<bool> HasCommitsAsync()
        {
            try
            {
                await SendAsync(HttpMethod.Get, $"{repoUrl}/commits?per_page=1").ConfigureAwait(false);
                return true;
            }
            catch (StorageHttpException e) when (e.Status == HttpStatusCode.Conflict)
            {
                return false;
            }
        }

        public async Task<GitHubRelease> FindReleaseAsync(string tag)
        {
            try
            {
                string json = await SendAsync(HttpMethod.Get, $"{repoUrl}/releases/tags/{Uri.EscapeDataString(tag)}").ConfigureAwait(false);
                return JsonUtility.FromJson<GitHubRelease>(json);
            }
            catch (StorageHttpException e) when (e.Status == HttpStatusCode.NotFound)
            {
            }

            // 404 cũng là câu trả lời khi gõ sai repo hoặc token không thấy repo: hỏi lại repo để không nhầm với "chưa có release".
            await GetRepoAsync().ConfigureAwait(false);
            return null;
        }

        [Serializable]
        private class ReleaseBody
        {
            public string tag_name;
            public string name;
            public string body;
            public string make_latest;
        }

        public async Task<GitHubRelease> CreateReleaseAsync(string tag)
        {
            string body = JsonUtility.ToJson(new ReleaseBody
            {
                tag_name = tag,
                name = tag,
                body = "Level do tool Level CDN quản lý. Đừng sửa tay.",
                make_latest = "false",
            });
            string json = await SendAsync(HttpMethod.Post, $"{repoUrl}/releases", body, false).ConfigureAwait(false);
            return JsonUtility.FromJson<GitHubRelease>(json);
        }

        [Serializable]
        private class AssetPage
        {
            public GitHubAsset[] items;
        }

        public async Task<List<GitHubAsset>> ListAssetsAsync(long releaseId)
        {
            List<GitHubAsset> result = new List<GitHubAsset>();
            for (int page = 1;; page++)
            {
                string json = await SendAsync(HttpMethod.Get, $"{repoUrl}/releases/{releaseId}/assets?per_page={PageSize}&page={page}").ConfigureAwait(false);
                GitHubAsset[] items = JsonUtility.FromJson<AssetPage>("{\"items\":" + json + "}").items ?? new GitHubAsset[0];
                result.AddRange(items);
                if (items.Length < PageSize) return result;
            }
        }

        public async Task<GitHubAsset> UploadAssetAsync(long releaseId, string name, string filePath)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            string json = await http.SendAsync(() =>
            {
                HttpRequestMessage request = CreateRequest(HttpMethod.Post, $"{uploadUrl}/releases/{releaseId}/assets?name={Uri.EscapeDataString(name)}");
                request.Content = new ByteArrayContent(bytes);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return request;
            }, $"upload '{name}'", false).ConfigureAwait(false);
            return JsonUtility.FromJson<GitHubAsset>(json);
        }

        [Serializable]
        private class RenameBody
        {
            public string name;
        }

        public Task RenameAssetAsync(long assetId, string name)
        {
            return SendAsync(new HttpMethod("PATCH"), $"{repoUrl}/releases/assets/{assetId}", JsonUtility.ToJson(new RenameBody { name = name }));
        }

        public async Task DeleteAssetAsync(long assetId)
        {
            try
            {
                await SendAsync(HttpMethod.Delete, $"{repoUrl}/releases/assets/{assetId}").ConfigureAwait(false);
            }
            catch (StorageHttpException e) when (e.Status == HttpStatusCode.NotFound)
            {
                // Đã xoá rồi (lần gọi trước xong nhưng phản hồi bị mất).
            }
        }

        private Task<string> SendAsync(HttpMethod method, string url, string jsonBody = null, bool retryServerErrors = true)
        {
            return http.SendAsync(() =>
            {
                HttpRequestMessage request = CreateRequest(method, url);
                if (jsonBody != null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                return request;
            }, $"{method} {new Uri(url).AbsolutePath}", retryServerErrors);
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string url)
        {
            HttpRequestMessage request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            // GitHub từ chối request không có User-Agent.
            request.Headers.TryAddWithoutValidation("User-Agent", "LevelCdn");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            return request;
        }

        private static string Explain(HttpStatusCode status)
        {
            switch (status)
            {
                case HttpStatusCode.Unauthorized: return "Token sai hoặc đã hết hạn. ";
                case HttpStatusCode.Forbidden: return "Token chưa được chọn repo này, thiếu quyền 'Contents: Read and write', hoặc hết lượt gọi API. ";
                case HttpStatusCode.NotFound: return "Kiểm tra lại tên repo, và token có được chọn repo này không. ";
                default: return "";
            }
        }
    }
}
