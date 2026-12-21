using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Đọc một URL công khai như máy người chơi: không khoá, đi theo redirect.</summary>
    public static class PublicUrlReader
    {
        /// <summary>maxBytes = 0 là đọc hết.</summary>
        public static bool TryRead(string url, int maxBytes, out string text, out string error)
        {
            try
            {
                text = Task.Run(() => ReadAsync(url, maxBytes)).GetAwaiter().GetResult();
                error = null;
                return true;
            }
            catch (Exception e)
            {
                text = "";
                error = e.GetBaseException().Message;
                return false;
            }
        }

        private static async Task<string> ReadAsync(string url, int maxBytes)
        {
            using (HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            using (HttpResponseMessage response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (MemoryStream buffer = new MemoryStream())
                {
                    byte[] chunk = new byte[8192];
                    while (maxBytes <= 0 || buffer.Length < maxBytes)
                    {
                        int want = maxBytes > 0 ? (int)Math.Min(chunk.Length, maxBytes - buffer.Length) : chunk.Length;
                        int read = await stream.ReadAsync(chunk, 0, want).ConfigureAwait(false);
                        if (read == 0) break;
                        buffer.Write(chunk, 0, read);
                    }

                    return Encoding.UTF8.GetString(buffer.ToArray());
                }
            }
        }
    }
}
