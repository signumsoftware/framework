using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Signum.Engine.Maps;
using Signum.Utilities.Reflection;
using Signum.API.Filters;
using Signum.API.JsonModelValidators;
using Signum.API.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using Signum.DynamicQuery.Tokens;

namespace Signum.API;

public static class SignumServer
{
    public static WebEntityJsonConverterFactory WebEntityJsonConverterFactory = null!;

    static SignumServer()
    {
        WebEntityJsonConverterFactory = new WebEntityJsonConverterFactory();
        WebEntityJsonConverterFactory.CanWritePropertyRoute += EntityJsonConverter_CanWritePropertyRoute;
    }

    public static JsonSerializerOptions JsonSerializerOptions = null!;

    public static JsonOptions AddSignumJsonConverters(this JsonOptions jsonOptions)
    {
        jsonOptions.JsonSerializerOptions.AddSignumJsonConverters();
        JsonSerializerOptions = jsonOptions.JsonSerializerOptions;
        return jsonOptions;
    }

    public static JsonSerializerOptions AddSignumJsonConverters(this JsonSerializerOptions jso)
    {
        //Signum converters
        jso.IncludeFields = true;
        jso.WriteIndented = true;
        jso.Converters.Add(WebEntityJsonConverterFactory);
        jso.Converters.Add(new LiteJsonConverterFactory());
        jso.Converters.Add(new MListJsonConverterFactory((pr, root, metadata) => WebEntityJsonConverterFactory.AssertCanWrite(pr, root as ModifiableEntity, metadata)));
        jso.Converters.Add(new JsonStringEnumConverter());
        jso.Converters.Add(new ResultTableConverter());
        jso.Converters.Add(new TimeSpanConverter());
        jso.Converters.Add(new DateOnlyConverter());
        jso.Converters.Add(new TimeOnlyConverter());

        return jso;
    }

    public static MvcOptions AddSignumGlobalFilters(this MvcOptions options)
    {
        options.Filters.Add(new SignumInitializeFilterAttribute());
        options.Filters.Add(new SignumExceptionFilterAttribute());
        options.Filters.Add(new CleanThreadContextAndAssertFilter());
        options.Filters.Add(new SignumEnableBufferingFilter());
        options.Filters.Add(new SignumCurrentContextFilter());
        options.Filters.Add(new SignumTimesTrackerFilter());
        options.Filters.Add(new SignumHeavyProfilerFilter());
        options.Filters.Add(new SignumHeavyProfilerResultFilter());
        options.Filters.Add(new SignumHeavyProfilerActionFilter());
        options.Filters.Add(new SignumAuthenticationFilter());
        options.Filters.Add(new SignumCultureSelectorFilter());
        options.Filters.Add(new VersionFilterAttribute());

        return options;
    }

    public static void AddSignumValidation(this IServiceCollection services)
    {
        services.AddSingleton<IModelMetadataProvider>(s =>
        {
            var modelMetadataProvider = s.GetRequiredService<ICompositeMetadataDetailsProvider>();
            return new SignumModelMetadataProvider(modelMetadataProvider);
        });
        services.AddSingleton<IObjectModelValidator>(s =>
        {
            var options = s.GetRequiredService<IOptions<MvcOptions>>().Value;
            var modelMetadataProvider = s.GetRequiredService<IModelMetadataProvider>();
            return new SignumObjectModelValidator(modelMetadataProvider, options.ModelValidatorProviders);
        });
    }

