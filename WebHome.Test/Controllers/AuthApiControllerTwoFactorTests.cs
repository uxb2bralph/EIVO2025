using System.Net;
using System.Text;
using Google.Authenticator;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Security;
using WebHome.Controllers;
using WebHome.Helper;
using WebHome.Properties;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Controllers
{
    /// <summary>啟用兩步驟驗證時，密碼登入的共用流程須檢查驗證碼。</summary>
    public class AuthApiControllerTwoFactorTests : IDisposable
    {
        private const string Key = "two-factor-key";
        private readonly bool _original = AppSettings.Default.UseGoogleAuthenticator;

        public void Dispose() => AppSettings.Default.UseGoogleAuthenticator = _original;

        private static string CurrentPin => new TwoFactorAuthenticator().GetCurrentPIN(Encoding.Default.GetBytes(Key));

        [Theory]
        [InlineData(false, null, Key, true)]
        [InlineData(true, "valid", Key, true)]
        [InlineData(true, null, Key, false)]
        [InlineData(true, " ", Key, false)]
        [InlineData(true, "wrong", Key, false)]
        [InlineData(true, "valid", null, false)]
        public void PasswordLogin_RequiresCode_WhenEnabled(bool enabled, string? code, string? key, bool expected)
        {
            AppSettings.Default.UseGoogleAuthenticator = enabled;
            var auth = new RecordingAuthentication();
            using var controller = new AuthApiController(new ServiceCollection().BuildServiceProvider());
            controller.UseTestHttpContext();
            controller.HttpContext.RequestServices = new ServiceCollection().AddMemoryCache()
                .AddSingleton<IAuthenticationService>(auth).BuildServiceProvider();
            controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.77");
            var handler = new TestLoginHandler(controller, key);

            handler.ProcessLogin(handler.PID, "x", out var msg, out var member, code == "valid" ? CurrentPin : code);

            Assert.Equal(expected, auth.SignedIn);
            Assert.Equal(!expected, handler.TwoFactorRequired);
            Assert.Equal(expected, member != null);
            if (!expected)
            {
                Assert.Equal(string.IsNullOrWhiteSpace(code) ? TwoFactorLogin.CodeRequiredMessage : TwoFactorLogin.InvalidCodeMessage, msg);
            }
        }

        private sealed class TestLoginHandler(ControllerBase controller, string? key) : LoginHandler(controller)
        {
            public string PID { get; } = $"2fa-{Guid.NewGuid():N}";

            protected override UserProfileWrapper? VerifyPassword(string pid, string password, out string? twoFactorKey)
            {
                twoFactorKey = key;
                return new UserProfileWrapper(new UserProfile { UID = 1, PID = PID, UserProfileStatus = new UserProfileStatus() });
            }
        }

        private sealed class RecordingAuthentication : IAuthenticationService
        {
            public bool SignedIn { get; private set; }
            public Task SignInAsync(HttpContext context, string? scheme, System.Security.Claims.ClaimsPrincipal principal, AuthenticationProperties? properties)
            {
                SignedIn = true;
                return Task.CompletedTask;
            }
            public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => throw new NotSupportedException();
            public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
            public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
            public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        }
    }
}
