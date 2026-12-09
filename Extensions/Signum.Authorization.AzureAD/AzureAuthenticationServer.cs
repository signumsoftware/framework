using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Signum.Authorization.AzureAD.Authorizer;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Signum.Authorization.AzureAD;


public class AzureADAuthenticationServer
{
    public static bool LoginAzureADAuthentication(ActionContext ac, LoginWithAzureADRequest request, string adVariant, bool throwErrors)
    {
        using (AuthLogic.Disable())
        {
            try
            {
                var ada = (AzureADAuthorizer)AuthLogic.Authorizer!;
                var config = DevelopmentConfig(request.idToken) ?? ada.GetConfig(adVariant);
                if (config == null || !config.Enabled)
                    return false;

                var principal = ValidateToken(request.idToken, config, out var jwtSecurityToken);
                AzureClaimsAutoCreateUserContext ctx = config.Type switch
                {
                    AzureADType.AzureAD => new AzureClaimsAutoCreateUserContext(principal, request.accessToken, config),
                    AzureADType.B2C => new AzureB2CClaimsAutoCreateUserContext(principal, request.accessToken, config),
                    AzureADType.ExternalID => new AzureExternalIDAutoCreateUserContext(principal, request.accessToken, config),
                    _ => throw new UnexpectedValueException($"Unexpected AzureADType {config.Type}")
                };

                // Without ExternalId (no oid claim) it would match every user without one
                UserEntity? user = ctx.ExternalId == null ? null : Database.Query<UserEntity>().SingleOrDefault(a => a.ExternalId == ctx.ExternalId);

                if (user == null)
                {
                    user = Database.Query<UserEntity>().SingleOrDefault(a => a.UserName == ctx.UserName) ??
                    (ctx.UserName.Contains("@") && config.AllowMatchUsersBySimpleUserName ? Database.Query<UserEntity>().SingleOrDefault(a => a.Email == ctx.UserName || a.UserName == ctx.UserName.Before("@")) : null);
                }

                if (user == null)
                {
                    if (!config.AutoCreateUsers)
                    {
                        return throwErrors ? throw new InvalidOperationException(LoginAuthMessage.NoLocalUserFound.NiceToString()) : false;
                    }

                    user = ada.OnCreateUser(ctx);
                }
                else
                {
                    if (user.State == UserState.Deactivated)
                        return throwErrors ? throw new InvalidOperationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user)) : false;

                    if (config.AutoUpdateUsers)
                        ada.UpdateUser(user, ctx);
                }

                if (user.State == UserState.Deactivated)
                    return throwErrors ? throw new InvalidOperationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user)) : false;

                var delegation = GetDelegation(principal, config, user);

                AuthServer.OnUserPreLogin(ac, user);
                AuthServer.AddUserSession(ac, user, delegation);
                return true;
            }
            catch (Exception ex)
            {
                ex.LogException();
                if (throwErrors)
                    throw;

                return false;
            }
        }
    }

    public static Func<IEnumerable<string>>? ExtraValidAudiences;

    /// <summary>
    /// An access token for this application's API may have been issued to another application (azp / appid), e.g. a CLI or an MCP client
    /// acting on behalf of the user. Such logins are restricted by <see cref="AuthServer.DelegatedLogin"/> (e.g. an App Grant),
    /// and rejected if no delegation is found, unless the application is one of the <see cref="ExtraValidAudiences"/>
    /// or this is set to true (full rights for any application, the behaviour before).
    /// </summary>
    public static bool AllowFullLoginFromOtherApplications = false;

    static Lite<Entity>? GetDelegation(ClaimsPrincipal principal, AzureADConfigurationEmbedded config, UserEntity user)
    {
        var clientId = principal.FindFirst("azp")?.Value ?? principal.FindFirst("appid")?.Value;

        if (clientId == null || clientId.Equals(config.ApplicationID.ToString(), StringComparison.OrdinalIgnoreCase))
            return null;

        // Applications explicitly trusted as audiences keep logging in with full rights
        if (ExtraValidAudiences?.Invoke().Contains(clientId, StringComparer.OrdinalIgnoreCase) == true)
            return null;

        var delegation = AuthServer.DelegatedLogin?.Invoke(clientId, user);

        if (delegation == null && !AllowFullLoginFromOtherApplications)
            throw new InvalidOperationException($"Tokens issued to the application {clientId} are not accepted");

        return delegation;
    }

    /// <summary>
    /// Development and tests only: local OpenID issuers playing Entra ID (e.g. a sample App), with the audience (ApplicationID) of their tokens.
    /// A token whose (not yet validated) <c>iss</c> is one of them is validated with the keys of <c>{issuer}/.well-known/openid-configuration</c>
    /// instead of Microsoft's, even if no AzureAD configuration is enabled. Never set it in production.
    /// </summary>
    public static Dictionary<string /*issuer*/, Guid /*audience*/> DevelopmentIssuers = new();

    static string? DevelopmentIssuer(string jwt)
    {
        if (DevelopmentIssuers.Count == 0)
            return null;

        var iss = new JwtSecurityTokenHandler().ReadJwtToken(jwt).Issuer;
        return DevelopmentIssuers.ContainsKey(iss) ? iss : null;
    }

    static AzureADConfigurationEmbedded? DevelopmentConfig(string jwt) =>
        DevelopmentIssuer(jwt) is { } iss ? new AzureADConfigurationEmbedded
        {
            Enabled = true,
            Type = AzureADType.AzureAD,
            ApplicationID = DevelopmentIssuers[iss],
            AutoCreateUsers = false,
            AutoUpdateUsers = false,
        } : null;

    //https://stackoverflow.com/questions/39866513/how-to-validate-azure-ad-security-token
    public static ClaimsPrincipal ValidateToken(string jwt, AzureADConfigurationEmbedded config, out JwtSecurityToken jwtSecurityToken)
    {
        var developmentIssuer = DevelopmentIssuer(jwt);

        string stsDiscoveryEndpoint = developmentIssuer != null ? developmentIssuer.TrimEnd('/') + "/.well-known/openid-configuration" : config.GetDiscoveryEndpoint();

        var configManager = new ConfigurationManager<OpenIdConnectConfiguration>(stsDiscoveryEndpoint, new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever { RequireHttps = developmentIssuer == null });
        OpenIdConnectConfiguration c = configManager.GetConfigurationAsync().Result;

        var issuer = developmentIssuer ?? (config.Type == AzureADType.AzureAD? $"https://login.microsoftonline.com/{config!.DirectoryID}/v2.0" : c.Issuer);

        TokenValidationParameters validationParameters = new TokenValidationParameters
        {
            ValidAudience = config!.ApplicationID.ToString(),
            ValidAudiences = ExtraValidAudiences?.Invoke(),
            ValidIssuer = issuer,

            ValidateAudience = true,
            ValidateIssuer = true,
            IssuerSigningKeys = c.SigningKeys, //2. .NET Core equivalent is "IssuerSigningKeys" and "SigningKeys"
            ValidateLifetime = true,
        };
        JwtSecurityTokenHandler tokendHandler = new JwtSecurityTokenHandler();

        var result = tokendHandler.ValidateToken(jwt, validationParameters, out SecurityToken secutityToken);

        jwtSecurityToken = (JwtSecurityToken)secutityToken;
        return result;
    }

  
}

