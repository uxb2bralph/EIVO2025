using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using WebHome.Helper;

namespace WebHome.Test.Infrastructure
{
    /// <summary>提供 HttpContext.GetUser() 與 View() 所需的 Session、快取與 TempData。</summary>
    public static class TestHttpContextExtensions
    {
        public static void UseTestHttpContext(this Controller controller)
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    RequestServices = new ServiceCollection().AddMemoryCache().BuildServiceProvider(),
                    Session = new TestSession(),
                },
            };
            controller.TempData = new TempDataDictionary(controller.HttpContext, new NullTempDataProvider());
        }

        public static void SignInAs(this Controller controller, ApplicationDbContext db, int uid)
        {
            var profile = new UserProfileWrapper(db.UserProfile.Single(u => u.UID == uid));
            profile.DetermineUserRole();
            controller.HttpContext.SetCacheValue("userProfile", profile);
            // Session 快取只在與登入 Cookie 為同一帳號時有效
            controller.HttpContext.User = new(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim("Name", profile.Entity.PID)], "Test"));
        }

        private sealed class NullTempDataProvider : ITempDataProvider
        {
            public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
            public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
        }

        private sealed class TestSession : ISession
        {
            private readonly Dictionary<string, byte[]> _values = new();
            public bool IsAvailable => true;
            public string Id { get; } = Guid.NewGuid().ToString("N");
            public IEnumerable<string> Keys => _values.Keys;
            public void Clear() => _values.Clear();
            public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public void Remove(string key) => _values.Remove(key);
            public void Set(string key, byte[] value) => _values[key] = value;
            public bool TryGetValue(string key, out byte[] value) => _values.TryGetValue(key, out value!);
        }
    }
}
