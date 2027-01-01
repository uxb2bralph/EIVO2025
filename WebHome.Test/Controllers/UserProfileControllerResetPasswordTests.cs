using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.Models.ViewModel;
using ModelCore.Security;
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
        private static readonly Guid RequesterResetId = ResetLink.Create();

        private readonly string _databaseName = $"ResetPassword_{Guid.NewGuid():N}";
        private readonly TestApplicationDbContext _db;
        private readonly TestableUserProfileController _controller;

        public UserProfileControllerResetPasswordTests()
        {
            _db = new TestApplicationDbContext(_databaseName);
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ValidResetId_CanBeUsedOnlyOnce(bool activate)
        {
            AssertSignedInAsRequester(activate, new UserProfileViewModel { ResetID = RequesterResetId });
            _controller.SignedInPids.Clear();
            _db.ChangeTracker.Clear();

            Assert.Empty(_db.ResetUserPassword);
            AssertRejected(activate, new UserProfileViewModel { ResetID = RequesterResetId });
        }

        /// <summary>同時開啟同一連結：查詢後、作廢前已被其他請求使用者不得登入。</summary>
        [Fact]
        public void ResetIdConsumedByAnotherRequest_IsRejected()
        {
            _db.SavingChanges += (_, _) =>
            {
                using var other = new TestApplicationDbContext(_databaseName);
                other.ResetUserPassword.Remove(other.ResetUserPassword.Single());
                other.SaveChanges();
            };

            AssertRejected(false, new UserProfileViewModel { ResetID = RequesterResetId });
        }

        [Fact]
        public void ExpiredOrLegacyResetId_IsRejected()
        {
            var now = DateTimeOffset.UtcNow;
            Assert.False(ResetLink.IsExpired(ResetLink.Create(now.AddHours(-23))));

            foreach (var resetId in new[] { ResetLink.Create(now.AddHours(-25)), Guid.NewGuid() })
            {
                _db.ResetUserPassword.Single().ResetID = resetId;
                _db.SaveChanges();
                _db.ChangeTracker.Clear();
                AssertRejected(false, new UserProfileViewModel { ResetID = resetId });
            }
        }

        [Fact]
        public void CommitPassword_RevokesPendingResetId()
        {
            using var controller = new TestableAccountController(new GenericDbContext<ApplicationDbContext>(_db));
            controller.SignInAs(_db, RequesterUid);

            controller.CommitPassword(new UserProfileViewModel { Password = "Passw0rd", Password1 = "Passw0rd" });

            _db.ChangeTracker.Clear();
            Assert.True(_db.UserProfile.Single(u => u.UID == RequesterUid).VerifyPassword("Passw0rd", out _));
            Assert.Empty(_db.ResetUserPassword);
            // 舊憑證失效後為目前的使用者重新簽發
            Assert.Single(controller.SignedInPids);
        }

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

        private sealed class TestableAccountController : AccountController
        {
            public TestableAccountController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
            }

            public List<string> SignedInPids { get; } = new();

            protected override bool SignInVerifiedUser(string pid)
            {
                SignedInPids.Add(pid);
                return true;
            }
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
