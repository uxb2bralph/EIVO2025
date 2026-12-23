using System.Security.Cryptography;
using CommonLib.Core.AutoUpdate;
using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using WebHome.Controllers;
using WebHome.Properties;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Controllers
{
    /// <summary>ProcessorUnit 自動更新：WebHome 端版本資訊與套件下載。</summary>
    public class ProcessorUnitReleaseControllerTests : IDisposable
    {
        private const string Version = "2026.12.23.900";
        private static readonly Guid Token = Guid.NewGuid();

        private readonly string _root = Directory.CreateTempSubdirectory("pu-release-").FullName;
        private readonly string _releasePath;
        private readonly string _originalPath = AppSettings.Default.ProcessorUnitReleasePath;
        private readonly TestApplicationDbContext _db = new($"Release_{Guid.NewGuid():N}");

        public ProcessorUnitReleaseControllerTests()
        {
            _releasePath = Directory.CreateDirectory(Path.Combine(_root, "release")).FullName;
            AppSettings.Default.ProcessorUnitReleasePath = _releasePath;
            _db.Set<ProcessorUnit>().Add(new ProcessorUnit { ProcessorID = 1, ProcessorToken = Token });
            _db.SaveChanges();
        }

        public void Dispose()
        {
            AppSettings.Default.ProcessorUnitReleasePath = _originalPath;
            _db.Dispose();
            Directory.Delete(_root, true);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("not-a-guid")]
        [InlineData("00000000-0000-0000-0000-000000000001")]
        public void UnregisteredUnit_IsRejected(string? token)
        {
            Publish("package.zip");
            var controller = CreateController(token);

            Assert.IsType<UnauthorizedResult>(controller.Manifest());
            Assert.IsType<UnauthorizedResult>(controller.Download(Version));
        }

        [Fact]
        public void NothingPublished_ReturnsNotFound()
        {
            var controller = CreateController(Token.ToString());

            Assert.IsType<NotFoundResult>(controller.Manifest());
            Assert.IsType<NotFoundResult>(controller.Download(null));
        }

        [Fact]
        public void RegisteredUnit_CanReadManifestAndDownload()
        {
            Publish("package.zip");
            var controller = CreateController(Token.ToString());

            var release = Assert.IsType<ProcessorUnitRelease>(Assert.IsType<JsonResult>(controller.Manifest()).Value);
            var file = Assert.IsType<PhysicalFileResult>(controller.Download(release.Version));

            Assert.True(release.Matches(file.FileName));
            Assert.IsType<NotFoundResult>(controller.Download("2026.12.23.901"));
        }

        [Fact]
        public void ManifestPointingOutsideReleaseFolder_IsNotServed()
        {
            File.WriteAllText(Path.Combine(_root, "secret.zip"), "secret");
            Publish("package.zip", manifestFileName: "../secret.zip");

            Assert.IsType<NotFoundResult>(CreateController(Token.ToString()).Download(Version));
        }

        private void Publish(string fileName, string? manifestFileName = null)
        {
            var content = "package"u8.ToArray();
            File.WriteAllBytes(Path.Combine(_releasePath, fileName), content);
            File.WriteAllText(Path.Combine(_releasePath, ProcessorUnitRelease.ManifestFileName),
                $$"""{"version":"{{Version}}","fileName":"{{manifestFileName ?? fileName}}","sha256":"{{Convert.ToHexString(SHA256.HashData(content))}}","size":{{content.Length}}}""");
        }

        private TestableController CreateController(string? token)
        {
            var controller = new TestableController(new GenericDbContext<ApplicationDbContext>(_db));
            if (token != null)
            {
                controller.Request.Headers[ProcessorUnitRelease.TokenHeader] = token;
            }
            return controller;
        }

        private class TestableController : ProcessorUnitReleaseController
        {
            public TestableController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            }
        }
    }
}
