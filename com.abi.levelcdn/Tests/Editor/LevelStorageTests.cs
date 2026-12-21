using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Abi.LevelCdn.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Abi.LevelCdn.Tests
{
    public class LevelStorageSelectionTests
    {
        private LevelCdnSettings settings;

        [SetUp]
        public void SetUp()
        {
            settings = ScriptableObject.CreateInstance<LevelCdnSettings>();
            settings.gamePrefix = "MyGame";
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(settings);

        [Test]
        public void Settings_From_1_0_Keep_Their_Storage()
        {
            Assert.AreEqual("host", settings.DownloadSourceId);
            Assert.AreEqual("r2", settings.UploadStorageId);
            settings.provider = LevelCdnStorageProvider.S3Compatible;
            Assert.AreEqual("s3", settings.UploadStorageId);
            settings.uploadStorage = CcdStorage.StorageId;
            Assert.AreEqual(CcdStorage.StorageId, settings.UploadStorageId);
        }

        [Test]
        public void Builtin_Storages_Are_Discovered_With_Gui_And_Download_Source()
        {
            CollectionAssert.IsSubsetOf(new[] { "r2", "s3", "unity-ccd", "github-releases" }, LevelStorages.All.Select(s => s.Id).ToArray());
            foreach (ILevelStorage storage in LevelStorages.All)
            {
                Assert.IsNotNull(LevelStorages.FindGui(storage.Id), storage.Id);
                Assert.IsNotNull(LevelDownloadSources.Find(storage.DownloadSourceId), storage.Id);
            }

            foreach (ILevelDownloadSource source in LevelDownloadSources.All) Assert.IsNotNull(LevelStorages.FindSourceGui(source.Id), source.Id);
        }

        [Test]
        public void Unknown_Ids_Are_Not_Configured_And_Do_Not_Throw()
        {
            settings.downloadSource = "gone";
            Assert.IsNull(settings.DownloadSource);
            Assert.IsFalse(settings.IsRuntimeConfigured);
            Assert.AreEqual("", LevelCdn.BuildPublicBaseUrl(settings, "Cheat", "Android"));
            Assert.IsNull(LevelStorages.Find("gone"));
        }

        [Test]
        public void Ccd_Url_Matches_Addressables_Format()
        {
            settings.downloadSource = CcdDownloadSource.SourceId;
            Assert.IsFalse(settings.IsRuntimeConfigured);
            settings.ccd = new CcdSettings { projectId = " proj ", environmentName = "production", bucketId = "bucket", badge = "" };
            Assert.IsTrue(settings.IsRuntimeConfigured);
            Assert.AreEqual(
                "https://proj.client-api.unity3dusercontent.com/client_api/v1/environments/production/buckets/bucket" +
                "/release_by_badge/latest/entry_by_path/content/?path=MyGame/Release/iOS/catalog_levels.bin",
                LevelCdn.BuildCatalogUrl(settings, LevelCdn.VariantRelease, "iOS"));
            StringAssert.EndsWith("?path=MyGame/Cheat/[BuildTarget]", LevelCdn.BuildRemoteLoadPath(settings, LevelCdn.VariantCheat));
        }

        [Test]
        public void Rclone_Path_And_Config_Check()
        {
            ILevelStorage r2 = LevelStorages.Find("r2");
            Assert.IsFalse(r2.CheckConfig(settings, out _));
            settings.bucketName = "my-bucket";
            settings.rcloneRemote = "r2mygame:";
            Assert.IsTrue(r2.CheckConfig(settings, out _));
            Assert.AreEqual("r2mygame:my-bucket/MyGame/Release/iOS", r2.Describe(new LevelStorageTarget(settings, "Release", "iOS")));
        }

        [Test]
        public void Changing_Download_Source_Requires_Rebuild()
        {
            Assert.IsTrue(LevelUploadPlan.IsBuiltForLoadPath("https://a/x", "https://a/x", out _));
            Assert.IsFalse(LevelUploadPlan.IsBuiltForLoadPath("https://a/x", "https://b/x", out _));
            Assert.IsFalse(LevelUploadPlan.IsBuiltForLoadPath(null, "https://a/x", out _));
        }

        [Test]
        public void Upload_Order_Is_Bundles_Then_Bin_Then_Hash()
        {
            string[] files = { "catalog_levels.hash", "variant.txt", "z_lvl_1.bundle", "catalog_levels.bin", "a_lvl_test_v.bundle" };
            CollectionAssert.AreEqual(new[] { "a_lvl_test_v.bundle", "z_lvl_1.bundle", "catalog_levels.bin", "catalog_levels.hash" },
                LevelUploadPlan.OrderForUpload(files, LevelUploadScope.All));
            CollectionAssert.AreEqual(new[] { "z_lvl_1.bundle", "catalog_levels.bin", "catalog_levels.hash" },
                LevelUploadPlan.OrderForUpload(files, LevelUploadScope.OriginOnly));
        }
    }

    public class CcdStorageTests
    {
        private const string Folder = "MyGame/Cheat/Android";

        private string dir;
        private FakeCcdServer server;
        private LevelCdnSettings settings;
        private CcdStorage storage;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "levelcdn_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "levels_main_assets_lvl_0_a.bundle"), "bundle a");
            File.WriteAllText(Path.Combine(dir, "catalog_levels.bin"), "bin");
            File.WriteAllText(Path.Combine(dir, "catalog_levels.hash"), "hash");
            File.WriteAllText(Path.Combine(dir, "variant.txt"), "Cheat");

            server = new FakeCcdServer();
            settings = ScriptableObject.CreateInstance<LevelCdnSettings>();
            settings.gamePrefix = "MyGame";
            settings.ccd = new CcdSettings { projectId = "proj", environmentName = "production", bucketId = "bucket" };
            MachineCcdCredentialStore keys = new MachineCcdCredentialStore(Path.Combine(dir, "keys", "k.json"), _ => null);
            keys.Save("proj", new CcdCredentials("id", "secret"));
            storage = new CcdStorage(keys, (ccd, key) => new CcdClient(ccd, key, server, _ => Task.CompletedTask));
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(settings);
            Directory.Delete(dir, true);
        }

        private LevelStorageTarget Target => new LevelStorageTarget(settings, "Cheat", "Android");

        private ILevelUploadJob Upload()
        {
            ILevelUploadJob job = storage.StartUpload(Target, dir, LevelUploadScope.All);
            Assert.IsTrue(SpinWait.SpinUntil(() => job.IsDone, 10000), "upload không kết thúc");
            return job;
        }

        [Test]
        public void Upload_Pushes_In_Order_Then_Releases()
        {
            ILevelUploadJob job = Upload();
            Assert.IsTrue(job.Succeeded, job.Message);
            CollectionAssert.AreEqual(new[]
            {
                $"put {Folder}/levels_main_assets_lvl_0_a.bundle", $"put {Folder}/catalog_levels.bin", $"put {Folder}/catalog_levels.hash", "release",
            }, server.Log);
            Assert.AreEqual("bundle a", server.Contents[$"{Folder}/levels_main_assets_lvl_0_a.bundle"]);
            Assert.IsFalse(server.SignedUrlGotCredentials, "khoá service account không được gửi tới signed URL");
        }

        [Test]
        public void Second_Upload_Skips_Unchanged_Files_But_Still_Releases()
        {
            Upload();
            server.Log.Clear();
            File.WriteAllText(Path.Combine(dir, "catalog_levels.hash"), "hash 2");
            Assert.IsTrue(Upload().Succeeded);
            CollectionAssert.AreEqual(new[] { $"put {Folder}/catalog_levels.hash", "release" }, server.Log);
        }

        [Test]
        public void Interrupted_Entry_Is_Uploaded_Again()
        {
            Upload();
            server.Entries.Find(e => e.path.EndsWith(".bin")).complete = false;
            server.Log.Clear();
            Assert.IsTrue(Upload().Succeeded);
            CollectionAssert.AreEqual(new[] { $"put {Folder}/catalog_levels.bin", "release" }, server.Log);
        }

        [Test]
        public void Custom_Badge_Is_Assigned_To_The_New_Release()
        {
            settings.ccd.badge = "live";
            Assert.IsTrue(Upload().Succeeded);
            Assert.AreEqual("badge live=release-1", server.Log.Last());
        }

        [Test]
        public void Failed_Upload_Never_Releases()
        {
            server.FailPutWith = HttpStatusCode.Forbidden;
            ILevelUploadJob job = Upload();
            Assert.IsFalse(job.Succeeded);
            StringAssert.Contains("403", job.Message);
            CollectionAssert.DoesNotContain(server.Log, "release");
        }

        [Test]
        public void Rate_Limit_Is_Retried()
        {
            server.RateLimitNext = 2;
            ILevelUploadJob job = Upload();
            Assert.IsTrue(job.Succeeded, job.Message);
        }

        [Test]
        public void List_Reads_All_Pages_And_Only_This_Folder()
        {
            for (int i = 0; i < 230; i++) server.Add($"{Folder}/b{i}.bundle", "x");
            server.Add("MyGame/Release/Android/other.bundle", "x");
            server.Add($"{Folder}/broken.bundle", "x").complete = false;
            Assert.IsTrue(storage.TryListFiles(Target, true, out List<RemoteFileInfo> files, out string error), error);
            Assert.AreEqual(230, files.Count);
            Assert.AreEqual("b0.bundle", files[0].Path);
            Assert.IsNotEmpty(files[0].Hashes.md5);
            Assert.AreEqual(1, LevelUploadPlan.FindStale(files.Take(1), new List<string>(), 7, DateTime.UtcNow).Count, "phải đọc được last_modified");
        }

        [Test]
        public void Delete_Removes_Only_Given_Files_Then_Releases()
        {
            Upload();
            server.Add($"{Folder}/old.bundle", "x");
            server.Log.Clear();
            Assert.IsTrue(storage.DeleteFiles(Target, new[] { new RemoteFileInfo { Path = "old.bundle" } }, out string output), output);
            CollectionAssert.AreEqual(new[] { $"delete {Folder}/old.bundle", "release" }, server.Log);
            Assert.AreEqual(3, server.Entries.Count);
        }

        [Test]
        public void Unknown_Environment_Is_Explained()
        {
            settings.ccd.environmentName = "prod";
            Assert.IsFalse(storage.TryListFiles(Target, false, out _, out string error));
            StringAssert.Contains("production", error);
        }

        [Test]
        public void Private_Bucket_Flag_Is_Read()
        {
            Assert.IsTrue(storage.TryGetBucket(settings, out CcdBucket bucket, out string error), error);
            Assert.AreEqual("levels", bucket.name);
            Assert.IsTrue(bucket.@private);
        }

        [Test]
        public void Credentials_Are_Per_Project_And_Environment_Wins()
        {
            string path = Path.Combine(dir, "keys", "other.json");
            MachineCcdCredentialStore store = new MachineCcdCredentialStore(path, _ => null);
            Assert.IsFalse(store.TryLoad("a", out _));
            store.Save("a", new CcdCredentials("ka", "sa"));
            store.Save("b", new CcdCredentials("kb", "sb"));
            store.Save("a", new CcdCredentials("ka2", "sa2"));
            Assert.IsTrue(new MachineCcdCredentialStore(path, _ => null).TryLoad("a", out CcdCredentials a));
            Assert.AreEqual("ka2", a.KeyId);
            Assert.IsTrue(store.TryLoad("b", out CcdCredentials b));
            Assert.AreEqual("sb", b.SecretKey);
            Assert.IsFalse(store.TryLoad("c", out _));

            MachineCcdCredentialStore ci = new MachineCcdCredentialStore(path, name => "env_" + name);
            Assert.IsTrue(ci.TryLoad("a", out CcdCredentials env));
            Assert.AreEqual("env_" + MachineCcdCredentialStore.KeyIdVariable, env.KeyId);
        }

        /// <summary>CCD Management API trong bộ nhớ, đủ các đường dẫn mà CcdClient gọi. Đường dẫn lạ trả 404.</summary>
        private sealed class FakeCcdServer : HttpMessageHandler
        {
            private const string Project = "/ccd/management/v1/projects/proj";
            private const string Bucket = Project + "/environments/env-1/buckets/bucket";
            private const string SignedHost = "signed.example.com";

            public readonly List<string> Log = new List<string>();
            public readonly List<CcdEntry> Entries = new List<CcdEntry>();
            public readonly Dictionary<string, string> Contents = new Dictionary<string, string>();
            public HttpStatusCode FailPutWith = HttpStatusCode.OK;
            public int RateLimitNext;
            public bool SignedUrlGotCredentials;
            private int releases;

            public CcdEntry Add(string path, string md5)
            {
                CcdEntry entry = new CcdEntry
                {
                    entryid = "e" + Entries.Count, path = path, content_hash = md5, complete = true, last_modified = "2020-01-02T03:04:05.123Z",
                };
                Entries.Add(entry);
                return entry;
            }

            // Kho bị Dispose sau mỗi lượt; server giả phải sống tiếp giữa các lượt.
            protected override void Dispose(bool disposing)
            {
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string body = request.Content != null ? await request.Content.ReadAsStringAsync() : "";
                if (request.RequestUri.Host == SignedHost)
                {
                    SignedUrlGotCredentials |= request.Headers.Authorization != null;
                    if (FailPutWith != HttpStatusCode.OK) return Reply("", FailPutWith);
                    CcdEntry target = Entries.Find(e => e.entryid == request.RequestUri.AbsolutePath.Trim('/'));
                    target.complete = true;
                    Contents[target.path] = body;
                    Log.Add("put " + target.path);
                    return Reply("");
                }

                string expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("id:secret"));
                if (request.Headers.Authorization?.ToString() != expected) return Reply("", HttpStatusCode.Unauthorized);
                if (RateLimitNext > 0)
                {
                    RateLimitNext--;
                    return Reply("", (HttpStatusCode)429);
                }

                string path = request.RequestUri.AbsolutePath;
                Dictionary<string, string> query = request.RequestUri.Query.TrimStart('?').Split('&').Where(p => p.Contains("="))
                    .ToDictionary(p => p.Split('=')[0], p => Uri.UnescapeDataString(p.Split('=')[1]));
                switch (request.Method + " " + path)
                {
                    case "GET " + Project + "/environments":
                        return Reply("[{\"id\":\"env-0\",\"name\":\"dev\"},{\"id\":\"env-1\",\"name\":\"production\"}]");
                    case "GET " + Bucket:
                        return Reply("{\"id\":\"bucket\",\"name\":\"levels\",\"private\":true}");
                    case "GET " + Bucket + "/entries":
                        int start = query.TryGetValue("starting_after", out string after) ? Entries.FindIndex(e => e.entryid == after) + 1 : 0;
                        return Reply("[" + string.Join(",", Entries.Skip(start).Take(int.Parse(query["per_page"])).Select(e => JsonUtility.ToJson(e))) + "]");
                    case "POST " + Bucket + "/entry_by_path":
                        Assert.AreEqual("true", query["updateIfExists"]);
                        CcdEntry sent = JsonUtility.FromJson<CcdEntry>(body);
                        StringAssert.Contains("\"signed_url\":true", body);
                        CcdEntry entry = Entries.Find(e => e.path == query["path"]) ?? Add(query["path"], "");
                        entry.content_hash = sent.content_hash;
                        entry.complete = false;
                        return Reply($"{{\"entryid\":\"{entry.entryid}\",\"signed_url\":\"https://{SignedHost}/{entry.entryid}\"}}");
                    case "POST " + Bucket + "/releases":
                        Log.Add("release");
                        releases++;
                        return Reply($"{{\"releaseid\":\"release-{releases}\",\"releasenum\":{releases}}}");
                    case "PUT " + Bucket + "/badges":
                        Log.Add($"badge {body.Split('"')[3]}={body.Split('"')[7]}");
                        return Reply("{}");
                }

                if (request.Method == HttpMethod.Delete && path.StartsWith(Bucket + "/entries/"))
                {
                    CcdEntry removed = Entries.Find(e => path.EndsWith("/" + e.entryid));
                    Entries.Remove(removed);
                    Log.Add("delete " + removed.path);
                    return Reply("", HttpStatusCode.NoContent);
                }

                return Reply("", HttpStatusCode.NotFound);
            }

            private static HttpResponseMessage Reply(string body, HttpStatusCode status = HttpStatusCode.OK)
            {
                return new HttpResponseMessage(status) { Content = new StringContent(body) };
            }
        }
    }
}
