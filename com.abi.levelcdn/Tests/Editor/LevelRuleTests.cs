using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace Abi.LevelCdn.Tests
{
    public class LevelAddressTests
    {
        [Test]
        public void Address_And_ChunkLabel_Follow_Convention()
        {
            Assert.AreEqual("Levels/Level_7", LevelAddress.GetLevelAddress(7));
            Assert.AreEqual("Levels/TEST/VersionA/Level_7", LevelAddress.GetTestAddress(7, "VersionA"));
            Assert.AreEqual("lvl_0", LevelAddress.GetChunkLabel(1));
            Assert.AreEqual("lvl_0", LevelAddress.GetChunkLabel(100));
            Assert.AreEqual("lvl_1", LevelAddress.GetChunkLabel(101));
            Assert.AreEqual("lvl_0", LevelAddress.GetChunkLabel(0));
            Assert.AreEqual("lvl_test_VersionA", LevelAddress.GetTestLabel("VersionA"));
        }

        [Test]
        public void ChunkLabelForAddress_Handles_Production_Test_And_Garbage()
        {
            Assert.AreEqual("lvl_1", LevelAddress.GetChunkLabelForAddress("Levels/Level_123"));
            Assert.AreEqual("lvl_test_VersionA", LevelAddress.GetChunkLabelForAddress("Levels/TEST/VersionA/Level_5"));
            Assert.IsNull(LevelAddress.GetChunkLabelForAddress("Levels/Level_abc"));
            Assert.IsNull(LevelAddress.GetChunkLabelForAddress(""));
        }

        [Test]
        public void SyncOrder_Prefers_Current_Then_Ahead_Then_Behind_Then_Test()
        {
            int current = LevelAddress.SyncOrder("lvl_2", 2);
            int ahead = LevelAddress.SyncOrder("lvl_3", 2);
            int behind = LevelAddress.SyncOrder("lvl_1", 2);
            int test = LevelAddress.SyncOrder("lvl_test_VersionA", 2);
            Assert.Less(current, ahead);
            Assert.Less(ahead, behind);
            Assert.Less(behind, test);
        }

        [Test]
        public void SanitizeVersion_Rejects_Path_Tricks()
        {
            Assert.AreEqual("VersionA", LevelAddress.SanitizeVersion("  VersionA/ "));
            Assert.AreEqual("", LevelAddress.SanitizeVersion("a/b"));
            Assert.AreEqual("", LevelAddress.SanitizeVersion(".."));
            Assert.AreEqual("", LevelAddress.SanitizeVersion(null));
        }

        [Test]
        public void TryParseLevelFileName_Is_Strict()
        {
            Assert.IsTrue(LevelAddress.TryParseLevelFileName("Level_12", out int level));
            Assert.AreEqual(12, level);
            Assert.IsFalse(LevelAddress.TryParseLevelFileName("Level_12 1", out _));
            Assert.IsFalse(LevelAddress.TryParseLevelFileName("Level_0", out _));
            Assert.IsFalse(LevelAddress.TryParseLevelFileName("LevelData_3", out _));
            Assert.IsFalse(LevelAddress.TryParseLevelFileName("Level_", out _));
        }
    }

    public class LevelGateRuleTests
    {
        [Test]
        public void Offline_Never_Waits()
        {
            Assert.AreEqual(LevelGateWait.None, LevelGateRule.Decide(false, false, false, true, false, true));
        }

        [Test]
        public void Ready_Level_With_RemoteConfig_Read_And_No_Test_Does_Not_Wait()
        {
            Assert.AreEqual(LevelGateWait.None, LevelGateRule.Decide(true, true, true, false, false, true));
        }

        [Test]
        public void Missing_Level_Waits_For_Catalog_Unless_In_Backoff()
        {
            Assert.AreEqual(LevelGateWait.Catalog, LevelGateRule.Decide(true, false, true, false, false, true));
            Assert.AreEqual(LevelGateWait.None, LevelGateRule.Decide(true, false, true, false, false, false));
        }

        [Test]
        public void Unread_RemoteConfig_Is_Waited_For()
        {
            Assert.AreEqual(LevelGateWait.RemoteConfig, LevelGateRule.Decide(true, true, false, false, true, true));
        }

        [Test]
        public void Catalog_Retry_Backoff()
        {
            Assert.IsTrue(LevelGateRule.IsCatalogRetryAllowed(-1d));
            Assert.IsFalse(LevelGateRule.IsCatalogRetryAllowed(10d));
            Assert.IsTrue(LevelGateRule.IsCatalogRetryAllowed(LevelGateRule.CatalogRetryBackoffSeconds));
        }
    }

    public class LevelLocationTests
    {
        private static IResourceLocation Remote() => new ResourceLocationBase("Levels/Level_5", "id", "provider", typeof(TextAsset));

        [Test]
        public void Cached_Remote_Wins_Over_Baked()
        {
            LevelLocation location = new LevelLocation(Remote(), true, true, "");
            Assert.IsTrue(location.UseRemote);
            Assert.IsTrue(location.IsReadyOffline);
            Assert.AreEqual(LevelSource.Cdn, location.RemoteSource);
        }

        [Test]
        public void Baked_Wins_Over_Uncached_Remote()
        {
            LevelLocation location = new LevelLocation(Remote(), true, false, "");
            Assert.IsFalse(location.UseRemote);
            Assert.IsTrue(location.IsReadyOffline);
        }

        [Test]
        public void Uncached_Remote_Is_Used_Only_When_Nothing_Is_Baked()
        {
            LevelLocation location = new LevelLocation(Remote(), false, false, "");
            Assert.IsTrue(location.UseRemote);
            Assert.IsFalse(location.IsReadyOffline);
        }

        [Test]
        public void Nothing_Anywhere()
        {
            LevelLocation location = new LevelLocation(null, false, false, "");
            Assert.IsFalse(location.HasAny);
            Assert.IsFalse(location.UseRemote);
        }

        [Test]
        public void Test_Version_Is_Reported_In_Source()
        {
            LevelLocation location = new LevelLocation(Remote(), false, true, "VersionA");
            Assert.AreEqual("test:VersionA", location.RemoteSource);
        }

        [Test]
        public void Request_Borrowing_Another_Level_Disallows_Test()
        {
            Assert.IsTrue(new LevelRequest(5, 5).AllowTest);
            Assert.IsFalse(new LevelRequest(500, 5).AllowTest);
            Assert.IsFalse(new LevelRequest(1, 0).IsValid);
            Assert.AreEqual("Levels/Level_5", new LevelRequest(500, 5).Address);
        }

        [Test]
        public void BakedOnly_Range()
        {
            Assert.IsTrue(LevelSourceRule.IsBakedOnly(1, 2));
            Assert.IsTrue(LevelSourceRule.IsBakedOnly(2, 2));
            Assert.IsFalse(LevelSourceRule.IsBakedOnly(3, 2));
            Assert.IsFalse(LevelSourceRule.IsBakedOnly(1, 0));
        }
    }

    public class LevelTestSelectorTests
    {
        [Test]
        public void Resolve_Priority()
        {
            Assert.AreEqual("", LevelTestSelector.Resolve(LevelTestSelector.OverrideOff, true, "VersionA"));
            Assert.AreEqual("VersionB", LevelTestSelector.Resolve("VersionB", true, "VersionA"));
            Assert.AreEqual("VersionA", LevelTestSelector.Resolve(LevelTestSelector.OverrideRemote, true, "VersionA"));
            Assert.AreEqual("", LevelTestSelector.Resolve(LevelTestSelector.OverrideRemote, false, "VersionA"));
            Assert.AreEqual("", LevelTestSelector.Resolve(null, true, "../x"));
        }

        [Test]
        public void NormalizeOverride_Drops_Removed_Version_Only_When_List_Is_Authoritative()
        {
            List<string> available = new List<string> { "VersionA" };
            Assert.AreEqual("VersionA", LevelTestSelector.NormalizeOverride("VersionA", available));
            Assert.AreEqual(LevelTestSelector.OverrideRemote, LevelTestSelector.NormalizeOverride("Gone", available));
            Assert.AreEqual("Gone", LevelTestSelector.NormalizeOverride("Gone", available, false));
            Assert.AreEqual(LevelTestSelector.OverrideOff, LevelTestSelector.NormalizeOverride(LevelTestSelector.OverrideOff, available));
        }
    }

    public class LevelCdnUrlTests
    {
        private LevelCdnSettings settings;

        [SetUp]
        public void SetUp()
        {
            settings = ScriptableObject.CreateInstance<LevelCdnSettings>();
            settings.host = "https://cdn.example.com/";
            settings.gamePrefix = "/MyGame/";
            settings.bucketName = "my-bucket";
            settings.rcloneRemote = "r2mygame:";
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(settings);
        }

        [Test]
        public void Urls_And_Remote_Paths_Are_Normalized()
        {
            Assert.AreEqual("https://cdn.example.com/MyGame/Cheat/Android/catalog_levels.bin",
                LevelCdn.BuildCatalogUrl(settings, LevelCdn.VariantCheat, "Android"));
            Assert.AreEqual("https://cdn.example.com/MyGame/Release/[BuildTarget]",
                LevelCdn.BuildRemoteLoadPath(settings, LevelCdn.VariantRelease));
            Assert.AreEqual("r2mygame:my-bucket/MyGame/Release/iOS",
                LevelCdn.BuildRemoteDest(settings, LevelCdn.VariantRelease, "iOS"));
        }

        [Test]
        public void Configured_Flags()
        {
            Assert.IsTrue(settings.IsRuntimeConfigured);
            Assert.IsTrue(settings.IsUploadConfigured);
            settings.bucketName = " ";
            Assert.IsFalse(settings.IsUploadConfigured);
            settings.host = "";
            Assert.IsFalse(settings.IsRuntimeConfigured);
        }
    }
}
