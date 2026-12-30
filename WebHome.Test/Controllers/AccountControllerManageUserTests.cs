using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using ModelCore.Security;
using System.Reflection;
using WebHome.Controllers;
using WebHome.Test.Infrastructure;
using static WebHome.Test.Infrastructure.AccountTestData;

namespace WebHome.Test.Controllers
{
    /// <summary>AccountController 帳號列動作的授權測試：只能操作有權管理的帳號。</summary>
    public class AccountControllerManageUserTests : IDisposable
    {
        private readonly TestApplicationDbContext _db = new($"ManageUser_{Guid.NewGuid():N}");
        private readonly TestableAccountController _controller;

        public AccountControllerManageUserTests()
        {
            Seed(_db);
            _controller = new TestableAccountController(new GenericDbContext<ApplicationDbContext>(_db));
        }

        public void Dispose()
        {
            _controller.Dispose();
            _db.Dispose();
        }

        [Theory]
        [InlineData(Admin, ManagerB, true)]
        [InlineData(ManagerA, StaffA, true)]
        [InlineData(AgentG, StaffA, true)]
        [InlineData(ManagerA, ManagerB, false)]
        [InlineData(ManagerA, SharedAB, false)]
        [InlineData(ManagerA, NoRole, false)]
        [InlineData(ManagerA, SysInA, false)]
        [InlineData(StaffA, ManagerA, false)]
        [InlineData(StaffA, StaffA, false)]
        public void RowActions_RequireManagedAccount(int user, int target, bool allowed)
        {
            _controller.SignInAs(_db, user);

            Assert.Equal(allowed, ((ViewResult)_controller.DataItem(target)).Model is UserProfile);

            _controller.Deactivate(target);
            Assert.Equal(allowed ? (int)Naming.MemberStatusDefinition.Mark_To_Delete : null, SavedLevel(target));

            _controller.Activate(target);
            Assert.Equal(allowed ? (int)Naming.MemberStatusDefinition.Checked : null, SavedLevel(target));

            _controller.SendConfirmation(target);
            Assert.Equal(allowed ? new[] { target } : Array.Empty<int>(), _controller.Notified);

            _controller.DeleteItem(target);
            Assert.Equal(!allowed, _db.UserProfile.Any(u => u.UID == target));
        }

        /// <summary>超過次數時須告知使用者，不可顯示已送出。</summary>
        [Fact]
        public void SendConfirmation_TellsUser_WhenOverLimit()
        {
            const int target = 990_001; // 次數為靜態計數，使用其他測試不會用到的帳號
            _db.UserProfile.Add(new UserProfile { UID = target, PID = "mail-limit" });
            _db.SaveChanges();
            _controller.SignInAs(_db, Admin);

            var messages = Enumerable.Range(0, 4)
                .Select(_ => ((ViewResult)_controller.SendConfirmation(target)).Model as string).ToArray();

            Assert.Equal(["確認信已送出!!", "確認信已送出!!", "確認信已送出!!", LoginThrottle.MailBlockedMessage], messages);
            Assert.Equal(3, _controller.Notified.Count);
        }

        [Theory]
        [InlineData(nameof(AccountController.DataItem))]
        [InlineData(nameof(AccountController.Activate))]
        [InlineData(nameof(AccountController.Deactivate))]
        [InlineData(nameof(AccountController.SendConfirmation))]
        [InlineData(nameof(AccountController.DeleteItem))]
        public void RowActions_RequireLogin(string action)
            => Assert.NotNull(typeof(AccountController).GetMethod(action)!.GetCustomAttribute<AuthorizeAttribute>());

        [Theory]
        [InlineData(ManagerA, CompanyA, new[] { ManagerA, StaffA, SharedAB, SysInA })]
        [InlineData(ManagerA, null, new[] { ManagerA, StaffA, SharedAB, SysInA })]
        [InlineData(AgentG, CompanyG, new[] { AgentG })]
        [InlineData(AgentG, CompanyA, new[] { ManagerA, StaffA, SharedAB, SysInA })]
        [InlineData(Admin, CompanyB, new[] { ManagerB, SharedAB })]
        [InlineData(Admin, null, new[] { Admin, ManagerA, StaffA, ManagerB, AgentG, SharedAB, NoRole, SysInA })]
        [InlineData(ManagerA, CompanyB, null)]
        [InlineData(ManagerA, CompanySys, null)]
        [InlineData(ManagerA, 999, null)]
        [InlineData(AgentG, CompanyB, null)]
        [InlineData(StaffA, CompanyA, null)]
        public void Inquire_IsLimitedToManagedCompanies(int user, int? sellerId, int[]? expected)
        {
            _controller.SignInAs(_db, user);

            var view = Assert.IsType<ViewResult>(_controller.Inquire(new UserAccountQueryViewModel { SellerID = sellerId }));

            if (expected == null)
            {
                Assert.Equal("~/Views/Shared/AlertMessage.cshtml", view.ViewName);
                Assert.IsType<string>(view.Model);
            }
            else
            {
                var items = Assert.IsAssignableFrom<IQueryable<UserProfile>>(view.Model);
                Assert.Equal(expected, items.Select(u => u.UID).OrderBy(uid => uid).ToArray());
            }
        }

        private int? SavedLevel(int uid)
            => _db.UserProfile.Where(u => u.UID == uid).Select(u => u.LevelID).Single();

        /// <summary>注入測試用 DbContext；確認信改為記錄，不實際寄送。</summary>
        private sealed class TestableAccountController : AccountController
        {
            public List<int> Notified { get; } = new();

            public TestableAccountController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
            }

            protected override void SendActivation(UserProfile item) => Notified.Add(item.UID);
        }
    }
}