    public static void Start(WebServerBuilder wsb)
    {
        if (wsb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        Schema.Current.ApplicationName = wsb.MachineName ?? wsb.WebApplication.Environment.ContentRootPath;

        ReflectionServer.Start();

        SecretLogic.Configuration ??= wsb.WebApplication.Configuration;
        ConfigureSecretEmbedded();

        //The scope is fixed in code and not secret: the client shows the configuration key / vault secret that will be read
        ReflectionServer.PropertyRouteExtension += (mi, pr) =>
        {
            if (pr.PropertyInfo?.PropertyType == typeof(SecretEmbedded) && pr.PropertyInfo.GetCustomAttribute<SecretScopeAttribute>() is { } scope)
                mi.Extension.Add("secretScope", scope.Scope);

            return mi;
        };

        ReflectionServer.RegisterLike(typeof(ValidationMessage), () => UserHolder.Current != null);
        ReflectionServer.RegisterLike(typeof(SearchMessage), () => UserHolder.Current != null);
        ReflectionServer.RegisterLike(typeof(PaginationMode), () => UserHolder.Current != null);
        ReflectionServer.RegisterLike(typeof(AggregateFunction), () => UserHolder.Current != null);
        ReflectionServer.RegisterLike(typeof(PropertyOperation), () => UserHolder.Current != null);
        ReflectionServer.RegisterLike(typeof(SecretSource), () => SecretLogic.CanViewTypesWithSecrets());
        ReflectionServer.OverrideIsNamespaceAllowed.Add(typeof(DayOfWeek).Namespace!, () => UserHolder.Current != null);
        ReflectionServer.OverrideIsNamespaceAllowed.Add(typeof(CollectionMessage).Namespace!, () => UserHolder.Current != null);
    }

    private static string? EntityJsonConverter_CanWritePropertyRoute(PropertyRoute arg, ModifiableEntity? mod, SerializationMetadata? metadata)
    {
        var val = Validator.TryGetPropertyValidator(arg);

        if (val == null || mod == null)
            return null;

        if (val.IsPropertyReadonly(mod))
            return $"Property {arg} is readonly";

        return null;
    }

    public static EntityPackTS GetEntityPack(Entity entity)
    {
        var canExecutes = OperationLogic.ServiceCanExecute(entity);

        var result = new EntityPackTS(entity,
            canExecutes.ToDictionary(a => a.Key.Key, a => a.Value)
        );

        if (EntityPackTS.AddExtension != null)
            foreach (var action in EntityPackTS.AddExtension.GetInvocationListTyped())
            {
                try
                {
                    action(result);
                }
                catch (Exception) when (StartParameters.IgnoredDatabaseMismatches != null)
                {

                }
            }

        return result;
    }

    /// <summary>
    /// A secret in plain text is write-only for the API: it is never sent to the client, and receiving it empty keeps the stored value.
    /// Writing a new one (a value, or switching the source to plain text) needs SecretLogic.AllowWritingUnsafePlainText.
    /// SecretEmbedded.Key, the name of a configuration or vault reference, is not secret and travels normally.
    /// The client receives the virtual property hasUnsafeValue instead, to show whether a plain text secret is stored,
    /// and sends it as false to remove the stored secret (allowed without SecretLogic.AllowWritingUnsafePlainText).
    /// </summary>
    static void ConfigureSecretEmbedded()
    {
        var piValue = ReflectionTools.GetPropertyInfo((SecretEmbedded s) => s.UnsafeValue);
        var piSource = ReflectionTools.GetPropertyInfo((SecretEmbedded s) => s.Source);
        var pcs = WebEntityJsonConverterFactory.GetPropertyConverters(typeof(SecretEmbedded));
        var pc = pcs.GetOrThrow("unsafeValue");

        pcs.GetOrThrow("source").CustomReadJsonProperty = (ref Utf8JsonReader reader, ReadJsonPropertyContext ctx) =>
        {
            var sm = EntityJsonContext.CurrentSerializationPath!.CurrentSerializationMetadata();

            WebEntityJsonConverterFactory.AssertCanWrite(ctx.ParentPropertyRoute.Add(piSource), ctx.Entity, sm);

            var source = JsonSerializer.Deserialize<SecretSource>(ref reader, ctx.JsonSerializerOptions);

            var secret = (SecretEmbedded)ctx.Entity;

            if (source == secret.Source)
                return;

            if (source == SecretSource.UnsafePlainText && !SecretLogic.AllowWritingUnsafePlainText)
                throw new ApplicationException(SecretMessage.WritingSecretsInPlainTextIsNotAllowed.NiceToString());

            secret.Source = source;
        };

        pc.CustomWriteJsonProperty = (writer, ctx) => { }; //Never sent

        pcs.Add("hasUnsafeValue", new PropertyConverter
        {
            AvoidValidate = true,
            CustomWriteJsonProperty = (Utf8JsonWriter writer, WriteJsonPropertyContext ctx) =>
            {
                writer.WritePropertyName("hasUnsafeValue");
                writer.WriteBooleanValue(((SecretEmbedded)ctx.Entity).UnsafeValue.HasText());
            },
            CustomReadJsonProperty = (ref Utf8JsonReader reader, ReadJsonPropertyContext ctx) =>
            {
                //The value is a single token (true, false or null) already read: nothing to skip, and Skip() throws on a streamed body
                if (reader.TokenType != JsonTokenType.False)
                    return;

                var secret = (SecretEmbedded)ctx.Entity;
                if (secret.UnsafeValue == null)
                    return;

                var sm = EntityJsonContext.CurrentSerializationPath!.CurrentSerializationMetadata();

                WebEntityJsonConverterFactory.AssertCanWrite(ctx.ParentPropertyRoute.Add(piValue), ctx.Entity, sm);

                secret.UnsafeValue = null;
            },
        });

        pc.CustomReadJsonProperty = (ref Utf8JsonReader reader, ReadJsonPropertyContext ctx) =>
        {
            var sm = EntityJsonContext.CurrentSerializationPath!.CurrentSerializationMetadata();

            WebEntityJsonConverterFactory.AssertCanWrite(ctx.ParentPropertyRoute.Add(piValue), ctx.Entity, sm);

            var value = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();

            var secret = (SecretEmbedded)ctx.Entity;

            if (string.IsNullOrEmpty(value))
                return; //Keeps the stored value: PreSaving removes it when the source is not plain text

            if (!SecretLogic.AllowWritingUnsafePlainText)
                throw new ApplicationException(SecretMessage.WritingSecretsInPlainTextIsNotAllowed.NiceToString());

            secret.UnsafeValue = value;
        };
    }
}

public class WebEntityJsonConverterFactory : EntityJsonConverterFactory
{
    public override EntityJsonConverterStrategy Strategy => EntityJsonConverterStrategy.WebAPI;

