using System.Security.Authentication;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Signum.API;
using Signum.API.Controllers;
using Signum.API.ApiControllers;
using Signum.Authorization.AuthToken;

namespace Signum.Authorization.AppGrants;

/// <summary>Marks a Host controller or action that Apps may call (besides Signum's generic entity, query, operation and reflection API).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AppGrantsAllowedAttribute : Attribute
{
}

public static class AppGrantsServer
{
    /// <summary>
    /// The controllers Apps may call. Everything else is rejected for delegated tokens: login, password, token and
    /// user management endpoints, and Host controllers that are not marked with <see cref="AppGrantsAllowedAttribute"/>.
    /// </summary>
    public static HashSet<Type> AllowedControllers = new()
    {
        typeof(EntitiesController),
        typeof(QueryController),
        typeof(OperationController),
        typeof(ReflectionController),
    };

    public static void Start(WebServerBuilder app)
    {
        if (app.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        AuthTokenServer.ValidateDelegatedRequest = ValidateDelegatedRequest;
    }

    static void ValidateDelegatedRequest(FilterContext ctx, UserWithClaims user, Lite<Entity> delegation)
    {
        if (delegation is not Lite<GrantEntity> grant || !AppGrantsLogic.ActiveGrants.Value.ContainsKey(grant))
            throw new AuthenticationException(AppGrantsMessage.TheAccessOf0HasBeenRevoked.NiceToString(delegation));

        if (!IsAllowed(ctx))
            throw new UnauthorizedAccessException(AppGrantsMessage.ThisEndpointIsNotAvailableToApps.NiceToString());
    }

    static bool IsAllowed(FilterContext ctx)
    {
        if (ctx.ActionDescriptor is not ControllerActionDescriptor cad)
            return false;

        return AllowedControllers.Contains(cad.ControllerTypeInfo.AsType()) ||
            cad.MethodInfo.IsDefined(typeof(AppGrantsAllowedAttribute), true) ||
            cad.ControllerTypeInfo.IsDefined(typeof(AppGrantsAllowedAttribute), true);
    }
}
