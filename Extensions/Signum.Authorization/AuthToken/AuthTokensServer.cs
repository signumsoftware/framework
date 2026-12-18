using System.IO;
using System.IO.Compression;
using System.Security.Authentication;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Controllers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Signum.API.Filters;
using Signum.API.Json;
using Signum.API.Controllers;
using Signum.API;

namespace Signum.Authorization.AuthToken;

public static class AuthTokenServer
{
    public static Func<AuthTokenConfigurationEmbedded> Configuration;
    public static Action<UserWithClaims, AuthToken?, AuthToken?> OnAuthToken;
    public static Func<string, bool> AuthenticateHeader = (authHeader) => true;

    /// <summary>
    /// Claim of a token that acts through a delegation (e.g. an App Grant) instead of with the user's full rights.
    /// Kept on refresh and on re-login from the same session, so a delegated token can never become a full one.
    /// </summary>
    public const string DelegationClaim = "Delegation";

    /// <summary>
    /// Narrows the claims (typically the Role) of a delegated token when it is created or refreshed.
    /// Throws <see cref="AuthenticationException"/> if the delegation is no longer valid. Required to issue delegated tokens.
    /// </summary>
    public static Action<UserWithClaims, Lite<Entity>, AuthToken? /*oldToken*/>? ApplyDelegation;

    /// <summary>
    /// Checks every request made with a delegated token (e.g. revocation, allowed endpoints) without accessing the database.
    /// Throws <see cref="AuthenticationException"/> to reject it. Required to accept delegated tokens.
    /// </summary>
    /// <remarks>The <see cref="FilterContext"/> is null for a request outside MVC, e.g. the MCP endpoint.</remarks>
    public static Action<FilterContext?, UserWithClaims, Lite<Entity>>? ValidateDelegatedRequest;

    /// <summary>
    /// Claim of a token issued for one <see cref="ProtectedResource"/> (RFC 8707), its path, e.g. <c>/api/mcp</c>. Kept on refresh, like
    /// <see cref="DelegationClaim"/>. Such a token is refused outside that path (<see cref="CheckAudience"/>), and the resource refuses
    /// tokens without it: a token for the whole API cannot be used on the resource, nor the reverse.
    /// </summary>
    public const string AudienceClaim = "Audience";

    /// <summary>
    /// Claim with the time of the login, kept on refresh and on re-login from the same session, so <see cref="AuthTokenConfigurationEmbedded.MaxSessionDuration"/>
    /// cannot be extended by refreshing.
    /// </summary>
    public const string SessionStartClaim = "SessionStart";

    /// <summary>
    /// Accepts tokens of the previous format (AES-CBC without integrity check) and replaces them immediately with a new one (<c>New_Token</c>).
    /// Set to false once the old tokens have been replaced, because they can be tampered with.
    /// </summary>
    public static bool AcceptLegacyTokens = true;

    public static void Start(Func<AuthTokenConfigurationEmbedded> tokenConfig, string authTokenEncryptionKey)
    {
        Configuration = tokenConfig;
        var secret = Encoding.UTF8.GetBytes(authTokenEncryptionKey.DefaultToNull() ?? throw new ArgumentNullException("AuthTokenEncryptionKey is not set"));
        // The configured key may be any string, so a real 256-bit key is derived from it, once
        CryptoKey = Rfc2898DeriveBytes.Pbkdf2(secret, Encoding.UTF8.GetBytes("Signum.AuthToken.v1"), 100_000, HashAlgorithmName.SHA256, 32);
        LegacyCryptoKey = MD5.HashData(secret);
        ReflectionServer.RegisterLike(typeof(AuthTokenConfigurationEmbedded), () => false);
        SignumAuthenticationFilter.Authenticators.Add(TokenAuthenticator);
        SignumAuthenticationFilter.Authenticators.Add(AnonymousUserAuthenticator);
        SignumAuthenticationFilter.Authenticators.Add(AllowAnonymousAuthenticator);
        SignumAuthenticationFilter.Authenticators.Add(InvalidAuthenticator);
    }


    public static SignumAuthenticationResult? InvalidAuthenticator(FilterContext actionContext)
    {
        throw new AuthenticationException("No authentication information found!");
    }

    public static SignumAuthenticationResult? AnonymousUserAuthenticator(FilterContext actionContext)
    {
        if (AuthLogic.AnonymousUser != null)
            return new SignumAuthenticationResult { UserWithClaims = new UserWithClaims(AuthLogic.AnonymousUser) };

        return null;
    }