    protected override PropertyRoute GetCurrentPropertyRouteAndMetadataEmbedded(EmbeddedEntity embedded)
    {
        var filterContext = SignumCurrentContextFilter.CurrentContext!;
        var controller = (ControllerActionDescriptor)filterContext.ActionDescriptor;
        var att =
            controller.MethodInfo.GetCustomAttribute<EmbeddedPropertyRouteAttributeBase>() ??
            controller.MethodInfo.DeclaringType!.GetCustomAttribute<EmbeddedPropertyRouteAttributeBase>() ??
            throw new InvalidOperationException(@$"Impossible to determine PropertyRoute for {embedded.GetType().Name}. 
        Consider adding someting like [EmbeddedPropertyRoute<T>] to your action or controller.
        Current action: {controller.MethodInfo.MethodSignature()}
        Current controller: {controller.MethodInfo.DeclaringType!.FullName}");

        return att.GetResolver().GetPropertyRoute(embedded, filterContext);
    }

    public override Type ResolveType(string typeStr, Type objectType, Func<string, Type>? parseType)
    {
        if (Reflector.CleanTypeName(objectType) == typeStr)
            return objectType;

        if (parseType != null)
            return parseType(typeStr);

        var type = ReflectionServer.TypesByName.Value.GetOrThrow(typeStr);

        if (type.IsEnum)
            type = EnumEntity.Generate(type);

        if (!objectType.IsAssignableFrom(type))
            throw new JsonException($"Type '{type.Name}' is not assignable to '{objectType.TypeName()}'");

        return type;
    }
}

public class EntityPackTS
{
    public Entity entity { get; set; }
    public Dictionary<string, string?> canExecute { get; set; }

    [JsonExtensionData]
    public Dictionary<string, object?> extension { get; set; } = new Dictionary<string, object?>();

    public static Action<EntityPackTS>? AddExtension;

    public EntityPackTS(Entity entity, Dictionary<string, string?> canExecute)
    {
        this.entity = entity;
        this.canExecute = canExecute;
    }
}

public abstract class EmbeddedPropertyRouteAttributeBase : Attribute
{
    public abstract IEmbeddedPropertyRouteResolver GetResolver();
}

[System.AttributeUsage(AttributeTargets.All, Inherited = false, AllowMultiple = true)]
public class EmbeddedPropertyRouteAttribute<T> : EmbeddedPropertyRouteAttributeBase
    where T : class, IEmbeddedPropertyRouteResolver, new()
{
    T? resolver;
    public override IEmbeddedPropertyRouteResolver GetResolver() => resolver ??= new();

    public EmbeddedPropertyRouteAttribute()
    {
    }
}

public interface IEmbeddedPropertyRouteResolver
{
    PropertyRoute GetPropertyRoute(EmbeddedEntity embedded, FilterContext filterContext);
}

public class WebServerBuilder
{
    public required WebApplication WebApplication { get; set; }
    public required string? MachineName { get; set; }
    public required string AuthTokenEncryptionKey { get; set; }
    public required CultureInfo DefaultCulture { get; set; }

    public HashSet<(Type type, string method)> LoadedModules = new HashSet<(Type type, string method)>();
    public bool AlreadyDefined(MethodBase? methodBase)
    {
        return !LoadedModules.Add((type: methodBase!.DeclaringType!, method: methodBase!.Name));
    }
}
