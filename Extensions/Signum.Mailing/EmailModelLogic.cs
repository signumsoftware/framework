using System.Globalization;
using Signum.Mailing.Templates;
using Signum.Engine.Sync;
using Signum.Templating;
using Signum.UserAssets;
using Signum.Authorization;
using System.Collections.Frozen;

namespace Signum.Mailing;

public interface IEmailModel
{
    ModifiableEntity UntypedEntity { get; }
    List<EmailOwnerRecipientData> GetRecipients();
    
    EmailOwnerData? GetFrom() { return null; }

    List<Filter> GetFilters(QueryDescription qd);
    Pagination GetPagination();
    List<Order> GetOrders(QueryDescription queryDescription);
}

public class EmailOwnerRecipientData
{
    public EmailOwnerRecipientData(EmailOwnerData ownerData)
    {
        this.OwnerData = ownerData;
    }

    public readonly EmailOwnerData OwnerData;
    public EmailRecipientKind Kind;
}

public abstract class EmailModel<T> : IEmailModel
    where T : ModifiableEntity
{
    public EmailModel(T entity)
    {
        this.Entity = entity;
    }

    public T Entity { get; set; }

    ModifiableEntity IEmailModel.UntypedEntity
    {
        get { return Entity; }
    }

    public virtual EmailOwnerData? GetFrom()
    {
        return null;
    }

    public virtual List<EmailOwnerRecipientData> GetRecipients()
    {
        return new List<EmailOwnerRecipientData>();
    }

    protected static List<EmailOwnerRecipientData> SendTo(EmailOwnerData ownerData)
    {
        return new List<EmailOwnerRecipientData> { new EmailOwnerRecipientData(ownerData) };
    }

    public virtual List<Filter> GetFilters(QueryDescription qd)
    {
        var imp = qd.Columns.SingleEx(a => a.IsEntity).Implementations!.Value;

        if (imp.IsByAll && typeof(Entity).IsAssignableFrom(typeof(T)) || imp.Types.Contains(typeof(T)))
            return new List<Filter>
            {
                new FilterCondition(QueryUtils.Parse("Entity", qd, 0), FilterOperation.EqualTo, ((Entity)(ModifiableEntity)Entity).ToLite())
            };

        throw new InvalidOperationException($"Since {typeof(T).Name} is not in {imp}, it's necessary to override ${nameof(GetFilters)} in ${this.GetType().Name}");
    }

    public virtual List<Order> GetOrders(QueryDescription qd)
    {
        return new List<Order>();
    }

    public virtual Pagination GetPagination()
    {
        return new Pagination.All();
    }
}

public class MultiEntityEmail : EmailModel<MultiEntityModel>
{
    public MultiEntityEmail(MultiEntityModel entity) : base(entity)
    {
    }

    public override List<Filter> GetFilters(QueryDescription qd)
    {
        return new List<Filter>
        {
            new FilterCondition(QueryUtils.Parse("Entity", qd, 0), FilterOperation.IsIn, this.Entity.Entities.ToList())
        };
    }
}

public class QueryEmail : EmailModel<QueryModel>
{
    public QueryEmail(QueryModel entity) : base(entity)
    {
    }

    public override List<Filter> GetFilters(QueryDescription qd)
    {
        return this.Entity.Filters;
    }

    public override Pagination GetPagination()
    {
        return this.Entity.Pagination;
    }

    public override List<Order> GetOrders(QueryDescription queryDescription)
    {
        return this.Entity.Orders;
    }
}

public static class EmailModelLogic
{
    class EmailModelInfo
    {
        readonly Type model;
        readonly object? explicitQueryName;

        //Null for EmailModels over a ModelEntity (or any type without a registered query),
        //the default EmailTemplate is then created with Query = null and renders only from the model.
        //Resolved lazily, so the EmailModel can be registered before the query of the entity.
        public object? QueryName => explicitQueryName ?? GetDefaultQueryName(model);

        public Func<EmailTemplateEntity>? DefaultTemplateConstructor;

