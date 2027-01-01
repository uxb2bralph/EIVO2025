using System.Net;
using ModelCore.Security;

namespace WebHome.Test.Security
{
    /// <summary>登入失敗限制（預設門檻：帳號＋IP 5 次、帳號 20 次、IP 50 次）。</summary>
    public class LoginThrottleTests
    {
        private static int _nextIP;
        private readonly string _account = $"user-{Guid.NewGuid():N}";
        private readonly IPAddress _ip = NewIP();

        /// <summary>計數為行程共用，各測試使用不同帳號與 IP 互相隔離。</summary>
        private static IPAddress NewIP()
        {
            var n = Interlocked.Increment(ref _nextIP);
            return new IPAddress(new byte[] { 10, (byte)(n >> 16), (byte)(n >> 8), (byte)n });
        }

        private static bool Attempt(string account, IPAddress? ip, bool success = false, string scope = LoginThrottle.PasswordScope)
            => LoginThrottle.TryVerify(scope, account, ip, () => success ? "ok" : null, out _);

        private static int CountAllowed(int attempts, Func<int, bool> attempt)
            => Enumerable.Range(0, attempts).Count(attempt);

        [Fact]
        public void SameAccountAndIP_IsBlockedAfterFiveFailures_WithoutVerifying()
        {
            Assert.Equal(5, CountAllowed(8, _ => Attempt(_account, _ip)));

            bool verified = false;
            Assert.False(LoginThrottle.TryVerify(LoginThrottle.PasswordScope, _account, _ip,
                () => { verified = true; return "ok"; }, out var result));
            Assert.False(verified);
            Assert.Null(result);

            Assert.True(Attempt(_account, NewIP()));
            Assert.True(Attempt(_account + "x", _ip));
            Assert.True(Attempt(_account, _ip, scope: LoginThrottle.PinScope));
        }

        [Fact]
        public void SameAccount_FromManyIPs_IsBlockedAfterTwenty()
            => Assert.Equal(20, CountAllowed(25, _ => Attempt(_account, NewIP())));

        [Fact]
        public void SameIP_AcrossAccounts_IsBlockedAfterFifty()
            => Assert.Equal(50, CountAllowed(55, i => Attempt($"{_account}-{i}", _ip)));

        [Fact]
        public void IPv6_IsCountedByNetwork()
            => Assert.Equal(50, CountAllowed(55, i => Attempt($"{_account}-{i}", IPAddress.Parse($"2001:db8:1:2::{i + 1:x}"))));

        [Fact]
        public void AccountVariants_ShareTheSameCounter()
        {
            var variants = new[] { _account, _account.ToUpperInvariant(), $" {_account} ", _account.Replace('u', 'ｕ'), _account.Replace('s', 'Ｓ') };
            Assert.All(variants, v => Assert.True(Attempt(v, _ip)));
            Assert.False(Attempt(_account, _ip));
        }

        [Fact]
        public void Success_ClearsOwnFailures_ButNotAccountOrIPTotals()
        {
            // 每輪 4 次失敗後成功一次：帳號＋IP 會歸零，帳號總數仍累計到 20
            int failures = 0;
            for (int round = 0; round < 5; round++)
            {
                failures += CountAllowed(4, _ => Attempt(_account, _ip));
                Assert.Equal(round < 4, Attempt(_account, _ip, success: true) && failures < 20);
            }
            Assert.Equal(20, failures);
        }

        [Fact]
        public void SuccessfulLogins_AreNeverLimited()
            => Assert.Equal(100, CountAllowed(100, _ => Attempt(_account, _ip, success: true)));

        [Fact]
        public void VerifyException_IsNotCountedAsFailure()
        {
            for (int i = 0; i < 10; i++)
            {
                Assert.Throws<InvalidOperationException>(() => LoginThrottle.TryVerify<string>(
                    LoginThrottle.PasswordScope, _account, _ip, () => throw new InvalidOperationException(), out _));
            }
            Assert.True(Attempt(_account, _ip));
        }

        [Fact]
        public void ConcurrentAttempts_CannotExceedLimit()
        {
            int verified = 0;
            Parallel.For(0, 50, _ => LoginThrottle.TryVerify<string>(LoginThrottle.PasswordScope, _account, _ip,
                () => { Interlocked.Increment(ref verified); Thread.Sleep(20); return null; }, out string? _));
            Assert.Equal(5, verified);
        }

        /// <summary>進行中的登入不算失敗：同時送出多個正確密碼都須成功。</summary>
        [Fact]
        public async Task ConcurrentSuccesses_AreNotBlocked()
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Factory.StartNew(
                () => LoginThrottle.TryVerify(LoginThrottle.PasswordScope, _account, _ip,
                    () => { Thread.Sleep(20); return "ok"; }, out var result) && result == "ok",
                TaskCreationOptions.LongRunning)));
            Assert.All(results, Assert.True);
        }

        [Fact]
        public void Limiter_ResetsAfterWindow_AndZeroMeansUnlimited()
        {
            var clock = new ManualClock();
            var limiter = new AttemptLimiter(clock);
            var window = TimeSpan.FromMinutes(15);

            Assert.Equal(2, CountAllowed(4, _ => limiter.TryAcquire(window, ("k", 2))));
            clock.Now += window - TimeSpan.FromSeconds(1);
            Assert.False(limiter.TryAcquire(window, ("k", 2)));
            clock.Now += TimeSpan.FromSeconds(1);
            Assert.True(limiter.TryAcquire(window, ("k", 2)));
            Assert.Equal(100, CountAllowed(100, _ => limiter.TryAcquire(window, ("z", 0))));
        }

        private sealed class ManualClock : TimeProvider
        {
            public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
