using System.Text.Json;
using ModelCore.DataEntity;
using ModelCore.DTOs;

namespace TaskCenter.Test.DTOs
{
    public class UserProfileDtoTests
    {
        /// <summary>登入回應內含此 DTO，不得帶出任何密碼資料。</summary>
        [Fact]
        public void ToDto_NeverExposesPassword()
        {
            var json = JsonSerializer.Serialize(new UserProfile
            {
                PID = "user",
                Password = "secret-1",
                Password2 = "secret-2",
            }.ToDto());

            Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", json);
        }
    }
}