        public EmailModelInfo(Type model, object? queryName)
        {
            this.model = model;
            this.explicitQueryName = queryName;
        }
    }

    static ResetLazy<FrozenDictionary<Lite<EmailModelEntity>, List<EmailTemplateEntity>>> EmailModelToTemplates = null!;
    static Dictionary<Type, EmailModelInfo> registeredModels = new Dictionary<Type, EmailModelInfo>();
    public static ResetLazy<FrozenDictionary<Type, EmailModelEntity>> TypeToEntity = null!;
    public static ResetLazy<FrozenDictionary<EmailModelEntity, Type>> EntityToType = null!;

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        sb.Schema.Generating += Schema_Generating;
        sb.Schema.Synchronizing += Schema_Synchronizing;
        sb.Include<EmailModelEntity>()
            .WithQuery(() => se => new
            {
                Entity = se,
                se.Id,
                se.ClassName,
            });

        UserAssetsImporter.Register<EmailTemplateEntity>("EmailTemplate", EmailTemplateOperation.Save);


        new Graph<EmailTemplateEntity>.ConstructFrom<EmailModelEntity>(EmailTemplateOperation.CreateEmailTemplateFromModel)
        {
            Construct = (se, _) => CreateDefaultTemplateInternal(se)
        }.Register();

        EmailModelToTemplates = sb.GlobalLazy(() => (
            from et in Database.Query<EmailTemplateEntity>()
            where et.Model != null
            select new { se = et.Model, et })
            .GroupToDictionary(pair => pair.se.ToLite(), pair => pair.et).ToFrozenDictionary(), 
            new InvalidateWith(typeof(EmailModelEntity), typeof(EmailTemplateEntity)));

        TypeToEntity = sb.GlobalLazy(() =>
        {
            var dbModels = Database.RetrieveAll<EmailModelEntity>();
            return EnumerableExtensions.JoinRelaxed(
                dbModels,
                registeredModels.Keys,
                entity => entity.ClassName,
                type => type.Name,
                (entity, type) => KeyValuePair.Create(type, entity),
                "caching " + nameof(EmailModelEntity))
                .ToFrozenDictionaryEx();
        }, new InvalidateWith(typeof(EmailModelEntity)));


        sb.Schema.Initializing += () => TypeToEntity.Load();

