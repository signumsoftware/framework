using Microsoft.AspNetCore.Mvc;
using Signum.Utilities.Reflection;
using System.Text.Json;
using Signum.Authorization.SessionLog;
using Signum.Authorization.Rules;
using Signum.Authorization.AuthToken;
using Signum.API;
using Signum.API.Controllers;
using Signum.API.Filters;
using Signum.API.Json;
using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace Signum.Authorization;

public static class AuthServer
{
    public static bool AvoidExplicitErrorMessages = false;

    public static Action<ActionContext, UserEntity> UserPreLogin;
    public static Action<ActionContext, UserEntity> UserLogged;
    public static Action<ActionContext, UserWithClaims> UserLoggingOut;


    public static void Start(Func<AuthTokenConfigurationEmbedded> tokenConfig, string authTokenEncryptionKey)
    {
        AuthTokenServer.Start(tokenConfig, authTokenEncryptionKey);

        RrgisterWithCondition<TypeAllowed>();
        RrgisterWithCondition<PropertyAllowed>();
        RrgisterWithCondition<AuthThumbnail>();

        ReflectionServer.GetContext = () => new
        {
            Culture = ReflectionServer.GetCurrentValidCulture(),
            Role = UserEntity.Current == null ? null : RoleEntity.Current,
        };

        CultureController.OnChangeCulture = culture =>
        {
            if (UserEntity.Current != null && !UserEntity.Current.Is(AuthLogic.AnonymousUser)) //Won't be used till next refresh
            {
                using (AuthLogic.Disable())
                using (OperationLogic.AllowSave<UserEntity>())
                {
                    var user = UserEntity.Current.RetrieveAndRemember();
                    user.CultureInfo = culture.RetrieveAndRemember();
                    UserHolder.Current = new UserWithClaims(user);
                    user.Save();
                }
            }
        };

        HttpError.IncludeErrorDetails = e =>
        {
            try
            {
                return UserEntity.Current != null && BasicPermission.ViewErrorDetails.IsAuthorized();
            }
            catch
            {
                return false;
            }
        };

        AuthLogic.OnRulesChanged += ReflectionServer.InvalidateCache;

        if (TypeAuthLogic.IsStarted)
        {
            ReflectionServer.TypeExtension += (ti, t) =>
            {
                if (typeof(Entity).IsAssignableFrom(t))
                {
                    if (UserEntity.Current == null)
                        return null;

                    var ta = TypeAuthLogic.GetAllowed(t);

                    if (ta.MaxUI() == TypeAllowedBasic.None)
                        return null;

                    var max = ta.MaxUI();
                    var min = ta.MinUI();
                    if (max == min)
                    {
                        ti.Extension.Add("typeAllowed", min); ;
                    }
                    else
                    {

                        ti.Extension.Add("maxTypeAllowed", max);
                        ti.Extension.Add("minTypeAllowed", min);
                    }


                    if (ta.Fallback == TypeAllowed.None)
                    {
                        var accessRules = ta.ConditionRules.Where(cr => cr.Allowed.GetUI() != TypeAllowedBasic.None).ToList();

                        //Only if every rule that gives access requires a QueryAuditor the user is forced to filter first
                        if (accessRules.Any() && accessRules.All(cr => cr.TypeConditions.Any(tc => TypeConditionLogic.IsQueryAuditor(t, tc))))
                        {
                            var conditions = accessRules.SelectMany(a => a.TypeConditions)
                                .Distinct()
                                .Where(a => TypeConditionLogic.IsQueryAuditor(t, a))
                                .Select(a => a.Key);

                            ti.Extension.Add("queryAuditors", conditions.ToList());
                        }
                    }

                    return ti;
                }
                else
                {
                    if (t.HasAttribute<AllowUnauthenticatedAttribute>())
                        return ti;

                    if (UserEntity.Current == null)
                        return null;

                    if (!AuthServer.IsNamespaceAllowed(t))
                        return null;

                    return ti;
                }
            };


            EntityPackTS.AddExtension += ep =>
            {
                var args = FilterQueryArgs.FromEntity(ep.entity);

                var typeAllowed =
                UserEntity.Current == null ? TypeAllowedBasic.None :
                ep.entity.IsNew ? TypeAuthLogic.GetAllowed(ep.entity.GetType()).MaxUI() :
                TypeAuthLogic.IsAllowedFor(ep.entity, TypeAllowedBasic.Write, inUserInterface: true, args) ? TypeAllowedBasic.Write :
                TypeAuthLogic.IsAllowedFor(ep.entity, TypeAllowedBasic.Read, inUserInterface: true, args) ? TypeAllowedBasic.Read :
                TypeAllowedBasic.None;

                if (typeAllowed == TypeAllowedBasic.Write && UserEntity.Current != null && TypeAuthLogic.IsEntityReadOnly?.Invoke(ep.entity) == true)
                    typeAllowed = TypeAllowedBasic.Read;

                ep.extension.Add("typeAllowed", typeAllowed);
            };

            OperationController.AnyReadonly += (Lite<Entity>[] lites) =>
            {
                return lites.GroupBy(ap => ap.EntityType).Any(gr =>
                {
                    var ta = TypeAuthLogic.GetAllowed(gr.Key);

                    if (ta.Min(inUserInterface: true) == TypeAllowedBasic.Write)
                        return false;

                    if (ta.Max(inUserInterface: true) <= TypeAllowedBasic.Read)
                        return true;

                    return giCountReadonly.GetInvoker(gr.Key)(gr) > 0;
                });
            };
        }

        if (QueryAuthLogic.IsStarted)
        {
            ReflectionServer.TypeExtension += (ti, t) =>
            {
                if (ti.QueryDefined)
                {
                    var allowed = UserEntity.Current == null ? QueryAllowed.None :
                    QueryLogic.Queries.QueryAllowed(t, fullScreen: true) ? QueryAllowed.Allow :
                    QueryLogic.Queries.QueryAllowed(t, fullScreen: false) ? QueryAllowed.EmbeddedOnly : QueryAllowed.None;

                    if (allowed == QueryAllowed.None)
                        ti.QueryDefined = false;

                    ti.Extension.Add("queryAllowed", allowed);
                }

                return ti;
            };

            ReflectionServer.FieldInfoExtension += (mi, fi) =>
            {
                if (fi.DeclaringType!.Name.EndsWith("Query"))
                {
                    var q = fi.GetValue(null)!;

                    var allowed = UserEntity.Current == null ? QueryAllowed.None :
                    QueryLogic.Queries.QueryAllowed(q, fullScreen: true) ? QueryAllowed.Allow :
                    QueryLogic.Queries.QueryAllowed(q, fullScreen: false) ? QueryAllowed.EmbeddedOnly : QueryAllowed.None;

                    if (allowed == QueryAllowed.None)
                        return null;

                    mi.Extension.Add("queryAllowed", allowed);
                }
                return mi;
            };
        }

        if (PropertyAuthLogic.IsStarted)
        {
            ReflectionServer.PropertyRouteExtension += (mi, pr) =>
            {
                if (UserEntity.Current == null)
                {
                    if (!pr.RootType.HasAttribute<AllowUnauthenticatedAttribute>())
                        return null;

                    mi.Extension.Add("propertyAllowed", PropertyAllowed.Write);
                }
                else
                {
                    var pac = pr.GetPropertyAllowed();
                    if (pac.Max() == PropertyAllowed.None)
                        return null;

                    var tac = TypeAuthLogic.GetAllowed(pr.RootType).ToPropertyAllowed();
                    if (!pac.Equals(tac))
                    {
                        var min = pac.Min();
                        var max = pac.Max();
                        if (min != max)
                        {
                            mi.Extension.Add("minPropertyAllowed", min);
                            mi.Extension.Add("maxPropertyAllowed", max);
                        }
                        else
                        {
                            mi.Extension.Add("propertyAllowed", min);
                        }
                    }

                }
                return mi;
            };

            SignumServer.WebEntityJsonConverterFactory.GetSerializationMetadata += root =>
            {
                return PropertyAuthLogic.GetAuthSerializationMetadata(root);
            };

            SignumServer.WebEntityJsonConverterFactory.GetSerializationMetadataEmbedded += root =>
            {
                return PropertyAuthLogic.GetAuthSerializationMetadataEmbedded(root);
            };

            SignumServer.WebEntityJsonConverterFactory.CanReadPropertyRoute += (pr, mod, sm) =>
            {
                var asm = AssertSM(sm, pr.RootType);

                var allowed = asm.Properties?.TryGetS(pr) ?? asm.Default;

                if (allowed >= PropertyAllowed.Read)
                    return null;

                return "Not Allowed to Read " + (asm.Properties != null && asm.Properties.ContainsKey(pr) ? pr.ToString() : pr.RootType.CleanType());
            };

            SignumServer.WebEntityJsonConverterFactory.CanWritePropertyRoute += (pr, mod, sm) =>
            {
                var asm = AssertSM(sm, pr.RootType);

                var allowed = asm.Properties?.TryGetS(pr) ?? asm.Default;

                if (allowed == PropertyAllowed.Write)
                    return null;

                return "Not Allowed to Write " + (asm.Properties != null && asm.Properties.ContainsKey(pr) ? pr.ToString() : pr.RootType.CleanType());
            };

            SignumServer.WebEntityJsonConverterFactory.GetPropertyMetadata += (pr, mod, sm) =>
            {
                var asm = AssertSM(sm, pr.RootType);

                var allowed = asm.Properties?.TryGetS(pr);

                if (allowed == null)
                    return null;

                if (allowed == PropertyAllowed.None)
                    return PropertyMetadata.Hidden;

                if (allowed == PropertyAllowed.Read && asm.Default != PropertyAllowed.Read)
                    return PropertyMetadata.ReadOnly;

                return null;
            };
        }

        if (OperationAuthLogic.IsStarted)
        {
            ReflectionServer.OperationExtension += (oits, oi, type) =>
            {
                var allowed = UserEntity.Current == null ? false :
                           OperationAuthLogic.GetOperationAllowed(oi.OperationSymbol, type).Max().ToBoolean(inUserInterface: true);

                if (!allowed)
                    return null;

                return oits;
            };

        }

        if (PermissionAuthLogic.IsStarted)
        {
            ReflectionServer.FieldInfoExtension += (mi, fi) =>
            {
                if (fi.FieldType == typeof(PermissionSymbol))
                {
                    var allowed = UserEntity.Current == null ? false :
                        PermissionAuthLogic.IsAuthorized((PermissionSymbol)fi.GetValue(null)!);

                    if (allowed == false)
                        return null;
                }

                return mi;
            };
        }

        var piPasswordHash = ReflectionTools.GetPropertyInfo((UserEntity e) => e.PasswordHash);
        var pcs = SignumServer.WebEntityJsonConverterFactory.GetPropertyConverters(typeof(UserEntity));
        pcs.GetOrThrow("passwordHash").CustomWriteJsonProperty = (writer, ctx) => { };
        pcs.Add("newPassword", new PropertyConverter
        {
            AvoidValidate = true,
            CustomWriteJsonProperty = (Utf8JsonWriter writer, WriteJsonPropertyContext ctx) => { },
            CustomReadJsonProperty = (ref Utf8JsonReader reader, ReadJsonPropertyContext ctx) =>
            {
                var sm = EntityJsonContext.CurrentSerializationPath!.CurrentSerializationMetadata();

                SignumServer.WebEntityJsonConverterFactory.AssertCanWrite(ctx.ParentPropertyRoute.Add(piPasswordHash), ctx.Entity, sm);

                var password = reader.GetString();

                var user = (UserEntity)ctx.Entity;
                
                if (password == null)
                    user.PasswordHash = null;
                else
                {
                    var error = UserEntity.OnValidatePassword(password, user);
                    if (error != null)
                        throw new ApplicationException(error);

                    user.PasswordHash = PasswordEncoding.HashPassword(user.UserName, password);

                }
            }
        });

        if (SessionLogLogic.IsStarted)
            AuthServer.UserLogged += (ActionContext ac, UserEntity user) =>
            {
                Microsoft.AspNetCore.Http.HttpRequest re = ac.HttpContext.Request;
                SessionLogLogic.SessionStart(
                    re.Host.ToString(),
                    re.Headers["User-Agent"].FirstOrDefault());
            };


    }

