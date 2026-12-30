using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelCore.DataEntity;
using ModelCore.DTOs;
using ModelCore.Locale;
using ModelCore.Security;
using TaskCenter.Core.Controllers;
using TaskCenter.Core.DTOs;
using TaskCenter.Core.Handlers;
using TaskCenter.Core.Interfaces;
using WebHome.Test.Infrastructure;

namespace TaskCenter.Test.Controllers
{
    public class AuthControllerThrottleTests
    {
        [Fact]
        public async Task Login_Returns429_AfterFiveFailures()
        {
            using var db = new TestApplicationDbContext($"Auth_{Guid.NewGuid():N}");
            var services = new ServiceCollection().AddSingleton<ApplicationDbContext>(db).BuildServiceProvider();
            var controller = new AuthController(new ElementaryService(db), services, NullLoggerFactory.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");

            for (int i = 0; i < 7; i++)
            {
                var result = Assert.IsAssignableFrom<ObjectResult>(
                    await controller.Login(new LoginDto { Id = "missing", Password = "wrong" }));

                Assert.Equal(i < 5 ? 401 : 429, result.StatusCode);
                if (i >= 5)
                {
                    Assert.Equal(LoginThrottle.BlockedMessage, Assert.IsType<BaseResponseDto>(result.Value).Message);
                }
            }
        }

        [Fact]
        public async Task DisabledAccount_CannotLoginOrRefreshToken()
        {
            using var db = new TestApplicationDbContext($"Auth_{Guid.NewGuid():N}");
            var user = new UserProfile { UID = 1, PID = "disabled-test", Password2 = PasswordSecurity.Hash("Passw0rd") };
            db.UserProfile.Add(user);
            db.SaveChanges();

            var services = new ServiceCollection().AddLogging();
            services.AddAuthentication().AddCookie();
            var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
            var handler = new LoginHandler(new ElementaryService(db));
            var login = new LoginDto { Id = user.PID, Password = "Passw0rd" };

            var active = await handler.AuthenticateAsync(login, context);
            Assert.NotNull(active);
            Assert.NotNull(await handler.RefreshTokenAsync(active.RefreshToken!, context));

            user.LevelID = (int)Naming.MemberStatusDefinition.Mark_To_Delete;
            db.SaveChanges();

            Assert.Null(await handler.AuthenticateAsync(login, context));
            Assert.Null(await handler.AuthenticateAsync(user.PID, context));
            Assert.Null(await handler.RefreshTokenAsync(active.RefreshToken!, context));
        }

        private sealed class ElementaryService(ApplicationDbContext db) : IElementaryService, IUnitOfWork
        {
            public IUnitOfWork UnitOfWork => this;
            public ILogger<IElementaryService> Logger => NullLogger<IElementaryService>.Instance;
            public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
            public ApplicationDbContext Context => db;
            public Task<int> SaveChangesAsync() => throw new NotSupportedException();
            public Task BeginTransactionAsync() => throw new NotSupportedException();
            public Task CommitTransactionAsync() => throw new NotSupportedException();
            public Task RollbackTransactionAsync() => throw new NotSupportedException();
            public void Dispose() { }
        }
    }
}
