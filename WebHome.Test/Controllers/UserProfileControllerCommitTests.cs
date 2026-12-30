using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Helper;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using WebHome.Controllers;
using WebHome.Helper;
using WebHome.Test.Infrastructure;
using static WebHome.Test.Infrastructure.AccountTestData;

namespace WebHome.Test.Controllers
{
    /// <summary>
    /// UserProfileController.Commit 授權測試：只能維護自己或有權管理的帳號。
    /// </summary>
    public class UserProfileControllerCommitTests : IDisposable
    {
        private readonly TestApplicationDbContext _db = new($"CommitUser_{Guid.NewGuid():N}");
        private TestableUserProfileController? _controller;

        public UserProfileControllerCommitTests()
        {
            AccountTestData.Seed(_db);
        }

        public void Dispose()
        {
            _controller?.Dispose();
            _db.Dispose();
        }

        [Theory]
        // 修改其他帳號
        [InlineData(ManagerA, StaffA, CompanyA, true)]
        [InlineData(ManagerA, ManagerB, CompanyA, false)]
        [InlineData(ManagerA, Admin, CompanyA, false)]
        [InlineData(ManagerA, SharedAB, CompanyA, false)]
        [InlineData(ManagerA, NoRole, CompanyA, false)]
        [InlineData(ManagerA, SysInA, CompanyA, false)]
        [InlineData(StaffA, ManagerA, CompanyA, false)]
        // 代理可管理其代理的營業人
        [InlineData(AgentG, StaffA, CompanyA, true)]
        [InlineData(AgentG, ManagerB, CompanyG, false)]
        // 不可把帳號（含自己）移到管理範圍外的營業人
        [InlineData(ManagerA, StaffA, CompanyB, false)]
        [InlineData(ManagerA, ManagerA, CompanyA, true)]
        [InlineData(ManagerA, ManagerA, CompanyB, false)]
        // 非管理者不可變更自己的角色
        [InlineData(StaffA, StaffA, CompanyA, false)]
        // 新增
        [InlineData(ManagerA, null, CompanyA, true)]
        [InlineData(ManagerA, null, CompanyB, false)]
        [InlineData(StaffA, null, CompanyA, false)]
        // 指定不存在的帳號不可退化成新增
        [InlineData(ManagerA, Missing, CompanyA, false)]
        [InlineData(Admin, Missing, CompanyA, false)]
        // 系統管理員
        [InlineData(Admin, ManagerB, CompanyB, true)]
        [InlineData(Admin, null, CompanyB, true)]
        public void AccountMaintenance(int user, int? target, int sellerId, bool allowed)
            => AssertCommit(user, allowed, new UserProfileViewModel { UID = target, SellerID = sellerId });

        [Theory]
        [InlineData(StaffA, StaffA, true)]
        [InlineData(NoRole, NoRole, true)]
        [InlineData(StaffA, ManagerA, false)]
        [InlineData(ManagerA, ManagerB, false)]
        [InlineData(StaffA, null, false)]
        public void SelfEditFlags_OnlyAllowOwnAccount(int user, int? target, bool allowed)
        {
            AssertCommit(user, allowed, new UserProfileViewModel { UID = target, EditMySelf = true });
            AssertCommit(user, allowed, new UserProfileViewModel { UID = target, WaitForCheck = true });
        }

        [Fact]
        public void KeyId_IsNotAuthorization_AndOverridesUid()
        {
            AssertCommit(ManagerA, false, new UserProfileViewModel
            {
                UID = ManagerA,
                KeyID = ManagerB.EncryptKey(),
                EditMySelf = true,
            });
        }

        [Theory]
        [InlineData(StaffA, StaffA, true)]
        [InlineData(ManagerA, StaffA, true)]
        [InlineData(ManagerA, null, true)]
        [InlineData(AgentG, StaffA, true)]
        [InlineData(Admin, ManagerB, true)]
        [InlineData(StaffA, ManagerA, false)]
        [InlineData(StaffA, null, false)]
        [InlineData(ManagerA, ManagerB, false)]
        [InlineData(ManagerA, SharedAB, false)]
        [InlineData(ManagerA, Missing, false)]
        public void EditItem_OnlyShowsEditableAccounts(int user, int? target, bool allowed)
        {
            _controller = new TestableUserProfileController(new GenericDbContext<ApplicationDbContext>(_db));
            _controller.SignInAs(_db, user);
            var viewModel = new UserProfileViewModel { UID = target };

            var view = Assert.IsType<ViewResult>(_controller.EditItem(viewModel));

            Assert.Equal(allowed ? "~/Views/UserProfile/EditUserProfile.cshtml" : "~/Views/Shared/AlertMessage.cshtml", view.ViewName);
            Assert.Equal(allowed && target.HasValue ? $"user{target}" : null, viewModel.PID);
            Assert.Equal(allowed && target.HasValue, viewModel.KeyID != null);
        }

        private void AssertCommit(int user, bool allowed, UserProfileViewModel viewModel)
        {
            _controller = new TestableUserProfileController(new GenericDbContext<ApplicationDbContext>(_db));
            _controller.SignInAs(_db, user);

            var view = Assert.IsType<ViewResult>(_controller.Commit(viewModel));

            Assert.Equal(allowed ? 1 : 0, _controller.SaveCount);
            if (!allowed)
            {
                Assert.Equal("~/Views/Shared/AlertMessage.cshtml", view.ViewName);
                Assert.Equal("無權維護此帳號!!", view.Model);
            }
        }

        /// <summary>注入測試用 DbContext 與 Session；寫入（含原生 SQL）改為計數。</summary>
        private sealed class TestableUserProfileController : UserProfileController
        {
            public int SaveCount { get; private set; }

            public TestableUserProfileController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
            }

            protected override UserProfile? SaveUserProfile(UserProfileViewModel viewModel, UserProfileWrapper profile)
            {
                SaveCount++;
                return new UserProfile { PID = "saved" };
            }
        }
    }
}
