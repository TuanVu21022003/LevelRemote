using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Lỗi HTTP mà một kho trả về, kèm thông điệp đọc được.</summary>
    public sealed class StorageHttpException : Exception
    {
        public readonly HttpStatusCode Status;

        public StorageHttpException(HttpStatusCode status, string message) : base(message) => Status = status;
    }

    /// <summary>Gửi HTTP cho các kho dùng web API, tự thử lại khi bị giới hạn tốc độ hoặc server lỗi tạm.</summary>
    public sealed class StorageHttp : IDisposable
    {
        private const int MaxAttempts = 4;

        // Kho bảo đợi lâu hơn mức này thì báo lỗi ngay, không treo tool.
        private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(2);

        private readonly string name;
        private readonly Func<HttpStatusCode, string> explain;
        private readonly HttpClient http;
        private readonly Func<TimeSpan, Task> delay;

        /// <param name="name">Tên kho, đứng đầu thông điệp lỗi.</param>
        /// <param name="explain">Gợi ý cách sửa theo mã lỗi; "" khi không có gì để nói.</param>
        public StorageHttp(string name, Func<HttpStatusCode, string> explain, HttpMessageHandler handler = null, Func<TimeSpan, Task> delay = null)
        {
            this.name = name;
            this.explain = explain;
            this.delay = delay ?? Task.Delay;
            http = handler != null ? new HttpClient(handler) : new HttpClient();
            http.Timeout = TimeSpan.FromMinutes(5);
        }

        public void Dispose() => http.Dispose();

        /// <summary>
        /// Trả nội dung phản hồi; lỗi thì ném <see cref="StorageHttpException"/>. retryServerErrors = false cho lệnh không được
        /// lặp mù khi 5xx, vì server có thể đã làm xong một phần.
        /// </summary>
        public async Task<string> SendAsync(Func<HttpRequestMessage> createRequest, string action, bool retryServerErrors = true)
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
                    TimeSpan? asked = response.Headers.RetryAfter?.Delta;
                    wait = asked ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
                    // 403 kèm Retry-After là giới hạn tốc độ phụ của GitHub, không phải thiếu quyền.
                    bool canRetry = status == 429 || (status == 403 && asked != null) || (status >= 500 && retryServerErrors);
                    if (attempt >= MaxAttempts || !canRetry || wait > MaxWait)
                    {
                        string body = text.Length > 500 ? text.Substring(0, 500) : text;
                        throw new StorageHttpException(response.StatusCode, $"{name} lỗi {status} khi {action}. {explain(response.StatusCode)}{body}");
                    }
                }

                await delay(wait).ConfigureAwait(false);
            }
        }
    }
}
