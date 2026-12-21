using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Abi.LevelCdn.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Abi.LevelCdn.Tests
{
    public class GitHubStorageTests
    {
        private const string Tag = "MyGame-Cheat-Android";
        private const string Bundle = "levels_main_assets_lvl_0_a.bundle";

        private string dir;
        private FakeGitHub server;
        private LevelCdnSettings settings;
        private GitHubStorage storage;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "levelcdn_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Write(Bundle, "bundle a");
            Write("catalog_levels.bin", "bin");
            Write("catalog_levels.hash", "hash");
            Write("variant.txt", "Cheat");

            server = new FakeGitHub();
            settings = ScriptableObject.CreateInstance<LevelCdnSettings>();
            settings.gamePrefix = "MyGame";
            settings.gitHub = new GitHubSettings { repository = "me/levels" };
            MachineGitHubTokenStore tokens = new MachineGitHubTokenStore(Path.Combine(dir, "keys", "t.json"), _ => null);
            tokens.Save("Me/Levels", " secret ");
            storage = new GitHubStorage(tokens, (repo, token) => new GitHubReleaseClient(repo, token, server, _ => Task.CompletedTask));
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(settings);
            Directory.Delete(dir, true);
        }

        private void Write(string name, string text) => File.WriteAllText(Path.Combine(dir, name), text);

        private LevelStorageTarget Target => new LevelStorageTarget(settings, "Cheat", "Android");

        private ILevelUploadJob Upload()
        {
            ILevelUploadJob job = storage.StartUpload(Target, dir, LevelUploadScope.All);
            Assert.IsTrue(SpinWait.SpinUntil(() => job.IsDone, 10000), "upload không kết thúc");
            return job;
        }

        private void UploadOk()
        {
            ILevelUploadJob job = Upload();
            Assert.IsTrue(job.Succeeded, job.Message);
        }

        [TestCase("me/levels", "me/levels", true)]
        [TestCase(" https://github.com/me/my.levels.git ", "me/my.levels", true)]
        [TestCase("https://github.com/me/levels/", "me/levels", true)]
        [TestCase("levels", "levels", false)]
        [TestCase("", "", false)]
        [TestCase("https://github.com/me/levels/releases", "me/levels/releases", false)]
        public void Repository_Accepts_Name_Or_Link(string input, string expected, bool valid)
        {
            GitHubSettings gitHub = new GitHubSettings { repository = input };
            Assert.AreEqual(expected, gitHub.Repository);
            Assert.AreEqual(valid, gitHub.IsConfigured);
        }

        [Test]
        public void Download_Url_Points_To_The_Release_Of_This_Folder()
        {
            settings.downloadSource = GitHubDownloadSource.SourceId;
            Assert.IsTrue(settings.IsRuntimeConfigured);
            Assert.AreEqual("https://github.com/me/levels/releases/download/MyGame-Release-iOS/catalog_levels.bin",
                LevelCdn.BuildCatalogUrl(settings, LevelCdn.VariantRelease, "iOS"));
            Assert.AreEqual("https://github.com/me/levels/releases/download/MyGame-Cheat-[BuildTarget]",
                LevelCdn.BuildRemoteLoadPath(settings, LevelCdn.VariantCheat));
        }

        [Test]
        public void Prefix_Must_Be_A_Valid_Tag()
        {
            Assert.IsTrue(storage.CheckConfig(settings, out _));
            settings.gamePrefix = "Game của tao";
            Assert.IsFalse(storage.CheckConfig(settings, out _));
        }

        [Test]
        public void First_Upload_Creates_Release_And_Pushes_In_Order()
        {
            UploadOk();
            CollectionAssert.AreEqual(new[] { "release " + Tag, "upload " + Bundle, "upload catalog_levels.bin", "upload catalog_levels.hash" }, server.Log);
            Assert.AreEqual("bundle a", server.TextOf(Bundle));
        }

        [Test]
        public void Changed_File_Is_Swapped_And_Unchanged_Files_Are_Skipped()
        {
            UploadOk();
            server.Log.Clear();
            Write("catalog_levels.hash", "hash 2");
            UploadOk();
            CollectionAssert.AreEqual(new[]
            {
                "upload catalog_levels.hash.new", "delete catalog_levels.hash", "rename catalog_levels.hash.new catalog_levels.hash",
            }, server.Log);
            Assert.AreEqual("hash 2", server.TextOf("catalog_levels.hash"));
            Assert.AreEqual(3, server.Assets.Count);
        }

        [Test]
        public void Leftovers_Of_An_Interrupted_Upload_Are_Hidden_Then_Repaired()
        {
            UploadOk();
            server.Assets.Find(a => a.name == "catalog_levels.hash").name = "catalog_levels.hash.new";
            server.Assets.Find(a => a.name == "catalog_levels.bin").state = "starter";
            Assert.IsTrue(storage.TryListFiles(Target, true, out List<RemoteFileInfo> files, out string error), error);
            CollectionAssert.AreEqual(new[] { Bundle }, files.Select(f => f.Path).ToArray());

            UploadOk();
            CollectionAssert.AreEquivalent(new[] { Bundle, "catalog_levels.bin", "catalog_levels.hash" }, server.Assets.Select(a => a.name).ToArray());
        }

        [Test]
        public void Bad_Gateway_Leaves_An_Empty_Asset_Which_Is_Removed_And_Retried()
        {
            server.BadGatewayNext = 1;
            UploadOk();
            Assert.AreEqual(3, server.Assets.Count);
            Assert.IsTrue(server.Assets.All(a => a.IsComplete));
        }

        [Test]
        public void Rate_Limit_With_Retry_After_Is_Retried_But_Missing_Permission_Is_Not()
        {
            server.SecondaryLimitNext = 2;
            UploadOk();

            Write("catalog_levels.hash", "hash 2");
            server.DenyWrites = true;
            ILevelUploadJob job = Upload();
            Assert.IsFalse(job.Succeeded);
            StringAssert.Contains("Contents: Read and write", job.Message);
            Assert.AreEqual("hash", server.TextOf("catalog_levels.hash"), "upload lỗi thì bản cũ phải còn nguyên");
        }

        [Test]
        public void Repo_That_Players_Cannot_Use_Is_Refused_Before_Writing()
        {
            server.Private = true;
            StringAssert.Contains("PRIVATE", Upload().Message);
            Assert.IsFalse(storage.TestConnection(settings, out _));
            server.Private = false;
            server.Empty = true;
            StringAssert.Contains("commit", Upload().Message);
            Assert.IsFalse(storage.TestConnection(settings, out _));
            server.Empty = false;
            Assert.IsTrue(storage.TestConnection(settings, out string message), message);
            CollectionAssert.IsEmpty(server.Log);

            UploadOk();
            server.Immutable = true;
            StringAssert.Contains("immutable", Upload().Message);
        }

        [Test]
        public void File_Name_GitHub_Would_Rename_Is_Refused()
        {
            Write("levels_test_bộ 1.bundle", "x");
            Assert.IsFalse(Upload().Succeeded);
            CollectionAssert.IsEmpty(server.Log);
        }

        [Test]
        public void Asset_Limit_Is_Checked_Before_Writing()
        {
            UploadOk();
            for (int i = 0; i < 997; i++) server.Add($"old{i}.bundle", "x");
            server.Log.Clear();
            UploadOk();
            Write("levels_main_assets_lvl_1_b.bundle", "b");
            ILevelUploadJob job = Upload();
            Assert.IsFalse(job.Succeeded);
            StringAssert.Contains("1000", job.Message);
            CollectionAssert.IsEmpty(server.Log);
        }

        [Test]
        public void List_Reads_All_Pages_And_Missing_Release_Is_Empty()
        {
            Assert.IsTrue(storage.TryListFiles(Target, true, out List<RemoteFileInfo> files, out string error), error);
            Assert.AreEqual(0, files.Count);
            UploadOk();
            for (int i = 0; i < 230; i++) server.Add($"b{i}.bundle", "x");
            Assert.IsTrue(storage.TryListFiles(Target, true, out files, out error), error);
            Assert.AreEqual(233, files.Count);
            Assert.AreEqual(1, LevelUploadPlan.FindStale(files.Where(f => f.Path == "b0.bundle"), new List<string>(), 7, DateTime.UtcNow).Count,
                "phải đọc được updated_at");
        }

        [Test]
        public void Wrong_Repo_Is_An_Error_Not_An_Empty_List()
        {
            settings.gitHub.repository = "me/typo";
            GitHubStorage typo = new GitHubStorage(new MachineGitHubTokenStore(Path.Combine(dir, "none.json"), _ => "secret"),
                (repo, token) => new GitHubReleaseClient(repo, token, server, _ => Task.CompletedTask));
            Assert.IsFalse(typo.TryListFiles(Target, false, out _, out string error));
            StringAssert.Contains("404", error);
        }

        [Test]
        public void Overwrite_Check_Works_With_Sha256_Only()
        {
            UploadOk();
            Assert.IsTrue(storage.TryListFiles(Target, true, out List<RemoteFileInfo> files, out string error), error);
            string local = Path.Combine(dir, Bundle);
            RemoteHashes hashes = files.Find(f => f.Path == Bundle).Hashes;
            Assert.AreEqual("m", LevelUploadPlan.ResolveRemoteMd5(hashes, local, "m"));
            Write(Bundle, "khác");
            Assert.IsNull(LevelUploadPlan.ResolveRemoteMd5(hashes, local, "m"));
            Assert.AreEqual("r", LevelUploadPlan.ResolveRemoteMd5(new RemoteHashes { md5 = "r" }, local, "m"));
        }

        [Test]
        public void Delete_Removes_Only_Given_Files()
        {
            UploadOk();
            server.Add("old.bundle", "x");
            server.Log.Clear();
            Assert.IsTrue(storage.DeleteFiles(Target, new[] { new RemoteFileInfo { Path = "old.bundle" } }, out string output), output);
            CollectionAssert.AreEqual(new[] { "delete old.bundle" }, server.Log);
        }

        [Test]
        public void Token_Is_Per_Repo_And_Environment_Wins()
        {
            string path = Path.Combine(dir, "keys", "other.json");
            MachineGitHubTokenStore store = new MachineGitHubTokenStore(path, _ => null);
            Assert.IsFalse(store.TryLoad("a/b", out _));
            store.Save("a/b", "1");
            store.Save("c/d", "2");
            store.Save("A/B", "3");
            Assert.IsTrue(new MachineGitHubTokenStore(path, _ => null).TryLoad("a/b", out string token));
            Assert.AreEqual("3", token);
            Assert.IsFalse(store.TryLoad("e/f", out _));
            Assert.IsTrue(new MachineGitHubTokenStore(path, name => name == MachineGitHubTokenStore.TokenVariable ? "env" : null).TryLoad("a/b", out token));
            Assert.AreEqual("env", token);
        }

        /// <summary>GitHub REST API trong bộ nhớ, đủ các đường dẫn mà GitHubReleaseClient gọi. Đường dẫn lạ trả 404.</summary>
        private sealed class FakeGitHub : HttpMessageHandler
        {
            private const string Api = "https://api.github.com/repos/me/levels";
            private const string Uploads = "https://uploads.github.com/repos/me/levels";

            public readonly List<string> Log = new List<string>();
            public readonly List<GitHubAsset> Assets = new List<GitHubAsset>();
            private readonly Dictionary<long, byte[]> contents = new Dictionary<long, byte[]>();
            public bool Private, Empty, Immutable, DenyWrites;
            public int BadGatewayNext, SecondaryLimitNext;
            private bool released;
            private long nextId = 1;

            public string TextOf(string name) => System.Text.Encoding.UTF8.GetString(contents[Assets.Find(a => a.name == name).id]);

            public GitHubAsset Add(string name, string text) => Add(name, System.Text.Encoding.UTF8.GetBytes(text));

            private GitHubAsset Add(string name, byte[] bytes)
            {
                using (SHA256 sha = SHA256.Create())
                {
                    GitHubAsset asset = new GitHubAsset
                    {
                        id = nextId++, name = name, state = "uploaded", size = bytes.Length, updated_at = "2020-01-02T03:04:05Z",
                        digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(),
                    };
                    contents[asset.id] = bytes;
                    Assets.Add(asset);
                    return asset;
                }
            }

            // Client bị Dispose sau mỗi lượt; server giả phải sống tiếp giữa các lượt.
            protected override void Dispose(bool disposing)
            {
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                byte[] body = request.Content != null ? await request.Content.ReadAsByteArrayAsync() : new byte[0];
                string method = request.Method.Method;
                string url = request.RequestUri.GetLeftPart(UriPartial.Path);
                string query = request.RequestUri.Query;
                if (request.Headers.Authorization?.ToString() != "Bearer secret") return Reply("", 401);
                if (request.Headers.UserAgent.Count == 0) return Reply("thiếu User-Agent", 400);
                if (SecondaryLimitNext > 0)
                {
                    SecondaryLimitNext--;
                    HttpResponseMessage limited = Reply("secondary rate limit", 403);
                    limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                    return limited;
                }

                if (method != "GET" && DenyWrites) return Reply("Resource not accessible by personal access token", 403);

                switch (method + " " + url)
                {
                    case "GET " + Api: return Reply($"{{\"full_name\":\"me/levels\",\"private\":{(Private ? "true" : "false")}}}");
                    case "GET " + Api + "/commits": return Empty ? Reply("Git Repository is empty.", 409) : Reply("[]");
                    case "GET " + Api + "/releases/tags/" + Tag: return released ? Reply(ReleaseJson()) : Reply("", 404);
                    case "POST " + Api + "/releases":
                        string json = System.Text.Encoding.UTF8.GetString(body);
                        StringAssert.Contains($"\"tag_name\":\"{Tag}\"", json);
                        StringAssert.Contains("\"make_latest\":\"false\"", json);
                        released = true;
                        Log.Add("release " + Tag);
                        return Reply(ReleaseJson(), 201);
                    case "GET " + Api + "/releases/77/assets":
                        int page = int.Parse(query.Substring(query.IndexOf("&page=", StringComparison.Ordinal) + 6));
                        return Reply("[" + string.Join(",", Assets.Skip((page - 1) * 100).Take(100).Select(a => JsonUtility.ToJson(a))) + "]");
                    case "POST " + Uploads + "/releases/77/assets":
                        string name = Uri.UnescapeDataString(query.Substring("?name=".Length));
                        if (Assets.Exists(a => a.name == name)) return Reply("already_exists", 422);
                        if (BadGatewayNext > 0)
                        {
                            BadGatewayNext--;
                            Add(name, "").state = "starter";
                            return Reply("", 502);
                        }

                        Log.Add("upload " + name);
                        return Reply(JsonUtility.ToJson(Add(name, body)), 201);
                }

                GitHubAsset target = Assets.Find(a => url == $"{Api}/releases/assets/{a.id}");
                if (target == null) return Reply("", 404);
                if (method == "DELETE")
                {
                    Assets.Remove(target);
                    Log.Add("delete " + target.name);
                    return Reply("", 204);
                }

                string newName = JsonUtility.FromJson<GitHubAsset>(System.Text.Encoding.UTF8.GetString(body)).name;
                if (method != "PATCH" || Assets.Exists(a => a.name == newName)) return Reply("already_exists", 422);
                Log.Add($"rename {target.name} {newName}");
                target.name = newName;
                return Reply(JsonUtility.ToJson(target));
            }

            private string ReleaseJson() => $"{{\"id\":77,\"tag_name\":\"{Tag}\",\"immutable\":{(Immutable ? "true" : "false")}}}";

            private static HttpResponseMessage Reply(string body, int status = 200)
            {
                return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) };
            }
        }
    }
}
