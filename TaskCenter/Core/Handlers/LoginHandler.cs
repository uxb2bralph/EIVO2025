using CommonLib.Core.DataWork;
using CommonLib.Utility;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using ModelCore.DataEntity;
using ModelCore.DTOs;
using ModelCore.Locale;
using ModelCore.Security;
using ModelCore.Security.MembershipManagement;
using System.Data.Entity;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using TaskCenter.Core.DTOs;
using TaskCenter.Core.Interfaces;
using TaskCenter.Properties;

namespace TaskCenter.Core.Handlers
{
    /// <summary>登入失敗次數已達上限，未進行驗證。</summary>
    public sealed class LoginThrottledException() : Exception(LoginThrottle.BlockedMessage);

    /// <summary>帳號密碼正確，但兩步驟驗證碼未提供或未通過。</summary>
    public sealed class TwoFactorRequiredException(string message) : Exception(message);

    public class LoginHandler
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IElementaryService _elementaryService;
        private readonly ILogger<LoginHandler> _logger;
        /// <inheritdoc />
        public LoginHandler(
            IElementaryService elementaryService)
        {
            _elementaryService = elementaryService;
            _unitOfWork = _elementaryService.UnitOfWork;
            _logger = _elementaryService.LoggerFactory.CreateLogger<LoginHandler>();
        }

