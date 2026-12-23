using CommonLib.Core.AutoUpdate;

namespace WebHome.Test.Infrastructure
{
    /// <summary>ProcessorUnit 自動更新：檔案覆蓋與還原、版本判斷。</summary>
    public class InstallSwapperTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("pu-swap-").FullName;

        public InstallSwapperTests()
        {
            Write("target/a.dll", "old-a");
            Write("target/z.dll", "old-z");
            Write("target/custom.txt", "keep");
            Write("target/App_Data/App.settings.json", "settings");

            Write("source/a.dll", "new-a");
            Write("source/zh-TW/res.dll", "new-res");
            Write("source/z.dll", "new-z");
            Write("source/App_Data/App.settings.json", "overwritten");
        }

        public void Dispose() => Directory.Delete(_root, true);

        [Fact]
        public void Apply_ReplacesFiles_ButKeepsSettingsAndExtraFiles()
        {
            CreateSwapper().Apply();

            Assert.Equal("new-a", Read("target/a.dll"));
            Assert.Equal("new-res", Read("target/zh-TW/res.dll"));
            Assert.Equal("keep", Read("target/custom.txt"));
            Assert.Equal("settings", Read("target/App_Data/App.settings.json"));
            Assert.Equal("old-a", Read("target/_update/backup/a.dll"));
        }

        [Fact]
        public void Rollback_RestoresOriginalFiles()
        {
            var swapper = CreateSwapper();
            swapper.Apply();
            swapper.Rollback();

            AssertOriginal();
        }

        [Fact]
        public void Apply_WhenFileIsLocked_RestoresAndThrows()
        {
            using (new FileStream(PathOf("target/z.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<IOException>(() => CreateSwapper().Apply());
            }

            AssertOriginal();
        }

        [Theory]
        [InlineData("2026.12.23.1001", true)]
        [InlineData("2026.12.23.1000", false)]
        [InlineData("2026.12.9.2359", false)]
        [InlineData("invalid", false)]
        [InlineData(null, false)]
        public void IsNewerThan_ComparesNumerically(string? version, bool expected)
            => Assert.Equal(expected,
                new ProcessorUnitRelease { Version = version }.IsNewerThan(new Version(2026, 12, 23, 1000)));

        [Fact]
        public void DefaultAssemblyVersion_IsNotStamped()
        {
            Assert.False(ProcessorUnitRelease.IsStamped(new Version(1, 0, 0, 0)));
            Assert.True(ProcessorUnitRelease.IsStamped(new Version(2026, 12, 23, 0)));
        }

        private void AssertOriginal()
        {
            Assert.Equal("old-a", Read("target/a.dll"));
            Assert.Equal("old-z", Read("target/z.dll"));
            Assert.False(File.Exists(PathOf("target/zh-TW/res.dll")));
        }

        private InstallSwapper CreateSwapper()
            => new(PathOf("source"), PathOf("target"), PathOf("target/_update/backup"), TimeSpan.FromSeconds(1));

        private string PathOf(string path) => Path.Combine(_root, path);
        private string Read(string path) => File.ReadAllText(PathOf(path));

        private void Write(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(path))!);
            File.WriteAllText(PathOf(path), content);
        }
    }
}