        EntityToType = sb.GlobalLazy(() => TypeToEntity.Value.Inverse().ToFrozenDictionaryEx(),
            new InvalidateWith(typeof(EmailModelEntity)));
    }

    static readonly string EmailModelReplacementKey = "EmailModel";

    static SqlPreCommand? Schema_Synchronizing(Replacements replacements)
    {
        Table table = Schema.Current.Table<EmailModelEntity>();

        Dictionary<string, EmailModelEntity> should = GenerateEmailModelEntities().ToDictionary(s => s.ClassName);
        Dictionary<string, EmailModelEntity> old = Administrator.TryRetrieveAll<EmailModelEntity>(replacements).ToDictionary(c =>
            c.ClassName);

        //EmailModels used to be keyed by full class name, migrate those without asking.
        foreach (var oldKey in old.Keys.Where(k => k.Contains('.')))
        {
            var className = oldKey.AfterLast('.');
            if (should.ContainsKey(className) && !old.ContainsKey(className))
                replacements.GetOrCreate(EmailModelReplacementKey)[oldKey] = className;
        }

        replacements.AskForReplacements(
            old.Keys.ToHashSet(),
            should.Keys.ToHashSet(), EmailModelReplacementKey);

        Dictionary<string, EmailModelEntity> current = replacements.ApplyReplacementsToOld(old, EmailModelReplacementKey);

        using (replacements.WithReplacedDatabaseName())
            return Synchronizer.SynchronizeScript(Spacing.Double, should, current,
                createNew: (tn, s) => table.InsertSqlSync(s),
                removeOld: (tn, c) => table.DeleteSqlSync(c, se => se.ClassName == c.ClassName),
                mergeBoth: (tn, s, c) =>
                {
                    var oldClassName = c.ClassName;
                    c.ClassName = s.ClassName;
                    return table.UpdateSqlSync(c, se => se.ClassName == oldClassName);
                });
    }

    public static void RegisterEmailModel<T>(Func<EmailTemplateEntity>? defaultTemplateConstructor, object? queryName = null)
      where T : IEmailModel
    {
        RegisterEmailModel(typeof(T), defaultTemplateConstructor, queryName);
    }

    public static void RegisterEmailModel(Type model, Func<EmailTemplateEntity>? defaultTemplateConstructor, object? queryName = null)
    {
        //EmailModels are keyed by class name, so the namespace can not be used to disambiguate.
        var repeated = registeredModels.Keys.FirstOrDefault(t => t != model && t.Name == model.Name);
        if (repeated != null)
            throw new InvalidOperationException($"There is already an EmailModel named {model.Name} ({repeated.FullName}), rename one of them or {model.FullName} will not be distinguishable");

        registeredModels[model] = new EmailModelInfo(model, queryName)
        {
            DefaultTemplateConstructor = defaultTemplateConstructor,
        };
    }

    //Only EmailModel<T> where T has a registered query gets an implicit queryName.
    //For an EmailModel over a ModelEntity there is nothing to query, so the template works only with the model.
    static object? GetDefaultQueryName(Type model)
    {
        var entityType = GetEntityType(model);

        return QueryLogic.Queries.QueryDefined(entityType) ? entityType : null;
    }

    public static Type GetEntityType(Type model)
    {
        var baseType = model.Follow(a => a.BaseType).FirstOrDefault(b => b.IsInstantiationOf(typeof(EmailModel<>)));

        if (baseType != null)
        {
            return baseType.GetGenericArguments()[0];
        }

        throw new InvalidOperationException("Unknown queryName from {0}, set the argument queryName in RegisterEmailModel".FormatWith(model.TypeName()));
    }

    internal static List<EmailModelEntity> GenerateEmailModelEntities()
    {
        var list = (from type in registeredModels.Keys
                    select new EmailModelEntity
                    {
                         ClassName = type.Name
                    }).ToList();
        return list;
    }

    static SqlPreCommand? Schema_Generating()
    {
        Table table = Schema.Current.Table<EmailModelEntity>();

        return (from ei in GenerateEmailModelEntities()
                select table.InsertSqlSync(ei)).Combine(Spacing.Simple);
    }


    public static EmailModelEntity GetEmailModelEntity<T>() where T : IEmailModel
    {
        return ToEmailModelEntity(typeof(T));
    }

    //className can also be a legacy full class name, from XMLs exported before EmailModels were keyed by class name
    public static EmailModelEntity GetEmailModelEntity(string className)
    {
        return TypeToEntity.Value.Where(x => x.Key.Name == className || x.Key.FullName == className).FirstOrDefault().Value;
    }

    public static EmailModelEntity ToEmailModelEntity(Type emailModelType)
    {
        return TypeToEntity.Value.GetOrThrow(emailModelType, "The EmailModel {0} was not registered");
    }

    public static Type ToType(this EmailModelEntity modelEntity)
    {
        return EntityToType.Value.GetOrThrow(modelEntity, "The EmailModel {0} was not registered");
    }

    public static IEnumerable<EmailMessageEntity> CreateEmailMessage(this IEmailModel emailModel, CultureInfo? cultureInfo = null)
    {
        if (emailModel.UntypedEntity == null)
            throw new InvalidOperationException("Entity property not set on EmailModel");

        using (emailModel.UntypedEntity is IEntity mod ? ExecutionMode.SetIsolation(mod) : null)
        {
            var emailModelEntity = ToEmailModelEntity(emailModel.GetType());
            var template = GetCurrentTemplate(emailModelEntity, emailModel.UntypedEntity as Entity);

            return EmailTemplateLogic.CreateEmailMessage(template.ToLite(), model: emailModel, cultureInfo: cultureInfo);
        }
    }

    public static EmailTemplateEntity GetCurrentTemplate<M>() where M : IEmailModel
    {
        var emailModelEntity = ToEmailModelEntity(typeof(M));

        return GetCurrentTemplate(emailModelEntity, null);
    }


    public static EmailTemplateEntity GetCurrentTemplate(EmailModelEntity emailModelEntity, Entity? entity)
    {
        var isAllowed = Schema.Current.GetInMemoryFilter<EmailTemplateEntity>(userInterface: false);

        var templates = EmailModelToTemplates.Value.TryGetC(emailModelEntity.ToLite()).EmptyIfNull();
        templates = templates.Where(isAllowed);

        if (templates.IsNullOrEmpty())
            return CreateDefaultEmailTemplate(emailModelEntity);
     
        return templates.Where(t => EmailTemplateLogic.IsApplicable(t, entity)).SingleEx(() => "Active EmailTemplates for EmailModel {0}".FormatWith(emailModelEntity));
    }

    public static EmailTemplateEntity CreateDefaultEmailTemplate(EmailModelEntity emailModelEntity, Action<EmailTemplateEntity>? completeContext = null)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<EmailTemplateEntity>())
        using (var tr = Transaction.ForceNew())
        {
            var template = CreateDefaultTemplateInternal(emailModelEntity);

            completeContext?.Invoke(template);
            template.Save();

            return tr.Commit(template);
        }
    }

    internal static EmailTemplateEntity CreateDefaultTemplateInternal(EmailModelEntity emailModel)
    {
        EmailModelInfo info = registeredModels.GetOrThrow(EntityToType.Value.GetOrThrow(emailModel));

        if (info.DefaultTemplateConstructor == null)
            throw new InvalidOperationException($"No EmailTemplate for {emailModel} found and DefaultTemplateConstructor = null");

        EmailTemplateEntity template = info.DefaultTemplateConstructor.Invoke();
        if (template.MasterTemplate == null)
            template.MasterTemplate = EmailMasterTemplateLogic.GetDefaultMasterTemplate();

        if (template.Name == null)
            template.Name = emailModel.ClassName;

        template.Model = emailModel;

        var queryName = info.QueryName;
        if (queryName != null)
        {
            template.Query = QueryLogic.GetQueryEntity(queryName);
            template.ParseData(QueryLogic.Queries.QueryDescription(queryName));
        }

        return template;
    }

    public static void GenerateAllTemplates()
    {
        foreach (var emailModelType in registeredModels.Keys)
        {
            var emailModelEntity = ToEmailModelEntity(emailModelType);

            var template = Database.Query<EmailTemplateEntity>().SingleOrDefaultEx(t => t.Model.Is(emailModelEntity));

            if (template == null)
            {
                template = CreateDefaultTemplateInternal(emailModelEntity);

                using (ExecutionMode.Global())
                using (OperationLogic.AllowSave<EmailTemplateEntity>())
                    template.Save();
            }
        }
    }

    public static bool RequiresExtraParameters(EmailModelEntity emailModelEntity)
    {
        return GetEntityConstructor(EntityToType.Value.GetOrThrow(emailModelEntity)) == null;
    }

    internal static bool HasDefaultTemplateConstructor(EmailModelEntity emailModelEntity)
    {
        EmailModelInfo info = registeredModels.GetOrThrow(emailModelEntity.ToType());
        
        return info.DefaultTemplateConstructor != null;
    }

    public static IEmailModel CreateModel(EmailModelEntity model, ModifiableEntity? entity)
    {
        try
        {
            return (IEmailModel)EmailModelLogic.GetEntityConstructor(model.ToType())!.Invoke(new[] { entity });
        }
        catch (TargetInvocationException e)
        {
            e.InnerException!.PreserveStackTrace();

            throw e.InnerException!;
        }
    }

    public static ConstructorInfo? GetEntityConstructor(Type emailModel)
    {
        var entityType = GetEntityType(emailModel);

        return (from ci in emailModel.GetConstructors()
                let pi = ci.GetParameters().Only()
                where pi != null && pi.ParameterType == entityType
                select ci).SingleOrDefaultEx();            
    }
}
