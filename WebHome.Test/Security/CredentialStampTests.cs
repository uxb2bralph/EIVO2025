using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Helper;
using ModelCore.Locale;
using WebHome.Controllers;
using WebHome.Controllers.Handler;
using WebHome.Helper;
using WebHome.Helper.Security.Authorization;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Security
{
    /// <summary>登入憑證在密碼變更、停用或逾期後失效；匿名請求不得開啟受限頁面。</summary>
    public class CredentialStampTests
    {
        private static UserProfile User(string hash = "P1$old") => new() { UID = 7, PID = "a|b", Password2 = hash };

        private static UserProfileWrapper? Resolve(string cookie, UserProfile current)
            => LoginExtension.ResolveUserIDCookie(cookie, pid => pid == current.PID ? new UserProfileWrapper(current) : null);

        [Fact]
        public void UserIDCookie_IsRevoked()
        {
            var cookie = LoginExtension.CreateUserIDCookie(User(), DateTimeOffset.UtcNow.AddDays(1));
            Assert.NotNull(Resolve(cookie, User()));

            Assert.Null(Resolve(cookie, User("P1$new")));
            var disabled = User();
            disabled.LevelID = (int)Naming.MemberStatusDefinition.Mark_To_Delete;
            Assert.Null(Resolve(cookie, disabled));
            Assert.Null(Resolve(LoginExtension.CreateUserIDCookie(User(), DateTimeOffset.UtcNow.AddMinutes(-1)), User()));

            // 舊格式只有帳號；延長期限時戳記不符
            Assert.Null(Resolve("a|b".EncryptData(), User()));
            var parts = cookie.DecryptData().Split('|');
            parts[^2] = $"{long.Parse(parts[^2]) + 1000}";
            Assert.Null(Resolve(string.Join('|', parts).EncryptData(), User()));
        }

        /// <summary>只持有 Session Cookie 而沒有登入 Cookie 時，不可沿用快取的登入者。</summary>
        [Fact]
        public void CachedProfile_RequiresLoginCookie()
        {
            using var db = new TestApplicationDbContext($"Stamp_{Guid.NewGuid():N}");
            AccountTestData.Seed(db);
            using var controller = new _TestController(new ServiceCollection().BuildServiceProvider());
            controller.UseTestHttpContext();
            controller.SignInAs(db, AccountTestData.ManagerA);
            Assert.Equal("user11", controller.HttpContext.GetUser()!.Entity.PID);

            controller.HttpContext.User = new();
            Assert.Null(controller.HttpContext.GetUser());
        }

        /// <summary>未設定代理時只信任本機，外部帶入的 X-Forwarded-For 不採用。</summary>
        [Theory]
        [InlineData("203.0.113.5", "203.0.113.5")]
        [InlineData("127.0.0.1", "198.51.100.9")]
        public async Task ForwardedFor_IsTrustedFromLocalProxyOnly(string connection, string expected)
        {
            var services = new ServiceCollection().AddLogging();
            new Startup(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).ConfigureServices(services);
            using var provider = services.BuildServiceProvider();
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(connection);
            context.Request.Headers["X-Forwarded-For"] = "198.51.100.9";

            await new Microsoft.AspNetCore.HttpOverrides.ForwardedHeadersMiddleware(_ => Task.CompletedTask,
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
                provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>>()).Invoke(context);

            Assert.Equal(expected, context.Connection.RemoteIpAddress!.ToString());
        }

        [Fact]
        public void TestController_RequiresAdmin_AndUnknownActionStaysInOwnFolder()
        {
            Assert.NotEmpty(typeof(_TestController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), true));
            Assert.Empty(typeof(_TestController).GetMethod("HandleUnknownAction")!.GetCustomAttributes(typeof(AllowAnonymousAttribute), true));

            using var controller = new AccountController(new ServiceCollection().BuildServiceProvider());
            foreach (var name in new[] { "../_Test/TestSmtp", @"..\_Test\TestSmtp", @"Module\x", "", null })
            {
                Assert.IsType<NotFoundResult>(controller.HandleUnknownAction(name!, null!));
            }
        }
    }
}
