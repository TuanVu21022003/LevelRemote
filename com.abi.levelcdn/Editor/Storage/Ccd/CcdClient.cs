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
    // Tên field của các class dưới đây phải khớp JSON của CCD Management API để JsonUtility đọc được.

    [Serializable]
    public class CcdEntry
    {
        public string entryid;
        public string path;
        public string content_hash;
        public long content_size;
        public string content_type;
        public string last_modified;
        public bool complete;
        public string signed_url;
    }

    [Serializable]
    public class CcdRelease
    {
        public string releaseid;
        public long releasenum;
    }

    [Serializable]
    public class CcdBucket
    {
        public string id;
        public string name;
        public bool @private;
    }

    /// <summary>Lỗi CCD trả về, kèm thông điệp đọc được.</summary>
    public sealed class CcdException : Exception
    {
        public readonly HttpStatusCode Status;

        public CcdException(HttpStatusCode status, string message) : base(message) => Status = status;
    }

    /// <summary>Các lệnh CCD mà kho cần, trong phạm vi một bucket.</summary>
    public interface ICcdClient
    {
        Task<CcdBucket> GetBucketAsync();

        Task<List<CcdEntry>> ListEntriesAsync();

        /// <summary>Tạo entry (hoặc phiên bản mới của entry đã có) rồi đẩy nội dung file lên.</summary>
        Task UploadEntryAsync(string path, string filePath, string md5);

        Task DeleteEntryAsync(string entryId);

        /// <summary>Chụp toàn bộ entry hiện có của bucket thành một release.</summary>
        Task<CcdRelease> CreateReleaseAsync(string notes);

        Task AssignBadgeAsync(string badge, string releaseId);
    }

    /// <summary>
    /// CCD Management API qua HTTP, xác thực bằng service account. Không cần cài thêm package hay UGS CLI.
    /// https://docs.unity.com/en-us/oas-content-delivery-management/latest
    /// </summary>
    public sealed class CcdClient : ICcdClient, IDisposable
    {
        private const string BaseUrl = "https://services.api.unity.com/ccd/management/v1";
        private const string ContentType = "application/octet-stream";
        private const int PageSize = 100;
        private const int MaxAttempts = 4;

        private readonly CcdSettings settings;
        private readonly AuthenticationHeaderValue authorization;
        private readonly HttpClient http;
        private readonly Func<TimeSpan, Task> delay;
        private string bucketUrl;

        public CcdClient(CcdSettings settings, CcdCredentials credentials, HttpMessageHandler handler = null, Func<TimeSpan, Task> delay = null)
        {
            this.settings = settings;
            this.delay = delay ?? Task.Delay;
            authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credentials.KeyId}:{credentials.SecretKey}")));
            http = handler != null ? new HttpClient(handler) : new HttpClient();
            http.Timeout = TimeSpan.FromMinutes(5);
        }

        public void Dispose() => http.Dispose();

        public async Task<CcdBucket> GetBucketAsync()
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            return JsonUtility.FromJson<CcdBucket>(await SendAsync(HttpMethod.Get, url).ConfigureAwait(false));
        }

        [Serializable]
        private class EntryPage
        {
            public CcdEntry[] items;
        }

        public async Task<List<CcdEntry>> ListEntriesAsync()
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            List<CcdEntry> result = new List<CcdEntry>();
            string last = "";
            while (true)
            {
                string after = last.Length > 0 ? $"&starting_after={last}" : "";
                string json = await SendAsync(HttpMethod.Get, $"{url}/entries?per_page={PageSize}{after}").ConfigureAwait(false);
                CcdEntry[] page = JsonUtility.FromJson<EntryPage>("{\"items\":" + json + "}").items;
                if (page == null || page.Length == 0) return result;
                result.AddRange(page);
                string next = page[page.Length - 1].entryid;
                if (next == last) return result;
                last = next;
            }
        }

        [Serializable]
        private class EntryBody
        {
            public string content_hash;
            public long content_size;
            public string content_type;
            public bool signed_url;
        }

        public async Task UploadEntryAsync(string path, string filePath, string md5)
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            byte[] bytes = File.ReadAllBytes(filePath);
            string body = JsonUtility.ToJson(new EntryBody
            {
                content_hash = md5,
                content_size = bytes.LongLength,
                content_type = ContentType,
                signed_url = true,
            });

            string json = await SendAsync(HttpMethod.Post,
                $"{url}/entry_by_path?path={Uri.EscapeDataString(path)}&updateIfExists=true", body).ConfigureAwait(false);
            CcdEntry entry = JsonUtility.FromJson<CcdEntry>(json);
            if (string.IsNullOrEmpty(entry?.signed_url))
            {
                throw new CcdException(HttpStatusCode.OK, $"CCD không trả signed URL cho '{path}'.");
            }

            // Signed URL tự mang quyền ghi và trỏ sang kho file phía sau: KHÔNG gửi kèm khoá service account.
            string contentType = string.IsNullOrEmpty(entry.content_type) ? ContentType : entry.content_type;
            await SendWithRetryAsync(() =>
            {
                ByteArrayContent content = new ByteArrayContent(bytes);
                content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                return new HttpRequestMessage(HttpMethod.Put, entry.signed_url) { Content = content };
            }, $"đẩy nội dung '{path}'").ConfigureAwait(false);
        }

        public async Task DeleteEntryAsync(string entryId)
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            await SendAsync(HttpMethod.Delete, $"{url}/entries/{entryId}").ConfigureAwait(false);
        }

        [Serializable]
        private class ReleaseBody
        {
            public string notes;
        }

        public async Task<CcdRelease> CreateReleaseAsync(string notes)
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            string body = JsonUtility.ToJson(new ReleaseBody { notes = notes });
            return JsonUtility.FromJson<CcdRelease>(await SendAsync(HttpMethod.Post, $"{url}/releases", body).ConfigureAwait(false));
        }

        [Serializable]
        private class BadgeBody
        {
            public string name;
            public string releaseid;
        }

        public async Task AssignBadgeAsync(string badge, string releaseId)
        {
            string url = await GetBucketUrlAsync().ConfigureAwait(false);
            string body = JsonUtility.ToJson(new BadgeBody { name = badge, releaseid = releaseId });
            await SendAsync(HttpMethod.Put, $"{url}/badges", body).ConfigureAwait(false);
        }

        [Serializable]
        private class CcdEnvironment
        {
            public string id;
            public string name;
        }

        [Serializable]
        private class EnvironmentList
        {
            public CcdEnvironment[] items;
        }

        // Client API nhận TÊN environment, Management API nhận ID: tra một lần rồi giữ.
        private async Task<string> GetBucketUrlAsync()
        {
            if (bucketUrl != null) return bucketUrl;
            string projectUrl = $"{BaseUrl}/projects/{settings.ProjectId}";
            string json = await SendAsync(HttpMethod.Get, $"{projectUrl}/environments").ConfigureAwait(false);
            CcdEnvironment[] environments = JsonUtility.FromJson<EnvironmentList>("{\"items\":" + json + "}").items ?? new CcdEnvironment[0];
            CcdEnvironment match = Array.Find(environments, e => string.Equals(e.name, settings.EnvironmentName, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                string names = string.Join(", ", Array.ConvertAll(environments, e => e.name));
                throw new CcdException(HttpStatusCode.NotFound, $"Project không có environment '{settings.EnvironmentName}'. Đang có: {names}.");
            }

            return bucketUrl = $"{projectUrl}/environments/{match.id}/buckets/{settings.BucketId}";
        }

        private Task<string> SendAsync(HttpMethod method, string url, string jsonBody = null)
        {
            return SendWithRetryAsync(() =>
            {
                HttpRequestMessage request = new HttpRequestMessage(method, url);
                request.Headers.Authorization = authorization;
                if (jsonBody != null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                return request;
            }, $"{method} {new Uri(url).AbsolutePath}");
        }

        /// <summary>Thử lại khi bị giới hạn tốc độ (429) hoặc server lỗi tạm (5xx). Lỗi khác ném ngay.</summary>
        private async Task<string> SendWithRetryAsync(Func<HttpRequestMessage> createRequest, string action)
        {
            for (int attempt = 1;; attempt++)
            {
                TimeSpan wait;
                using (HttpRequestMessage request = createRequest())
                using (HttpResponseMessage response = await http.SendAsync(request).ConfigureAwait(false))
                {
                    string text = response.Content != null ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                    if (response.IsSuccessStatusCode) return text;

                    int status = (int)response.StatusCode;
                    if (attempt >= MaxAttempts || (status != 429 && status < 500))
                    {
                        throw new CcdException(response.StatusCode, $"CCD lỗi {status} khi {action}. {Explain(response.StatusCode, text)}");
                    }

                    wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
                }

                await delay(wait).ConfigureAwait(false);
            }
        }

        private static string Explain(HttpStatusCode status, string body)
        {
            string hint = "";
            if (status == HttpStatusCode.Unauthorized) hint = "Key ID hoặc Secret key sai. ";
            else if (status == HttpStatusCode.Forbidden) hint = "Service account thiếu quyền (cần role 'Cloud Content Delivery API Public Editor'), hoặc signed URL đã hết hạn. ";
            else if (status == HttpStatusCode.NotFound) hint = "Kiểm tra lại Project ID, environment và Bucket ID. ";
            return hint + (body.Length > 500 ? body.Substring(0, 500) : body);
        }
    }
}
