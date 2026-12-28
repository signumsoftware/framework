using System.Security.Authentication;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Builder;
using Signum.API.Filters;
using Signum.API;
using Signum.Rest;
using Signum.Authorization;
using Microsoft.AspNetCore.Http;

namespace Signum.Rest;

public static class RestApiKeyServer
{
    public static void Start(WebServerBuilder app)
    {
        if (app.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        SignumAuthenticationFilter.Authenticators.Insert(0, ApiKeyAuthenticator);
    }

    private static SignumAuthenticationResult? ApiKeyAuthenticator(FilterContext ctx) => ApiKeyAuthenticator(ctx.HttpContext);

    /// <summary>
    /// The user of the API key in the <c>X-ApiKey</c> header. A key in the URL (<c>?apiKey=</c>) is refused, not ignored: a URL ends up in
    /// browser history, proxy and server logs, Referer headers and screenshots, and a broken integration must fail loudly.
    /// </summary>
    public static SignumAuthenticationResult? ApiKeyAuthenticator(HttpContext httpCtx)
    {
        if (httpCtx.Request.Query.ContainsKey(RestApiKeyLogic.ApiKeyQueryParameter))
            throw new AuthenticationException("API keys are accepted only in the X-ApiKey header, never in the URL.");

        httpCtx.Request.Headers.TryGetValue(RestApiKeyLogic.ApiKeyHeader, out var headerKeys);

        var keys = headerKeys.Distinct().NotNull().ToList()!;

        if (keys.Count == 1)
        {
            using (AuthLogic.Disable())
            {
                // The key is not echoed: exceptions are logged to the database
                var user = RestApiKeyLogic.RestApiKeyCache.Value.TryGetC(keys.Single())?.User.RetrieveAndRemember()
                    ?? throw new AuthenticationException("Could not authenticate with the API key.");
                AuthLogic.CheckUserActive(user);
                return new SignumAuthenticationResult { UserWithClaims = new UserWithClaims(user) };
            }
        }
        else if (keys.Count() > 1)
        {
            throw new AuthenticationException("Request contains multiple API Keys. Please use a single API Key per request for authentication.");
        }

        return null;
    }
}