        /// <inheritdoc />
        public async Task<LoginResultDto?> AuthenticateAsync(LoginDto loginDto, HttpContext context)
        {
            try
            {
                _logger.LogInformation("Login attempt - Id: {Id}", loginDto.Id);

                UserProfileManager manager = new UserProfileManager(new GenericDbContext<ApplicationDbContext>(_unitOfWork.Context));
                if (!LoginThrottle.TryVerify(LoginThrottle.PasswordScope, loginDto.Id, context.Connection.RemoteIpAddress,
                    () => UserProfileFactory.CreateInstance(manager, loginDto.Id ?? "", loginDto.Password ?? ""), out var user))
                {
                    _logger.LogWarning("Login throttled - Id: {Id}, IP: {ClientIP}", loginDto.Id, context.Connection.RemoteIpAddress);
                    throw new LoginThrottledException();
                }

                if (user == null)
                {
                    _logger.LogWarning("Authentication failed for user: {Id} - User not found or password mismatch", loginDto.Id);
                    return null;
                }

                if (AppSettings.Default.UseGoogleAuthenticator)
                {
                    var error = TwoFactorLogin.Verify(user.Entity.PID, user.Entity.UserProfileExtension?.TwoFactorKey,
                        loginDto.CodeDigit, context.Connection.RemoteIpAddress);
                    if (error != null)
                    {
                        _logger.LogWarning("Two-factor verification not passed - Id: {Id}, IP: {ClientIP}", loginDto.Id, context.Connection.RemoteIpAddress);
                        throw new TwoFactorRequiredException(error);
                    }
                }

                var currentUrl = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}";

                // TODO: Create AutoMapper instance and map UserProfile to UserProfileDto
                //var userDto = _mapper.Map<UserProfileDto>(user);

                return await SignIn(context, user.Entity);
            }
            catch (Exception ex) when (ex is not (LoginThrottledException or TwoFactorRequiredException))
            {
                _logger.LogError(ex, "Error during authentication for user: {Id}", loginDto.Id);
                throw;
            }
        }

        /// <inheritdoc />
        public async Task<LoginResultDto?> AuthenticateAsync(String pid, HttpContext context)
        {
            try
            {
                UserProfile? user = _unitOfWork.Context.UserProfile.Where(u => u.PID == pid && u.LevelID != (int)Naming.MemberStatusDefinition.Mark_To_Delete)
                    .FirstOrDefault();

                if (user == null)
                {
                    _logger.LogWarning("Authentication failed for user: {PID}", pid);
                    return null;
                }

                return await SignIn(context, user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during authentication for user: {PID}", pid);
                throw;
            }
        }

        private async Task<LoginResultDto?> SignIn(HttpContext context, UserProfile user)
        {
            var (token, identity) = await GenerateJwtTokenAsync(user);
            var refreshToken = GenerateRefreshToken(user);

            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(
                    new ClaimsIdentity(identity.Claims,
                        CookieAuthenticationDefaults.AuthenticationScheme)));

            var userDto = user.ToDto();

            return new LoginResultDto
            {
                AccessToken = token,
                RefreshToken = refreshToken,
                ExpiresAt = DateTime.UtcNow.AddMinutes(GetTokenExpirationMinutes()),
                User = userDto,
                MenuGroups = ResolveMenus(userDto.RoleID),
            };
        }

        /// <summary>
        /// 依角色 ID 從 <see cref="AppSettings"/> 取出對應的側邊選單設定；找不到則回傳空清單。
        /// </summary>
        private static List<MenuGroupDto> ResolveMenus(int? roleId)
        {
            if (roleId is null)
            {
                return new List<MenuGroupDto>();
            }

            var menus = AppSettings.Default.MenusByRole;
            return menus != null && menus.TryGetValue(roleId.Value.ToString(), out var groups)
                ? groups
                : new List<MenuGroupDto>();
        }

        private const string StampClaim = "stamp";

        /// <summary>token 的戳記是否仍符合帳號目前的密碼；密碼已變更、帳號停用或不存在時為 false。</summary>
        public static bool IsCurrentCredential(ApplicationDbContext db, ClaimsPrincipal? principal)
            => int.TryParse(principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var uid)
                && CredentialStamp.IsValid(db.UserProfile.Where(u => u.UID == uid).FirstOrDefault(),
                    principal!.FindFirst(StampClaim)?.Value, StampClaim);

        private static string HashRefreshToken(string refreshToken)
        {
            using var sha256 = SHA256.Create();
            var hashedBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(refreshToken));
            return Convert.ToBase64String(hashedBytes);
        }

        /// <inheritdoc />
        public async Task<LoginResultDto?> RefreshTokenAsync(string refreshToken, HttpContext context)
        {
            try
            {
                _logger.LogInformation("Refresh token requested");

                // First validate the JWT structure (signature, issuer, audience, lifetime)
                var isValid = ValidateToken(refreshToken, out ClaimsPrincipal principal);
                if (!isValid)
                {
                    _logger.LogWarning("Invalid JWT token structure");
                    return null;
                }

                // 必須是 refresh token，避免 access token 被拿來換新 token
                var tokenType = principal.Claims.FirstOrDefault(c => c.Type == "token_type")?.Value;
                if (!string.Equals(tokenType, "refresh", StringComparison.Ordinal))
                {
                    _logger.LogWarning("Provided token is not a refresh token");
                    return null;
                }

                var userProfileIdClaim = principal.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value;

                if (string.IsNullOrEmpty(userProfileIdClaim) || !int.TryParse(userProfileIdClaim, out var userProfileId))
                {
                    _logger.LogWarning("Invalid or missing UserProfileId in refresh token");
                    return null;
                }

                if (!IsCurrentCredential(_unitOfWork.Context, principal))
                {
                    _logger.LogWarning("Refresh token is revoked by password change or account status: {UserProfileId}", userProfileId);
                    return null;
                }

                // Get user profile
                var user = _unitOfWork.Context.UserProfile.Where(u => u.UID == userProfileId
                    && u.LevelID != (int)Naming.MemberStatusDefinition.Mark_To_Delete).FirstOrDefault();
                if (user == null)
                {
                    _logger.LogWarning("User not found for refresh token: {UserProfileId}", userProfileId);
                    return null;
                }

                // Generate new tokens (rotate refresh token)
                var (token, identity) = await GenerateJwtTokenAsync(user);
                var newRefreshToken = GenerateRefreshToken(user);

                var userDto = user.ToDto();

                return new LoginResultDto
                {
                    AccessToken = token!,
                    RefreshToken = newRefreshToken,
                    ExpiresAt = DateTime.UtcNow.AddMinutes(GetTokenExpirationMinutes()),
                    User = userDto,
                    MenuGroups = ResolveMenus(userDto.RoleID),
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during token refresh");
                throw;
            }
        }

        /// <inheritdoc />
        public bool ValidateToken(string token, out ClaimsPrincipal principal)
        {
            try
            {
                var tokenHandler = new JwtSecurityTokenHandler();
                var key = Encoding.UTF8.GetBytes(AppSettings.Default.Jwt.SecurityKey!);

                var validationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = true,
                    ValidIssuer = AppSettings.Default.Jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = AppSettings.Default.Jwt.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };

                principal = tokenHandler.ValidateToken(token, validationParameters, out var validatedToken);
                return validatedToken != null;
            }
            catch
            {
                principal = null!;
                return false;
            }
        }

        private async Task<(string Token, ClaimsIdentity Identity)> GenerateJwtTokenAsync(UserProfile user)
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var key = Encoding.UTF8.GetBytes(AppSettings.Default.Jwt.SecurityKey!);

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.UID.ToString()),
                new(ClaimTypes.Name, user.PID ?? string.Empty),
                new(ClaimTypes.GivenName, user.UserName ?? string.Empty),
                new("pid", user.PID ?? string.Empty),
                new(StampClaim, CredentialStamp.Create(user, StampClaim)),
            };

            // 角色識別：帶入使用者主要角色（UserRole）與其所屬營業人 / 類別，供 API 端做角色與資料範圍判斷。
            // 以明確查詢取回（不依賴導覽屬性延遲載入），與 UserProfileDto.ToDto 的「第一筆角色」語意一致。
            var roleInfo = _unitOfWork.Context.Set<UserRole>()
                .Where(r => r.UID == user.UID)
                .OrderBy(r => r.OrgaCateID)
                .Select(r => new { r.RoleID, r.OrganizationCategory.CompanyID, r.OrganizationCategory.CategoryID })
                .FirstOrDefault();

            if (roleInfo != null)
            {
                claims.Add(new Claim(ClaimTypes.Role, roleInfo.RoleID.ToString()));
                claims.Add(new Claim("roleId", roleInfo.RoleID.ToString()));
                claims.Add(new Claim("companyId", roleInfo.CompanyID.ToString()));
                claims.Add(new Claim("categoryId", roleInfo.CategoryID.ToString()));
            }

            var claimsIdentity = new ClaimsIdentity(claims);

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = claimsIdentity,
                Expires = DateTime.UtcNow.AddMinutes(GetTokenExpirationMinutes()),
                Issuer = AppSettings.Default.Jwt.Issuer,
                Audience = AppSettings.Default.Jwt.Audience,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            var token = tokenHandler.CreateToken(tokenDescriptor);
            return (tokenHandler.WriteToken(token), claimsIdentity);
        }

        /// <summary>
        /// 產生 refresh token。為了讓 <see cref="RefreshTokenAsync"/> 能離線驗證（本系統未保存
        /// refresh token），refresh token 本身就是一個帶有 token_type=refresh 標記、效期較長的 JWT。
        /// </summary>
        private string GenerateRefreshToken(UserProfile user)
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var key = Encoding.UTF8.GetBytes(AppSettings.Default.Jwt.SecurityKey!);

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.UID.ToString()),
                new("token_type", "refresh"),
                new(StampClaim, CredentialStamp.Create(user, StampClaim)),
            };

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Expires = DateTime.UtcNow.AddMinutes(GetRefreshTokenExpirationMinutes()),
                Issuer = AppSettings.Default.Jwt.Issuer,
                Audience = AppSettings.Default.Jwt.Audience,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            var token = tokenHandler.CreateToken(tokenDescriptor);
            return tokenHandler.WriteToken(token);
        }


        private int GetTokenExpirationMinutes()
        {
            return AppSettings.Default.Jwt.ExpirationInMinutes;
        }

        private int GetRefreshTokenExpirationMinutes()
        {
            return AppSettings.Default.Jwt.RefreshExpirationInMinutes;
        }

        /// <inheritdoc />
        public async Task<bool> LogoutAsync(HttpContext context)
        {
            try
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during logout");
                return false;
            }
        }
    }

}