    public static SignumAuthenticationResult? AllowAnonymousAuthenticator(FilterContext actionContext)
    {
        if (actionContext.ActionDescriptor is ControllerActionDescriptor cad &&
            (cad.MethodInfo.HasAttribute<SignumAllowAnonymousAttribute>() || cad.ControllerTypeInfo.HasAttribute<SignumAllowAnonymousAttribute>()))
            return new SignumAuthenticationResult();

        return null;
    }

    public static string AuthHeader = "Authorization";

    public static void PrepareForWindowsAuthentication()
    {
        AuthHeader = "Signum_Authorization";
    }

    public static DateTime GetTokenLimitDate() => Clock.Now.AddMinutes(-Configuration().RefreshTokenEvery);

    public static SignumAuthenticationResult? TokenAuthenticator(FilterContext ctx) => TokenAuthenticator(ctx.HttpContext, ctx);

    /// <summary>
    /// The user of a Signum bearer token, for a request outside MVC (no <see cref="FilterContext"/>), e.g. a minimal API endpoint.
    /// Null without a token; throws <see cref="AuthenticationException"/> for an invalid or expired one.
    /// </summary>
    public static UserWithClaims? AuthenticateBearer(HttpContext httpContext) => TokenAuthenticator(httpContext, null)?.UserWithClaims;

    static SignumAuthenticationResult? TokenAuthenticator(HttpContext httpContext, FilterContext? ctx)
    {
        var authHeader = httpContext.Request.Headers[AuthHeader].FirstOrDefault();
        if (authHeader == null || !AuthenticateHeader(authHeader))
            return null;

        var token = DeserializeAuthHeaderToken(authHeader);
        if (token?.User == null)
            return null;

        var conf = Configuration();

        var userDisabled = AuthLogic.RecentlyUsersDisabled.Value.Contains(token!.User);
        if (userDisabled)
            throw new AuthenticationException(LoginAuthMessage.User0IsDeactivated.NiceToString(token!.User));

        if (Clock.Now.AddSeconds(2) < token.CreationDate)
            throw new AuthenticationException(LoginAuthMessage.InvalidTokenDate0.NiceToString(token.CreationDate));

        CheckSessionLimits(token, conf);

        bool requiresRefresh =
            token.Legacy ||
            token.CreationDate < AuthTokenServer.GetTokenLimitDate() ||
            conf.RefreshAnyTokenPreviousTo.HasValue && token.CreationDate < conf.RefreshAnyTokenPreviousTo ||
            httpContext.Request.Query.ContainsKey("refreshToken");

        if (requiresRefresh)
        {
            httpContext.Response.Headers["New_Token"] = RefreshToken(token, out var newUserWithClaims);
            CheckAudience(newUserWithClaims, httpContext.Request.PathBase + httpContext.Request.Path, ctx);
            ValidateDelegation(ctx, newUserWithClaims);
            return new SignumAuthenticationResult { UserWithClaims = newUserWithClaims };
        }
        else
        {
            var userWithClaims = token.ToUserWithClaims();
            CheckAudience(userWithClaims, httpContext.Request.PathBase + httpContext.Request.Path, ctx);
            OnAuthToken?.Invoke(userWithClaims, token, null);
            ValidateDelegation(ctx, userWithClaims);
            return new SignumAuthenticationResult { UserWithClaims = userWithClaims };
        }

    }

    /// <summary>
    /// A token is refreshed at most every <see cref="AuthTokenConfigurationEmbedded.RefreshTokenEvery"/>, so its <see cref="AuthToken.CreationDate"/>
    /// is the last activity (<see cref="AuthTokenConfigurationEmbedded.MaxIdleTime"/>), and its <see cref="AuthToken.SessionStart"/> the login
    /// (<see cref="AuthTokenConfigurationEmbedded.MaxSessionDuration"/>).
    /// </summary>
    public static void CheckSessionLimits(AuthToken token, AuthTokenConfigurationEmbedded conf)
    {
        var now = Clock.Now;

        if (conf.MaxIdleTime is int idle && token.CreationDate.AddHours(idle) < now ||
            conf.MaxSessionDuration is int duration && token.SessionStart.AddHours(duration) < now)
            throw new AuthenticationException(LoginAuthMessage.YourSessionHasExpiredPleaseLogInAgain.NiceToString());
    }

    /// <summary>
    /// Refuses a token bound to a resource (<see cref="AudienceClaim"/>) outside that resource. Through MVC (<paramref name="ctx"/> not
    /// null) it is always outside: a resource is served by its own endpoint, which checks the audience itself.
    /// </summary>
    public static void CheckAudience(UserWithClaims user, string path, FilterContext? ctx = null)
    {
        if (user.GetClaim(AudienceClaim) is not string audience)
            return;

        var inside = ctx == null && (path.Equals(audience, StringComparison.OrdinalIgnoreCase) || path.StartsWith(audience + "/", StringComparison.OrdinalIgnoreCase));
        if (!inside)
            throw new AuthenticationException($"This token is only valid for {audience}");
    }

