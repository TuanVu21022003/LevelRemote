using System;
using System.Collections.Generic;
using Abi.LevelCdn.Editor;
using NUnit.Framework;

namespace Abi.LevelCdn.Tests
{
    public class LevelEntryPlannerTests
    {
        [Test]
        public void ClassifyMain()
        {
            LevelFileClass main = LevelEntryPlanner.ClassifyMain("Level_101", 150);
            Assert.AreEqual(LevelFileKind.Main, main.Kind);
            Assert.AreEqual("Levels/Level_101", main.Address);
            Assert.AreEqual("lvl_1", main.Label);

            Assert.AreEqual(LevelFileKind.MainAboveMax, LevelEntryPlanner.ClassifyMain("Level_151", 150).Kind);
            Assert.AreEqual(LevelFileKind.BadName, LevelEntryPlanner.ClassifyMain("Level_5 1", 150).Kind);
        }

        [Test]
        public void ClassifyTest()
        {
            LevelFileClass test = LevelEntryPlanner.ClassifyTest("VersionA/Level_5.json");
            Assert.AreEqual(LevelFileKind.Test, test.Kind);
            Assert.AreEqual("Levels/TEST/VersionA/Level_5", test.Address);
            Assert.AreEqual("lvl_test_VersionA", test.Label);

            Assert.AreEqual(LevelFileKind.TestAtRoot, LevelEntryPlanner.ClassifyTest("Level_5.json").Kind);
            Assert.AreEqual(LevelFileKind.BadName, LevelEntryPlanner.ClassifyTest("VersionA/Sub/Level_5.json").Kind);
            Assert.AreEqual(LevelFileKind.BadName, LevelEntryPlanner.ClassifyTest("VersionA/Foo.json").Kind);
        }

        [Test]
        public void FindMissingLevels()
        {
            CollectionAssert.AreEqual(new[] { 2, 4 }, LevelEntryPlanner.FindMissingLevels(new[] { 1, 3, 5 }, 5));
            CollectionAssert.IsEmpty(LevelEntryPlanner.FindMissingLevels(new[] { 1, 2 }, 2));
        }

        [Test]
        public void DescribeUnsavedScenes()
        {
            Assert.IsNull(LevelEntryPlanner.DescribeUnsavedScenes(new List<string>()));
            StringAssert.Contains("Main", LevelEntryPlanner.DescribeUnsavedScenes(new List<string> { "Main", "" }));
        }
    }

    public class LevelUploadPlanTests
    {
        private const string MainBundle = "levels_main_assets_lvl_0_abc.bundle";
        private const string TestBundle = "levels_test_assets_lvl_test_versiona_def.bundle";

        [Test]
        public void Scope_Filter()
        {
            Assert.IsTrue(LevelUploadPlan.IsIncluded("catalog_levels.bin", LevelUploadScope.TestOnly));
            Assert.IsTrue(LevelUploadPlan.IsIncluded("catalog_levels.hash", LevelUploadScope.OriginOnly));
            Assert.IsFalse(LevelUploadPlan.IsIncluded(LevelUploadPlan.VariantMarkerFileName, LevelUploadScope.All));

            Assert.IsTrue(LevelUploadPlan.IsIncluded(MainBundle, LevelUploadScope.All));
            Assert.IsTrue(LevelUploadPlan.IsIncluded(MainBundle, LevelUploadScope.OriginOnly));
            Assert.IsFalse(LevelUploadPlan.IsIncluded(MainBundle, LevelUploadScope.TestOnly));
            Assert.IsTrue(LevelUploadPlan.IsIncluded(TestBundle, LevelUploadScope.TestOnly));
            Assert.IsFalse(LevelUploadPlan.IsIncluded(TestBundle, LevelUploadScope.OriginOnly));
        }

        [Test]
        public void Upload_Steps_Are_Bundles_Then_Bin_Then_Hash()
        {
            List<string> steps = LevelUploadPlan.BuildUploadSteps("C:/ServerData/Android", "remote:bucket/Game/Cheat/Android", LevelUploadScope.All);
            Assert.AreEqual(3, steps.Count);
            StringAssert.Contains("*.bundle", steps[0]);
            StringAssert.Contains("immutable", steps[0]);
            StringAssert.Contains("catalog_*.bin", steps[1]);
            StringAssert.Contains("no-cache", steps[1]);
            StringAssert.Contains("catalog_*.hash", steps[2]);
            StringAssert.Contains("max-age=300", steps[2]);
        }

