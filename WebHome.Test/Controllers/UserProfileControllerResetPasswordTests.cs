using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.Models.ViewModel;
using WebHome.Controllers;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Controllers
{
    /// <summary>
    /// UserProfileController.ResetPassword / ActivateAccount（匿名端點）單元測試：
    /// 只有有效的 ResetID 可以登入，請求帶入的 UID 不得影響登入對象。
    /// </summary>
    public class UserProfileControllerResetPasswordTests : IDisposable
    {
        private const int VictimUid = 1;
        private const int RequesterUid = 2;
        private static readonly Guid RequesterResetId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        private readonly TestApplicationDbContext _db = new($"ResetPassword_{Guid.NewGuid():N}");
        private readonly TestableUserProfileController _controller;

        public UserProfileControllerResetPasswordTests()
        {
            _db.UserProfile.Add(new UserProfile { UID = VictimUid, PID = "victim" });
            _db.UserProfile.Add(new UserProfile { UID = RequesterUid, PID = "requester" });
            _db.ResetUserPassword.Add(new ResetUserPassword { UID = RequesterUid, ResetID = RequesterResetId });
            _db.SaveChanges();
            _db.ChangeTracker.Clear();

            _controller = new TestableUserProfileController(new GenericDbContext<ApplicationDbContext>(_db));
        }

        public void Dispose()
        {
            _controller.Dispose();
            _db.Dispose();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UidWithoutResetId_IsRejected(bool activate)
            => AssertRejected(activate, new UserProfileViewModel { UID = VictimUid });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UidWithUnknownResetId_IsRejected(bool activate)
            => AssertRejected(activate, new UserProfileViewModel { UID = VictimUid, ResetID = Guid.NewGuid() });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ValidResetId_SignsInItsOwner(bool activate)
            => AssertSignedInAsRequester(activate, new UserProfileViewModel { ResetID = RequesterResetId });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ValidResetIdWithAnotherUid_StillSignsInItsOwner(bool activate)
            => AssertSignedInAsRequester(activate,
                new UserProfileViewModel { UID = VictimUid, ResetID = RequesterResetId });

        private ActionResult Invoke(bool activate, UserProfileViewModel viewModel)
            => activate ? _controller.ActivateAccount(viewModel) : _controller.ResetPassword(viewModel);

        private void AssertRejected(bool activate, UserProfileViewModel viewModel)
        {
            var view = Assert.IsType<ViewResult>(Invoke(activate, viewModel));

            Assert.Equal("~/Views/Shared/AlertMessage.cshtml", view.ViewName);
            Assert.Empty(_controller.SignedInPids);
        }

        private void AssertSignedInAsRequester(bool activate, UserProfileViewModel viewModel)
        {
            var view = Assert.IsType<ViewResult>(Invoke(activate, viewModel));

            Assert.Equal("EditMySelf", view.ViewName);
            Assert.Equal(RequesterUid, Assert.IsAssignableFrom<UserProfile>(view.Model).UID);
            Assert.Equal(RequesterUid, viewModel.UID);
            Assert.True(viewModel.WaitForCheck);
            Assert.Equal(new[] { "requester" }, _controller.SignedInPids);
        }

        /// <summary>注入測試用 DbContext，並以記錄取代實際登入（會連 SQL Server）。</summary>
        private sealed class TestableUserProfileController : UserProfileController
        {
            public List<string> SignedInPids { get; } = new();

            public TestableUserProfileController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            }

            protected override bool SignInVerifiedUser(string pid)
            {
                SignedInPids.Add(pid);
                return true;
            }
        }
    }
}
