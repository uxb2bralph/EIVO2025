using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelCore.DataEntity;
using ModelCore.DTOs;
using ModelCore.Helper;
using ModelCore.Locale;
using ModelCore.Notification;
using TaskCenter.Core.Controllers;
using TaskCenter.Core.DTOs;
using WebHome.Test.Infrastructure;
using static WebHome.Test.Infrastructure.AccountTestData;

namespace TaskCenter.Test.Controllers
{
    /// <summary>UserAccountController 授權測試：規則須與 WebHome 一致。</summary>
    public class UserAccountControllerTests : IDisposable
    {
        private readonly TestApplicationDbContext _db = new($"UserAccount_{Guid.NewGuid():N}");
        private readonly List<int> _notified = new();

        public UserAccountControllerTests()
        {
            Seed(_db);
            // 以記錄取代實際寄信
            PortalNotification.NotifyToActivate = u => _notified.Add(u.UID);
        }

        public void Dispose()
        {
            PortalNotification.NotifyToActivate = null;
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
            var controller = CreateController(user);
            var keyId = target.EncryptKey();
            var expected = allowed ? 200 : 403;

            Assert.Equal(expected, Status(controller.EditItem(keyId)));

            Assert.Equal(expected, Status(controller.Deactivate(keyId)));
            Assert.Equal(allowed ? (int)Naming.MemberStatusDefinition.Mark_To_Delete : null, SavedLevel(target));

            Assert.Equal(expected, Status(controller.Activate(keyId)));
            Assert.Equal(allowed ? (int)Naming.MemberStatusDefinition.Checked : null, SavedLevel(target));

            Assert.Equal(expected, Status(controller.SendConfirmation(keyId)));
            Assert.Equal(allowed ? new[] { target } : Array.Empty<int>(), _notified);

            Assert.Equal(expected, Status(controller.DeleteItem(keyId)));
            Assert.Equal(!allowed, _db.UserProfile.Any(u => u.UID == target));
        }

        /// <summary>刻意不填帳號：通過授權者會停在欄位驗證（400），不會執行 InMemory 不支援的原生 SQL。</summary>
        [Theory]
        [InlineData(ManagerA, StaffA, CompanyA, 400)]
        [InlineData(ManagerA, ManagerA, CompanyA, 400)]
        [InlineData(ManagerA, null, CompanyA, 400)]
        [InlineData(AgentG, StaffA, CompanyA, 400)]
        [InlineData(Admin, ManagerB, CompanyB, 400)]
        [InlineData(ManagerA, ManagerB, CompanyA, 403)]
        [InlineData(ManagerA, Admin, CompanyA, 403)]
        [InlineData(ManagerA, SharedAB, CompanyA, 403)]
        [InlineData(ManagerA, StaffA, CompanyB, 403)]
        [InlineData(ManagerA, null, CompanyB, 403)]
        [InlineData(StaffA, ManagerA, CompanyA, 403)]
        [InlineData(StaffA, null, CompanyA, 403)]
        [InlineData(ManagerA, Missing, CompanyA, 404)]
        public void Commit_RequiresManagedAccountAndCompany(int user, int? target, int companyId, int expected)
        {
            var result = CreateController(user).Commit(new UserAccountEditDto
            {
                KeyId = target?.EncryptKey(),
                OrgKeyId = companyId.EncryptKey(),
                RoleId = (int)Naming.RoleID.ROLE_SELLER,
            });

            Assert.Equal(expected, Status(result));
        }

        [Theory]
        [InlineData(ManagerA, Naming.RoleID.ROLE_SYS, false)]
        [InlineData(ManagerA, Naming.RoleID.ROLE_BUYER, false)]
        [InlineData(ManagerA, Naming.RoleID.ROLE_SELLER, true)]
        [InlineData(ManagerA, Naming.RoleID.資料稽核員, true)]
        [InlineData(Admin, Naming.RoleID.ROLE_SYS, true)]
        public void Commit_OnlyAdminCanAssignPrivilegedRole(int user, Naming.RoleID role, bool allowed)
        {
            var result = CreateController(user).Commit(new UserAccountEditDto
            {
                KeyId = user.EncryptKey(),
                OrgKeyId = (user == Admin ? CompanySys : CompanyA).EncryptKey(),
                RoleId = (int)role,
            });

            var response = Assert.IsType<BaseResponseDto>(Assert.IsType<BadRequestObjectResult>(result).Value);
            Assert.Equal(!allowed, response.Errors!.Contains("請選擇身份設定!!"));
        }

        /// <summary>未注入查詢服務：通過授權者會停在查詢（500）。</summary>
        [Theory]
        [InlineData(StaffA, 403)]
        [InlineData(ManagerA, 500)]
        [InlineData(Admin, 500)]
        public async Task GetList_RequiresAccountManager(int user, int expected)
            => Assert.Equal(expected, Status(await CreateController(user).GetList(
                new UserAccountQueryDto { OrgKeyId = CompanyA.EncryptKey() })));

        private UserAccountController CreateController(int user)
        {
            var role = _db.Set<UserRole>().Where(r => r.UID == user)
                .Select(r => new { r.RoleID, r.OrganizationCategory.CompanyID, r.OrganizationCategory.CategoryID }).First();
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, $"{user}"),
                new Claim("roleId", $"{role.RoleID}"),
                new Claim("companyId", $"{role.CompanyID}"),
                new Claim("categoryId", $"{role.CategoryID}"),
            }, "Test");

            var services = new ServiceCollection().AddSingleton<ApplicationDbContext>(_db).BuildServiceProvider();
            return new UserAccountController(null!, services, NullLoggerFactory.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
                },
            };
        }

        private static int? Status(IActionResult result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode;

        private int? SavedLevel(int uid)
            => _db.UserProfile.Where(u => u.UID == uid).Select(u => u.LevelID).Single();
    }
}