    static void ValidateDelegation(FilterContext? ctx, UserWithClaims userWithClaims)
    {
        if (userWithClaims.GetClaim(DelegationClaim) is Lite<Entity> delegation)
        {
            if (ValidateDelegatedRequest == null)
                throw new AuthenticationException("Delegated tokens are not accepted");

            ValidateDelegatedRequest(ctx, userWithClaims, delegation);
        }
    }

    public static string RefreshToken(AuthToken oldToken, out UserWithClaims newUser)
    {
        var user = AuthLogic.Disable().Using(_ => Database.Query<UserEntity>().SingleOrDefaultEx(u => u.Id == oldToken.User.Id));

        if (user == null)
            throw new AuthenticationException(LoginAuthMessage.TheUserIsNotLongerInTheDatabase.NiceToString());

        if (user.State != UserState.Active)
            throw new AuthenticationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user));

        if (user.ToString() != oldToken.User.ToString())
            throw new AuthenticationException(LoginAuthMessage.InvalidUsername.NiceToString());

        if (!(user.PasswordHash.EmptyIfNull()).SequenceEqual((oldToken.PasswordHash.EmptyIfNull()).EmptyIfNull()))
            throw new AuthenticationException(LoginAuthMessage.InvalidPassword.NiceToString());

        //newUser = new UserWithClaims(user);

        //AuthToken newToken = new AuthToken
        //{
        //    User = newUser.User,
        //    Claims = newUser.Claims,
        //    PasswordHash = user.PasswordHash,
        //    CreationDate = Clock.Now,
        //};

        //OnAuthToken?.Invoke(newUser, oldToken, newToken);

        //var result = SerializeToken(newToken);

        var token = AuthTokenServer.CreateToken(user,out newUser, oldToken);

        return token;
    }


    public static Func<string, AuthToken?> DeserializeAuthHeaderToken = (string authHeader) =>
    {
        // Other schemes (e.g. Basic, used by OAuth clients at a token endpoint) are not Signum tokens
        if (!authHeader.StartsWith("Bearer "))
            return null;

        try
        {
            return DeserializeToken(authHeader.After("Bearer "));

        }
        catch (AuthenticationException)
        {
            return null;
        }
    };

    public static AuthToken DeserializeToken(string token)
    {
        try
        {
            var array = Convert.FromBase64String(token);

            array = Decrypt(array, out var legacy);

            using (var ms = new MemoryStream(array))
            using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress))
            {
                var bytes = ds.ReadAllBytes();
                var authToken = JsonExtensions.FromJsonBytes<AuthToken>(bytes, EntityJsonContext.FullJsonSerializerOptions);

                authToken.Claims = authToken.Claims.SelectDictionary(key => key, obj => obj is JsonElement elem ? OperationController.BaseOperationRequest.ConvertObject(elem, EntityJsonContext.FullJsonSerializerOptions, null) : obj);
                authToken.Legacy = legacy;

                return authToken;
            }
        }
        catch (Exception)
        {
            throw new AuthenticationException("Invalid token");
        }
    }


    

    public static string CreateToken(UserEntity user)
    {
        UserWithClaims userWithClaims;
        return CreateToken(user, out userWithClaims, null);
    }
    /// <param name="delegation">Issues a delegated token (see <see cref="DelegationClaim"/>). Taken from <paramref name="oldToken"/>
    /// or from the current session of the same user if not set, so refreshing or re-login never widens a delegated token.</param>
    /// <param name="audience">Binds the token to a protected resource (see <see cref="AudienceClaim"/>). Kept the same way.</param>
    public static string CreateToken(UserEntity user, out UserWithClaims userWithClaims, AuthToken? oldToken = null, Lite<Entity>? delegation = null, string? audience = null)
    {
        AuthLogic.CheckUserActive(user);

        userWithClaims = new UserWithClaims(user);

        var current = UserHolder.Current is { } c && c.User.Is(user) ? c : null;

        userWithClaims.Claims[SessionStartClaim] =
            oldToken?.Claims.TryGetCN(SessionStartClaim) as DateTime? ??
            current?.GetClaim(SessionStartClaim) as DateTime? ??
            Clock.Now;

        delegation ??=
            oldToken?.Claims.TryGetCN(DelegationClaim) as Lite<Entity> ??
            current?.GetClaim(DelegationClaim) as Lite<Entity>;

        audience ??=
            oldToken?.Claims.TryGetCN(AudienceClaim) as string ??
            current?.GetClaim(AudienceClaim) as string;

        if (audience != null)
            userWithClaims.Claims[AudienceClaim] = audience;

        if (delegation != null)
        {
            if (ApplyDelegation == null)
                throw new AuthenticationException("Delegated tokens are not supported");

            userWithClaims.Claims[DelegationClaim] = delegation;
            ApplyDelegation(userWithClaims, delegation, oldToken);
        }

        AuthToken newToken = new AuthToken
        {
            User = userWithClaims.User,
            Claims = userWithClaims.Claims,
            CreationDate = Clock.Now,
            PasswordHash = user.PasswordHash,
        };

        OnAuthToken?.Invoke(userWithClaims, oldToken, newToken);

        return SerializeToken(newToken);
    }

    static string SerializeToken(AuthToken token)
    {
        using (HeavyProfiler.LogNoStackTrace("SerializeToken"))
        {
            var array = new MemoryStream().Using(ms =>
            {
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Compress))
                {
                    using (Utf8JsonWriter writer = new Utf8JsonWriter(ds))
                    {
                        JsonSerializer.Serialize(writer, token, EntityJsonContext.FullJsonSerializerOptions);
                    }
                }

                return ms.ToArray();
            });

            //var str = Encoding.UTF8.GetString(array);

            array = Encrypt(array);

            return Convert.ToBase64String(array);
        }
    }

    static byte[] CryptoKey;
    static byte[] LegacyCryptoKey;

    const byte TokenVersion = 1;
    const int NonceSize = 12;
    const int TagSize = 16;

    /// <summary>
    /// AES-GCM: encrypted and authenticated, any modified byte makes <see cref="Decrypt"/> fail.
    /// Layout: [version 1][nonce 12][ciphertext][tag 16].
    /// </summary>
    static byte[] Encrypt(byte[] plain)
    {
        var result = new byte[1 + NonceSize + plain.Length + TagSize];
        result[0] = TokenVersion;
        var nonce = result.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(CryptoKey, TagSize);
        aes.Encrypt(nonce, plain, result.AsSpan(1 + NonceSize, plain.Length), result.AsSpan(1 + NonceSize + plain.Length, TagSize));
        return result;
    }

    static byte[] Decrypt(byte[] token, out bool legacy)
    {
        legacy = false;

        if (token.Length >= 1 + NonceSize + TagSize && token[0] == TokenVersion)
        {
            try
            {
                var cipherLength = token.Length - 1 - NonceSize - TagSize;
                var plain = new byte[cipherLength];
                using var aes = new AesGcm(CryptoKey, TagSize);
                aes.Decrypt(token.AsSpan(1, NonceSize), token.AsSpan(1 + NonceSize, cipherLength), token.AsSpan(token.Length - TagSize), plain);
                return plain;
            }
            catch (CryptographicException) when (AcceptLegacyTokens)
            {
                // a legacy token whose random IV starts with the version byte
            }
        }

        if (!AcceptLegacyTokens)
            throw new AuthenticationException("Invalid token");

        legacy = true;
        return DecryptLegacy(token);
    }

    /// <summary>The previous format: AES-CBC, IV first, no integrity check. Only read, to replace old tokens.</summary>
    static byte[] DecryptLegacy(byte[] encryptedString)
    {
        using var provider = Aes.Create();
        provider.Key = LegacyCryptoKey;
        using var ms = new MemoryStream(encryptedString);
        // Read the first 16 bytes which is the IV.
        byte[] iv = new byte[16];
        ms.Read(iv, 0, 16);
        provider.IV = iv;

        using var decryptor = provider.CreateDecryptor();
        using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
        return cs.ReadAllBytes();
    }
}

public class AuthToken
{
    public Lite<IUserEntity> User { get; set; }
    public Dictionary<string, object?> Claims { get; set; }
    public byte[]? PasswordHash { get; set; } //To check if the password has changed
    /// <summary>When this token was created or refreshed.</summary>
    public DateTime CreationDate { get; set; }

    /// <summary>When the user logged in (see <see cref="AuthTokenServer.SessionStartClaim"/>); tokens of the previous format have none.</summary>
    [JsonIgnore]
    public DateTime SessionStart => Claims.TryGetCN(AuthTokenServer.SessionStartClaim) as DateTime? ?? CreationDate;

    /// <summary>Read from the previous format (AES-CBC): replaced by a new token at once.</summary>
    [JsonIgnore]
    public bool Legacy { get; set; }

    public UserWithClaims ToUserWithClaims() => new UserWithClaims(this.User, this.Claims);
}

public class NewTokenRequiredException : Exception
{
    public NewTokenRequiredException(string message) : base(message) { }
}