        [Test]
        public void CanUpload_Requires_Matching_Marker()
        {
            Assert.IsTrue(LevelUploadPlan.CanUpload("Cheat", "Cheat", out _));
            Assert.IsFalse(LevelUploadPlan.CanUpload("Release", "Cheat", out _));
            Assert.IsFalse(LevelUploadPlan.CanUpload(null, "Cheat", out _));
            Assert.IsFalse(LevelUploadPlan.CanUpload("Cheat", null, out _));
        }

        [Test]
        public void CanClean_Requires_Local_Catalog_To_Be_Live()
        {
            Assert.IsTrue(LevelUploadPlan.CanClean("ABC\n", " abc", out _));
            Assert.IsFalse(LevelUploadPlan.CanClean("abc", "def", out _));
            Assert.IsFalse(LevelUploadPlan.CanClean("", "def", out _));
            Assert.IsFalse(LevelUploadPlan.CanClean("abc", "", out _));
        }

        [Test]
        public void FindStale_Keeps_Current_And_Recent_Files()
        {
            DateTime now = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
            List<RemoteFileInfo> remote = new List<RemoteFileInfo>
            {
                new RemoteFileInfo { Path = "current.bundle", Name = "current.bundle", ModTime = "2026-01-01T00:00:00Z" },
                new RemoteFileInfo { Path = "old.bundle", Name = "old.bundle", ModTime = "2026-12-01T00:00:00Z" },
                new RemoteFileInfo { Path = "recent.bundle", Name = "recent.bundle", ModTime = "2026-12-20T00:00:00Z" },
                new RemoteFileInfo { Path = "nodate.bundle", Name = "nodate.bundle", ModTime = "garbage" },
            };

            List<RemoteFileInfo> stale = LevelUploadPlan.FindStale(remote, new List<string> { "current.bundle" }, 7, now);
            Assert.AreEqual(1, stale.Count);
            Assert.AreEqual("old.bundle", stale[0].Path);
        }

        [Test]
        public void IntersectConfirmedStale_Never_Adds_Unconfirmed_Files()
        {
            List<RemoteFileInfo> confirmed = new List<RemoteFileInfo> { new RemoteFileInfo { Path = "a" }, new RemoteFileInfo { Path = "b" } };
            List<RemoteFileInfo> fresh = new List<RemoteFileInfo> { new RemoteFileInfo { Path = "b" }, new RemoteFileInfo { Path = "c" } };
            List<RemoteFileInfo> result = LevelUploadPlan.IntersectConfirmedStale(confirmed, fresh);
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("b", result[0].Path);
        }

        [Test]
        public void Overwrite_Conflicts_Are_Same_Name_Different_Content()
        {
            Dictionary<string, string> local = new Dictionary<string, string> { { "same", "AA" }, { "diff", "aa" }, { "new", "aa" }, { "nomd5", "aa" } };
            Dictionary<string, string> remote = new Dictionary<string, string> { { "same", "aa" }, { "diff", "bb" }, { "nomd5", null } };
            CollectionAssert.AreEqual(new[] { "diff", "nomd5" }, LevelUploadPlan.FindOverwriteConflicts(local, remote));
        }

        [Test]
        public void ParseUnityRevision_Reads_Bundle_Header()
        {
            string header = "UnityFS\0\0\0\0\u00085.x.x\06000.3.12f1\0rest";
            Assert.AreEqual("6000.3.12f1", LevelUploadPlan.ParseUnityRevision(header));
            Assert.IsNull(LevelUploadPlan.ParseUnityRevision("NotABundle"));
        }

        [Test]
        public void Purge_Batches()
        {
            List<string> urls = new List<string>();
            for (int i = 0; i < 65; i++) urls.Add("u" + i);
            List<List<string>> batches = LevelUploadPlan.BuildPurgeBatches(urls);
            Assert.AreEqual(3, batches.Count);
            Assert.AreEqual(5, batches[2].Count);
        }

        [Test]
        public void Only_Android_And_iOS_Have_Level_Folders()
        {
            Assert.IsTrue(LevelUploadPlan.IsSupportedLevelBuildTarget("Android"));
            Assert.IsTrue(LevelUploadPlan.IsSupportedLevelBuildTarget("iOS"));
            Assert.IsFalse(LevelUploadPlan.IsSupportedLevelBuildTarget("StandaloneWindows64"));
        }
    }
}