    private static AuthSerializationMetadata AssertSM(SerializationMetadata? sm, Type rootType)
    {
        if (sm is not AuthSerializationMetadata asm)
            throw new InvalidOperationException("No AuthSerializationMetadata found");

        if (asm.Type != rootType)
            throw new InvalidOperationException($"AuthSerializationMetadata is for {asm.Type.TypeName()} instead of {rootType.TypeName()}");

        return asm;
    }

    private static void RrgisterWithCondition<T>()
        where T : struct, Enum
    {
        ReflectionServer.RegisterGenericModel(typeof(WithConditionsModel<T>));
        ReflectionServer.RegisterGenericModel(typeof(ConditionRuleModel<T>));
    }

    public static ResetLazy<FrozenDictionary<string, List<Type>>> entitiesByNamespace =
        new(() => Schema.Current.Tables.Keys.Where(t => !EnumEntity.IsEnumEntity(t)).GroupToDictionary(t => t.Namespace!).ToFrozenDictionary());

    public static ConcurrentDictionary<string, bool> NamespaceNoLoaded = new ConcurrentDictionary<string, bool>();

    public static bool IsNamespaceAllowed(Type type)
    {
        var func = ReflectionServer.OverrideIsNamespaceAllowed.TryGetC(type.Namespace!);

        if (func != null)
            return func();

        var typesInNamespace = entitiesByNamespace.Value.TryGetC(type.Namespace!);
        if (typesInNamespace != null)
            return typesInNamespace.Any(t => TypeAuthLogic.GetAllowed(t).MaxUI() > TypeAllowedBasic.None);


        var notLoaded = NamespaceNoLoaded.GetOrAdd(type.Namespace!, ns =>
        {
            var entities = type.Assembly.ExportedTypes.Where(a => a.Namespace == type.Namespace && typeof(Entity).IsAssignableFrom(a) && !a.IsAbstract);

            return entities.Any() && !entities.Any(e => Schema.Current.Tables.ContainsKey(e));
        });

        if (notLoaded)
            return false;

        throw new InvalidOperationException(@$"Unable to determine whether the metadata for '{type.FullName}' should be delivered to the client because there are no entities in the namespace '{type.Namespace!}'.
Consider calling ReflectionServer.RegisterLike(typeof({type.Name}), ()=> yourCondition);");
    }



    static GenericInvoker<Func<IEnumerable<Lite<Entity>>, int>> giCountReadonly = new(lites => CountReadonly<UserEntity>(lites));
    public static int CountReadonly<T>(IEnumerable<Lite<Entity>> lites) where T : Entity
    {
        var array = lites.Cast<Lite<T>>().ToArray();
        var args = FilterQueryArgs.FromFilter<T>(e => array.Contains(e.ToLite()));

        using (TypeAuthLogic.DisableQueryFilter())
            return Database.Query<T>().Where(a => array.Contains(a.ToLite())).Count(a => !a.IsAllowedFor(TypeAllowedBasic.Write, true, args));
    }

    public static void OnUserPreLogin(ActionContext ac, UserEntity user)
    {
        AuthServer.UserPreLogin?.Invoke(ac, user);
    }

    /// <summary>
    /// Called when an identity provider issued the login token to another application (<c>clientId</c>) acting on behalf of the user,
    /// e.g. a CLI or an MCP client. Returns the delegation (e.g. an App Grant) that restricts the session, or null if that application is not allowed.
    /// </summary>
    public static Func<string /*clientId*/, UserEntity, Lite<Entity>?>? DelegatedLogin;

    /// <param name="delegation">Restricts the session and the token created from it, see <see cref="AuthTokenServer.DelegationClaim"/>.</param>
    public static void AddUserSession(ActionContext ac, UserEntity user, Lite<Entity>? delegation = null)
    {
        var userWithClaims = new UserWithClaims(user);

        if (delegation != null)
        {
            userWithClaims.Claims[AuthTokenServer.DelegationClaim] = delegation;
            (AuthTokenServer.ApplyDelegation ?? throw new InvalidOperationException("Delegated tokens are not supported"))(userWithClaims, delegation, null);
        }

        UserHolder.Current = userWithClaims;

        AuthServer.UserLogged?.Invoke(ac, user);
    }
}
