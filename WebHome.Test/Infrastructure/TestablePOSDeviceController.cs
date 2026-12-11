using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using WebHome.Controllers;

namespace WebHome.Test.Infrastructure
{
    /// <summary>
    /// 繞過 OnActionExecuting（會 new 出連 SQL Server 的 GenericDbContext），
    /// 直接注入測試用的 GenericDbContext。
    /// </summary>
    public class TestablePOSDeviceController : POSDeviceController
    {
        public TestablePOSDeviceController(GenericDbContext<ApplicationDbContext> dbContext)
            : base(new ServiceCollection().BuildServiceProvider())
        {
            models = dbContext;
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            };
        }

        public IHeaderDictionary RequestHeaders => ControllerContext.HttpContext.Request.Headers;
    }
}
