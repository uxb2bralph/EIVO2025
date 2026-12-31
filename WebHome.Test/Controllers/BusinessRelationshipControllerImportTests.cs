using System.Reflection;
using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.Models.ViewModel;
using WebHome.Controllers;
using WebHome.Helper.Security.Authorization;
using WebHome.Test.Infrastructure;
using static WebHome.Test.Infrastructure.AccountTestData;

namespace WebHome.Test.Controllers
{
    /// <summary>匯入相對營業人：限系統管理員與營業人，且主營業人須在管理範圍內。</summary>
    public class BusinessRelationshipControllerImportTests
    {
        private const string Denied = "無權維護此主營業人!!";

        [Theory]
        [InlineData(ManagerA, CompanyA, false)]
        [InlineData(AgentG, CompanyA, false)]
        [InlineData(Admin, CompanyB, false)]
        [InlineData(ManagerA, CompanyB, true)]
        [InlineData(StaffA, CompanyA, true)]
        public void Import_RequiresManagedMaster(int user, int master, bool denied)
        {
            using var db = new TestApplicationDbContext($"Import_{Guid.NewGuid():N}");
            Seed(db);
            using var controller = new TestableController(new GenericDbContext<ApplicationDbContext>(db));
            controller.SignInAs(db, user);

            foreach (var import in new Action<BusinessRelationshipViewModel>[]
                { m => controller.ImportCsv(m), m => controller.ImportXml(m), m => controller.ImportBusinessCsv(m) })
            {
                controller.ModelState.Clear();
                import(new BusinessRelationshipViewModel { CompanyID = master, BusinessType = 1 });

                // 未附檔案：通過權限檢查者停在檔案檢查
                var error = controller.ModelState.Values.SelectMany(v => v.Errors).Single().ErrorMessage;
                Assert.Equal(denied ? Denied : "請匯入檔案!!", error);
            }
        }

        [Theory]
        [InlineData(nameof(BusinessRelationshipController.ImportCsv))]
        [InlineData(nameof(BusinessRelationshipController.ImportXml))]
        [InlineData(nameof(BusinessRelationshipController.ImportBusinessCsv))]
        [InlineData(nameof(BusinessRelationshipController.CommitImport))]
        [InlineData(nameof(BusinessRelationshipController.CommitImportXml))]
        [InlineData(nameof(BusinessRelationshipController.CommitImportBusinessCsv))]
        public void Import_RequiresRole(string action)
            => Assert.NotNull(typeof(BusinessRelationshipController).GetMethod(action)!.GetCustomAttribute<RoleAuthorizeAttribute>());

        private sealed class TestableController : BusinessRelationshipController
        {
            public TestableController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
                Request.Form = new FormCollection(null);
            }
        }
    }
}
