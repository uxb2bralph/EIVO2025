using System.Net;
using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.Models.ViewModel;
using ModelCore.Security;
using WebHome.Controllers;
using WebHome.Helper;
using WebHome.Models.ViewModel;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Controllers
{
    /// <summary>登入與帳號信件端點的次數限制（預設：同帳號 3 封、同 IP 10 次）。</summary>
    public class AccountMailThrottleTests : IDisposable
    {
        private static int _nextUid = 700_000;
        private readonly int _uid = Interlocked.Add(ref _nextUid, 100);
        private readonly TestApplicationDbContext _db = new($"MailThrottle_{Guid.NewGuid():N}");
        private readonly GenericDbContext<ApplicationDbContext> _models;

        public AccountMailThrottleTests()
        {
            _models = new GenericDbContext<ApplicationDbContext>(_db);
            for (int i = 0; i < 20; i++)
            {
                _db.UserProfile.Add(new UserProfile
                {
                    UID = _uid + i,
                    PID = $"user{_uid + i}",
                    UserProfileStatus = new UserProfileStatus(),
                    UserProfileExtension = new UserProfileExtension { TwoFactorKey = "key" },
                });
            }
            _db.SaveChanges();
        }

        public void Dispose() => _db.Dispose();

        private IPAddress IP => new(new byte[] { 172, 16, (byte)(_uid >> 8), (byte)_uid });

        /// <summary>外部請求不得寄信、變更帳號，也不得占用該帳號的寄送額度。</summary>
        [Fact]
        public void ActivateUser_RejectsRequestsNotSignedBySystem()
        {
            using var controller = new TestableNotificationController(_models);
            var valid = ActivationMailToken.Create(_uid, true);
            string?[] tokens =
            [
                null, "", "x", ".", valid + "0", "9" + valid,
                ActivationMailToken.Create(_uid + 1, true),
                ActivationMailToken.Create(_uid, false),
                ActivationMailToken.Create(_uid, true, DateTimeOffset.UtcNow.AddMinutes(-1)),
            ];
            foreach (var token in tokens)
            {
                Assert.Equal("~/Views/Shared/AlertMessage.cshtml", Activate(token));
            }
            Assert.Empty(_db.ResetUserPassword);
            Assert.Null(_db.UserProfile.Single(u => u.UID == _uid).UserProfileStatus!.CurrentLevel);

            Assert.Equal("~/Views/Notification/ActivateUser.cshtml", Activate(valid));
            Assert.Single(_db.ResetUserPassword);

            string? Activate(string? token)
                => ((ViewResult)controller.ActivateUser(new UserProfileViewModel { UID = _uid, ResetPass = true }, token)).ViewName;
        }

        [Theory]
        [InlineData(false, 10)]
        [InlineData(true, 15)]
        public void NotifyTwoFactorSettings_LimitsAnonymousSourceOnly(bool authenticated, int expected)
        {
            using var controller = new TestableNotificationController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;
            if (authenticated)
            {
                controller.HttpContext.User = new(new System.Security.Claims.ClaimsIdentity("Test"));
            }

            var sent = Enumerable.Range(0, 15).Count(i => ((ViewResult)controller.NotifyTwoFactorSettings(
                new UserProfileViewModel { UID = _uid + i })).ViewName == "~/Views/Notification/NotifyTwoFactorSettings.cshtml");
            Assert.Equal(expected, sent);
        }

        [Fact]
        public void NotifyTwoFactorSettings_LimitsPerAccount()
        {
            using var controller = new TestableNotificationController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;
            var sent = Enumerable.Range(0, 5).Count(_ => ((ViewResult)controller.NotifyTwoFactorSettings(
                new UserProfileViewModel { UID = _uid })).ViewName == "~/Views/Notification/NotifyTwoFactorSettings.cshtml");
            Assert.Equal(3, sent);
        }

        [Fact]
        public void CommitToResetPass_LimitsPerAccountAndPerSource()
        {
            using var controller = new TestableAccountController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;

            // 同帳號 5 次只寄 3 封；其餘帳號至來源 10 次為止
            for (int i = 0; i < 15; i++)
            {
                controller.ModelState.Clear();
                controller.CommitToResetPass(new LoginViewModel { PID = $"user{(i < 5 ? _uid : _uid + i)}" });
            }

            Assert.Equal(3, controller.ResetMails.Count(uid => uid == _uid));
            Assert.Equal(5, controller.ResetMails.Count(uid => uid != _uid));
            Assert.Equal(LoginThrottle.MailBlockedMessage, controller.ModelState["PID"]!.Errors.Single().ErrorMessage);
        }

        /// <summary>帳號不存在、已寄出與已達寄送上限須回覆相同內容。</summary>
        [Fact]
        public void CommitToResetPass_DoesNotRevealWhetherAccountExists()
        {
            using var controller = new TestableAccountController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;
            var responses = new[] { "missing", $"user{_uid}", $"user{_uid}", $"user{_uid}", $"user{_uid}" }
                .Select(pid => (ViewResult)controller.CommitToResetPass(new LoginViewModel { PID = pid }))
                .Select(v => (v.ViewName, v.Model)).Distinct().ToList();

            Assert.Single(responses);
            Assert.NotNull(responses[0].Model);
            Assert.True(controller.ModelState.IsValid);
            Assert.Equal(3, controller.ResetMails.Count);
        }

        /// <summary>第二步只接受同一 Session 已通過密碼的帳號，忽略請求指定的帳號。</summary>
        [Theory]
        [InlineData(null, 0, false)]
        [InlineData(0, -1, false)]
        [InlineData(0, 60, true)]
        public void TwoFactorAuth_RequiresPendingPasswordLogin(int? pending, int expiresIn, bool reachesCodeCheck)
        {
            using var controller = new TestableAccountController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;
            if (pending.HasValue)
            {
                controller.HttpContext.Session.SetString("PendingTwoFactor",
                    $"{_uid + pending}|{DateTimeOffset.UtcNow.AddSeconds(expiresIn).ToUnixTimeSeconds()}");
            }
            var code = reachesCodeCheck ? "wrong"
                : new Google.Authenticator.TwoFactorAuthenticator().GetCurrentPIN(System.Text.Encoding.Default.GetBytes("key"));

            controller.TwoFactorAuth(new TwoFactorViewModel { UID = _uid + 1, CodeDigit = code });

            Assert.Equal(reachesCodeCheck ? TwoFactorLogin.InvalidCodeMessage : "驗證逾時，請重新輸入帳號密碼!!",
                controller.ModelState["CodeDigit"]!.Errors.Single().ErrorMessage);
        }

        /// <summary>已達上限時須在存取資料庫前就拒絕。</summary>
        [Fact]
        public void ProcessLogin_IsRejected_WhenOverLimit()
        {
            using var controller = new TestableAccountController(_models);
            controller.HttpContext.Connection.RemoteIpAddress = IP;
            for (int i = 0; i < 5; i++)
            {
                LoginThrottle.TryVerify<string>(LoginThrottle.PasswordScope, "throttled", IP, () => null, out _);
            }

            Assert.False(new LoginHandler(controller).ProcessLogin("throttled", "x", out var msg, out var member));
            Assert.Equal(LoginThrottle.BlockedMessage, msg);
            Assert.Null(member);
        }

        private sealed class TestableNotificationController : NotificationController
        {
            public TestableNotificationController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
            }
        }

        private sealed class TestableAccountController : AccountController
        {
            public List<int> ResetMails { get; } = new();

            public TestableAccountController(GenericDbContext<ApplicationDbContext> dbContext)
                : base(new ServiceCollection().BuildServiceProvider())
            {
                models = dbContext;
                this.UseTestHttpContext();
            }

            protected override void SendResetPassword(UserProfile item) => ResetMails.Add(item.UID);
        }
    }
}
