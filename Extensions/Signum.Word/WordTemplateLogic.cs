using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Signum.Engine.Sync;
using Signum.Files;
using Signum.Mailing.Templates;
using Signum.Templating;
using Signum.UserAssets;
using Signum.UserAssets.Queries;
using Signum.UserAssets.QueryTokens;
using Signum.UserAssets.TokenMigrations;
using Signum.Utilities.DataStructures;
using Signum.Word.Spreedsheet;
using System.Collections.Frozen;
using System.Data;
using System.Globalization;
using System.IO;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Signum.Word;


public interface IWordDataTableProvider
{
    string? Validate(string suffix, WordTemplateEntity template);
    DataTable GetDataTable(string suffix, WordTemplateLogic.WordContext context, out Dictionary<string, string>? overridenColors);
}

public static class WordTemplateLogic
{
    public static bool AvoidSynchronize = false;

    public static ResetLazy<FrozenDictionary<Lite<WordTemplateEntity>, WordTemplateEntity>> WordTemplatesLazy = null!;

    public static ResetLazy<FrozenDictionary<object, List<WordTemplateEntity>>> TemplatesByQueryName = null!;
    public static ResetLazy<FrozenDictionary<Type, List<WordTemplateEntity>>> TemplatesByEntityType = null!;

    public static Dictionary<WordTransformerSymbol, Action<WordContext, OpenXmlPackage>> Transformers = new Dictionary<WordTransformerSymbol, Action<WordContext, OpenXmlPackage>>();
    public static Dictionary<WordConverterSymbol, Func<WordContext, byte[], byte[]>> Converters = new Dictionary<WordConverterSymbol, Func<WordContext, byte[], byte[]>>();

    public static Dictionary<string, IWordDataTableProvider> ToDataTableProviders = new Dictionary<string, IWordDataTableProvider>();

    public static Func<Entity?, CultureInfo>? GetCultureInfo;


    [AutoExpressionField]
    public static WordTemplateEntity WordTemplate(this FileEntity file) => As.Expression(() => Database.Query<WordTemplateEntity>().SingleEx(wt => wt.Template.Is(file)));

    [AutoExpressionField]
    public static IQueryable<WordTemplateEntity> WordTemplates(this WordModelEntity e) => 
        As.Expression(() => Database.Query<WordTemplateEntity>().Where(a => a.Model.Is(e)));

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        TemplatingLogic.Start(sb);

        sb.Include<WordTemplateEntity>()
            .WithQuery(() => e => new
            {
                Entity = e,
                e.Id,
                e.Name,
                e.Query,
                e.Culture,
                e.Template!.Entity.FileName
            });

        new Graph<WordTemplateEntity>.Execute(WordTemplateOperation.Save)
        {
            CanBeNew = true,
            CanBeModified = true,
            Execute = (wt, _) => {
                if (!wt.IsNew)
                {
                    var oldFile = wt.InDB(t => t.Template);
                    if (oldFile != null && !wt.Template.Is(oldFile))
                        Transaction.PreRealCommit += dic => oldFile.Delete();
                }
            },
        }.Register();

        new Graph<WordTemplateEntity>.Delete(WordTemplateOperation.Delete)
        {
            Delete = (e, _) => e.Delete(),
        }.Register();

        sb.Schema.EntityEvents<WordTemplateEntity>().Retrieved += WordTemplateLogic_Retrieved;
        sb.Schema.EntityEvents<QueryEntity>().PreDeleteSqlSync += WordTemplateLogic_PreDeleteSqlSync;

        UserAssetsImporter.Register<WordTemplateEntity>("WordTemplate", WordTemplateOperation.Save);
        PermissionLogic.RegisterPermissions(WordTemplatePermission.GenerateReport);

        WordModelLogic.Start(sb);

        SymbolLogic<WordTransformerSymbol>.Start(sb, () => Transformers.Keys.ToHashSet());
        SymbolLogic<WordConverterSymbol>.Start(sb, () => Converters.Keys.ToHashSet());

        sb.Include<WordTransformerSymbol>()
            .WithQuery(() => f => new
            {
                Entity = f,
                f.Key
            });

        sb.Include<WordConverterSymbol>()
            .WithQuery(() => f => new
            {
                Entity = f,
                f.Key
            });


        sb.Schema.EntityEvents<WordModelEntity>().PreDeleteSqlSync += e =>
            Administrator.UnsafeDeletePreCommand(Database.Query<WordTemplateEntity>()
                .Where(a => a.Model.Is(e)));

        ToDataTableProviders.Add("Model", new ModelDataTableProvider());
        ToDataTableProviders.Add("UserQuery", new UserQueryDataTableProvider());
        ToDataTableProviders.Add("UserChart", new UserChartDataTableProvider());

        QueryLogic.Expressions.Register((WordModelEntity e) => e.WordTemplates(), () => typeof(WordTemplateEntity).NiceName());


        new Graph<WordTemplateEntity>.Execute(WordTemplateOperation.CreateWordReport)
        {
            ForReadonlyEntity = true,
            CanExecute = et =>
            {
                if (et.Model != null && WordModelLogic.RequiresExtraParameters(et.Model))
                    return WordTemplateMessage._01RequiresExtraParameters.NiceToString(typeof(WordModelEntity).NiceName(), et.Model);

                return null;
            },
            Execute = (et, args) =>
            {
                throw new InvalidOperationException("UI-only operation");
            }
        }.Register();

        WordTemplatesLazy = sb.GlobalLazy(() => Database.Query<WordTemplateEntity>()
           .ToFrozenDictionaryEx(et => et.ToLite()), new InvalidateWith(typeof(WordTemplateEntity)));



        TemplatesByQueryName = sb.GlobalLazy(() =>
        {
            return WordTemplatesLazy.Value.Values.Where(a => a.Query != null).SelectCatch(w => KeyValuePair.Create(w.Query!.ToQueryName(), w)).GroupToDictionary().ToFrozenDictionaryEx();
        }, new InvalidateWith(typeof(WordTemplateEntity)));

        TemplatesByEntityType = sb.GlobalLazy(() =>
        {
            return (from pair in WordTemplatesLazy.Value.Values.Where(a => a.Query != null)
                    .SelectCatch(wr => new { wr, imp = QueryLogic.Queries.GetEntityImplementations(wr.Query!.ToQueryName()) })
                    where !pair.imp.IsByAll
                    from t in pair.imp.Types
                    select KeyValuePair.Create(t, pair.wr))
                    .GroupToDictionary()
                    .ToFrozenDictionaryEx();
        }, new InvalidateWith(typeof(WordTemplateEntity)));

        TokenMigrationLogic.TokenSynchronizing += TokenMigration_Sync;

        Validator.PropertyValidator((WordTemplateEntity e) => e.Template).StaticPropertyValidation += ValidateTemplate;
        Validator.PropertyValidator((WordTemplateEntity e) => e.FileName).StaticPropertyValidation += ValidateFileName;

        if (sb.WebServerBuilder != null)
            WordServer.Start(sb.WebServerBuilder);
    }

    private static SqlPreCommand? WordTemplateLogic_PreDeleteSqlSync(QueryEntity query)
    {
        var delete = Administrator.UnsafeDeletePreCommand(Database.Query<WordTemplateEntity>().Where(a => a.Query.Is(query)));
        if(delete != null && SafeConsole.Ask($"Delete WordTemplates for query {query}?"))
            return delete;
        return null;
    }

    private static void WordTemplateLogic_Retrieved(WordTemplateEntity template, PostRetrievingContext ctx)
    {
        ParseData(template);
    }

    public static WordTemplateEntity ParseData(this WordTemplateEntity template)
    {
        object? queryName = template.Query?.ToQueryNameCatch();
        if (queryName != null)
        {
            QueryDescription description = QueryLogic.Queries.QueryDescription(queryName);

            template.ParseData(description);
        }

        return template;
    }

    public static Dictionary<Type, WordTemplateVisibleOn> VisibleOnDictionary = new Dictionary<Type, WordTemplateVisibleOn>()
    {
        { typeof(MultiEntityModel), WordTemplateVisibleOn.Single | WordTemplateVisibleOn.Multiple},
        { typeof(QueryModel), WordTemplateVisibleOn.Single | WordTemplateVisibleOn.Multiple| WordTemplateVisibleOn.Query},
    };

    public static bool IsVisible(WordTemplateEntity wt, WordTemplateVisibleOn visibleOn)
    {
        if (wt.Model == null)
            return visibleOn == WordTemplateVisibleOn.Single;

        if (WordModelLogic.HasDefaultTemplateConstructor(wt.Model))
            return false;

        var entityType = WordModelLogic.GetEntityType(wt.Model.ToType());

        if (entityType.IsEntity())
            return visibleOn == WordTemplateVisibleOn.Single;

        var should = VisibleOnDictionary.TryGet(entityType, WordTemplateVisibleOn.Single);

        return ((should & visibleOn) != 0);
    }

    /// <summary>
    /// Extension point to decide in code whether a template is offered / used for an entity (the entity is null in a search control without selection).
    /// Replaces the C# script that could be written in the template (TemplateApplicableEval), removed because it compiled and ran code stored in the database.
    /// Combine with the previous value to keep the conditions of other modules:
    /// <code>var prev = WordTemplateLogic.IsApplicable; WordTemplateLogic.IsApplicable = (t, e) => prev(t, e) &amp;&amp; ...;</code>
    /// </summary>
    public static Func<WordTemplateEntity, Entity?, bool> IsApplicable = (template, entity) => true;

    public static List<Lite<WordTemplateEntity>> GetApplicableWordTemplates(object queryName, Entity? entity, WordTemplateVisibleOn visibleOn)
    {
        var isAllowed = Schema.Current.GetInMemoryFilter<WordTemplateEntity>(userInterface: false);
        return TemplatesByQueryName.Value.TryGetC(queryName).EmptyIfNull()
            .Where(a => isAllowed(a) && IsVisible(a, visibleOn))
            .Where(a => IsApplicable(a, entity))
            .Select(a => a.ToLite())
            .ToList();
    }

    public static void RegisterTransformer(WordTransformerSymbol transformerSymbol, Action<WordContext, OpenXmlPackage> transformer)
    {
        if (transformerSymbol == null)
            throw AutoInitAttribute.ArgumentNullException(typeof(WordTransformerSymbol), nameof(transformerSymbol));

        Transformers.Add(transformerSymbol, transformer);
    }

    public class WordContext
    {
        public WordTemplateEntity Template;
        public Entity? Entity;
        public IWordModel? Model;

        public WordContext(WordTemplateEntity template, Entity? entity, IWordModel? model)
        {
            Template = template;
            Entity = entity;
            Model = model;
        }

        public Entity? GetEntity() => Entity ?? Model?.UntypedEntity as Entity;
    }

    public static void RegisterConverter(WordConverterSymbol converterSymbol, Func<WordContext, byte[], byte[]> converter)
    {
        if (converterSymbol == null)
            throw new ArgumentNullException(nameof(converterSymbol));

        Converters.Add(converterSymbol, converter);
    }

    static string? ValidateTemplate(WordTemplateEntity template, PropertyInfo pi)
    {
        if (template.Template == null || template.DisableValidation)
            return null;

        using (template.DisableAuthorization ? ExecutionMode.Global() : null)
        {
            var queryName = template.Query?.ToQueryName();
            QueryDescription? qd = queryName == null ? null : QueryLogic.Queries.QueryDescription(queryName);

            WordTemplateParser? parser = null;
            try
            {
                template.ProcessOpenXmlPackage(document =>
                {
                    Dump(document, "0.Original.txt");

                    parser = new WordTemplateParser(document, template, qd, template.Model?.ToType());
                    parser.ParseDocument(); Dump(document, "1.Match.txt");
                    parser.CreateNodes(); Dump(document, "2.BaseNode.txt");
                    parser.AssertClean();

                 
                });
            }
            catch (Exception e)
            {
                return "\n".Combine(parser?.Errors.ToString(e => e.Message, "\n"), e.GetType().Name + ": " + e.Message);
            }

            if (parser!.Errors.IsEmpty())
                return null;

            return parser.Errors.ToString(e => e.Message, "\n"); ;
        }
    }

    static string? ValidateFileName(WordTemplateEntity template, PropertyInfo pi)
    {
        if (template.FileName == null)
            return null;

        using (template.DisableAuthorization ? ExecutionMode.Global() : null)
        {
            var queryName = template.Query?.ToQueryName();
            QueryDescription? qd = queryName == null ? null : QueryLogic.Queries.QueryDescription(queryName);

            TextTemplateParser.TryParse(template.FileName, qd, template.Model?.ToType(), out var errors);

            return errors.DefaultToNull();
        }
    }

    public class FileNameBox
    {
        public string? FileName { get; set; }
    }

    public static FileContent CreateReportFileContent(this Lite<WordTemplateEntity> liteTemplate, ModifiableEntity? modifiableEntity = null, IWordModel? model = null, bool avoidConversion = false)
    {
        var box = new FileNameBox { FileName = null  };
        var bytes = liteTemplate.GetFromCache().CreateReport(modifiableEntity, model, avoidConversion, box);
        return new FileContent(box.FileName!, bytes);
    }

    public static byte[] CreateReport(this Lite<WordTemplateEntity> liteTemplate, ModifiableEntity? modifiableEntity = null, IWordModel? model = null, bool avoidConversion = false, FileNameBox? fileNameBox = null)
    {
        return liteTemplate.GetFromCache().CreateReport(modifiableEntity, model, avoidConversion, fileNameBox);
    }

    public static WordTemplateEntity GetFromCache(this Lite<WordTemplateEntity> liteTemplate)
    {
        WordTemplateEntity template = WordTemplatesLazy.Value.GetOrThrow(liteTemplate, "Word report template {0} not in cache".FormatWith(liteTemplate));

        return template;
    }

    public static FileContent CreateReportFileContent(this WordTemplateEntity template, ModifiableEntity? modifiableEntity = null, IWordModel? model = null, bool avoidConversion = false)
    {
        var box = new FileNameBox { FileName = null };
        var bytes = template.CreateReport(modifiableEntity, model, avoidConversion, box);
        return new FileContent(box.FileName!, bytes);
    }

    public static string? DumpFileFolder = null;
    public static byte[] CreateReport(this WordTemplateEntity template, ModifiableEntity? modifiableEntity = null, IWordModel? model = null, bool avoidConversion = false, FileNameBox? fileNameBox = null)
    {
        using (HeavyProfiler.Log("CreateReport", () => $"{template.Name} {modifiableEntity?.ToString()} {model?.UntypedEntity.ToString()}"))
        {
            try
            {
                WordTemplatePermission.GenerateReport.AssertAuthorized();

                Entity? entity = null;
                if (template.Model != null)
                {
                    if (model == null)
                        model = WordModelLogic.CreateDefaultWordModel(template.Model, modifiableEntity);
                    else if (template.Model.ToType() != model.GetType())
                        throw new ArgumentException("model should be a {0} instead of {1}".FormatWith(template.Model.ClassName, model.GetType().FullName));
                }
                else
                {
                    entity = modifiableEntity as Entity ?? throw new InvalidOperationException("Model should be an Entity");
                }
                
                using (template.DisableAuthorization ? ExecutionMode.Global() : null)
                using (CultureInfoUtils.ChangeBothCultures(template.Culture.ToCultureInfo()))
                {
                    var queryName = template.Query?.ToQueryName();
                    QueryDescription? qd = queryName == null ? null : QueryLogic.Queries.QueryDescription(queryName);

                    using (var p = HeavyProfiler.Log("ProcessOpenXmlPackage"))
                    {
                        var array = template.ProcessOpenXmlPackage(document =>
                        {
                            Dump(document, "0.Original.txt");

                            var parser = new WordTemplateParser(document, template, qd, template.Model?.ToType());
                            p.Switch("ParseDocument");
                            parser.ParseDocument(); Dump(document, "1.Match.txt");

                            p.Switch("CreateNodes");
                            parser.CreateNodes(); Dump(document, "2.BaseNode.txt");

                            p.Switch("AssertClean");
                            parser.AssertClean();

                            if (parser.Errors.Any())
                                throw new InvalidOperationException("Error in template {0}:\n".FormatWith(template) + parser.Errors.ToString(e => e.Message, "\n"));

                            var parsedFileName = fileNameBox != null ? TextTemplateParser.Parse(template.FileName, qd, template.Model?.ToType()) : null;

                            var renderer = new WordTemplateRenderer(document, qd, template.Culture.ToCultureInfo(), template, model, entity, parsedFileName);

                            if (qd != null)
                            {
                                p.Switch("MakeQuery");
                                renderer.ExecuteQuery();
                            }

                            p.Switch("RenderNodes");
                            renderer.RenderNodes(); Dump(document, "3.Replaced.txt");

                            p.Switch("AssertClean");
                            renderer.AssertClean();

                            if (document is SpreadsheetDocument ssd && ssd.WorkbookPart is { } workbookPart)
                            {
                                p.Switch("FinalizeSpreadsheet");
                                SpreadsheetUtils.Finalize(workbookPart, parser.SpreadsheetForeachBlocks); Dump(document, "3b.Spreadsheet.txt");
                            }

                            p.Switch("FixDocument");
                            FixDocument(document); Dump(document, "4.Fixed.txt");

                            if (fileNameBox != null)
                            {
                                p.Switch("RenderFileName");
                                fileNameBox.FileName = renderer.RenderFileName();
                            }

                            if (template.WordTransformer != null)
                            {
                                p.Switch("WordTransformer");
                                Transformers.GetOrThrow(template.WordTransformer)(new WordContext(template, entity, model), document);
                            }
                        });

                        if (!avoidConversion && template.WordConverter != null)
                        {
                            p.Switch("WordConverter");
                            array = Converters.GetOrThrow(template.WordConverter)(new WordContext(template, entity, model), array);
                        }

                        return array;
                    }
                }
            }
            catch (Exception e)
            {
                e.Data["WordTemplate"] = template.ToLite();
                e.Data["ModifiableEntity"] = modifiableEntity;
                e.Data["Model"] = model;
                throw;
            }
        }
    }

    private static void FixDocument(OpenXmlPackage document)
    {
        foreach (var root in document.AllRootElements())
        {
            foreach (var cell in root.Descendants<W.TableCell>().ToList())
            {
                if (!cell.ChildElements.Any(c => !(c is W.TableCellProperties)))
                    cell.AppendChild(new W.Paragraph());
            }
        }
    }

    private static void Dump(OpenXmlPackage document, string fileName)
    {
        if (DumpFileFolder == null)
            return;

        if (!Directory.Exists(DumpFileFolder))
            Directory.CreateDirectory(DumpFileFolder);

        foreach (var part in AllParts(document).Where(p => p.RootElement != null))
        {
            string fullFileName = Path.Combine(DumpFileFolder, part.Uri.ToString().Replace("/", "_") + "." + fileName);

            File.WriteAllText(fullFileName, part.RootElement!.NiceToString());
        }
    }

    internal static void TokenMigration_Sync(TokenSyncContext ctx)
    {
        if (AvoidSynchronize)
            return;

        QueryLogic.AssertLoaded();
        TypeLogic.AssertLoaded();

        var sd = new StringDistance();
        var wordTemplates = Database.Query<WordTemplateEntity>().ToList();

        WordModelLogic.WordModelTypeToEntity.Load(); //To avoid N exceptions

        foreach (var wt in wordTemplates)
            SynchronizeWordTemplate(ctx, wt, sd);
    }

    internal static void SynchronizeWordTemplate(TokenSyncContext ctx, WordTemplateEntity wt, StringDistance sd)
    {
        if (ctx.Mode == TokenSyncMode.Apply && ctx.IsKnownAction(wt, out var preAction))
        {
            try
            {
                switch (preAction)
                {
                    case UserAssetEntityActionType.Skip: SkipWordTemplate(ctx, wt); return;
                    case UserAssetEntityActionType.Delete: DeleteWordTemplateAndFile(ctx, wt); return;
                    case UserAssetEntityActionType.Regenerate: RegenerateWordTemplateAndFile(ctx, wt); return;
                }
            }
            catch (Exception ex) { ctx.LogError(wt, ex); return; }
        }

        Console.Write(".");

        try
        {
            var queryName = wt.Query?.ToQueryName();
            var qd = queryName == null ? null : QueryLogic.Queries.QueryDescription(queryName);
            var file = wt.Template.RetrieveAndRemember();
            var changes = new List<string>();
            bool fileTouched = false;
            bool entityTouched = false;

            using (DelayedConsole.Delay(() => SafeConsole.WriteLineColor(ConsoleColor.White, "WordTemplate: " + wt.Name)))
            using (DelayedConsole.Delay(() => Console.WriteLine(" Query: " + (wt.Query?.Key ?? "-"))))
            {
                try
                {
                    var sc = new TemplateSynchronizationContext(wt, ctx, sd, qd, wt.Model?.ToType());

                    var bytes = wt.ProcessOpenXmlPackage(document =>
                    {
                        Dump(document, "0.Original.txt");

                        var parser = new WordTemplateParser(document, wt, qd, wt.Model?.ToType());
                        parser.ParseDocument(); Dump(document, "1.Match.txt");
                        parser.CreateNodes(); Dump(document, "2.BaseNode.txt");
                        parser.AssertClean();

                        foreach (var root in document.AllRootElements())
                        {
                            foreach (var node in root.Descendants<BaseNode>().ToList())
                                node.Synchronize(sc);
                        }

                        if (sc.HasChanges)
                        {
                            Dump(document, "3.Synchronized.txt");
                            foreach (var root in document.AllRootElements())
                            {
                                var variables = new ScopedDictionary<string, ValueProviderBase>(null);
                                foreach (var node in root.Descendants<BaseNode>().ToList())
                                    node.RenderTemplate(variables);
                            }
                            Dump(document, "4.Rendered.txt");
                        }
                    });

                    if (sc.HasChanges)
                    {
                        file.AllowChange = true;
                        file.BinaryFile = bytes;
                        fileTouched = true;
                        changes.Add("document tokens rewritten");
                    }
                }
                catch (TemplateSyncException ex)
                {
                    switch (ex.Result)
                    {
                        case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                        case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                        case FixTokenResult.RegenerateEntity: RegenerateWordTemplateAndFile(ctx, wt); return;
                        default: throw new InvalidOperationException("Unexpected {0}".FormatWith(ex.Result));
                    }
                }

                if (qd != null)
                {
                    if (wt.Filters.Any())
                    {
                        using (DelayedConsole.Delay(() => Console.WriteLine(" Filters:")))
                        {
                            foreach (var item in wt.Filters.ToList())
                            {
                                QueryTokenEmbedded token = item.Token!;
                                var r = QueryTokenSynchronizer.FixToken(ctx, ref token, qd, SubTokensOptions.CanElement, " Filters", allowRemoveToken: false, allowReCreate: wt.Model != null);
                                switch (r)
                                {
                                    case FixTokenResult.Nothing: break;
                                    case FixTokenResult.RemoveToken: wt.Filters.Remove(item); entityTouched = true; changes.Add("filter removed"); break;
                                    case FixTokenResult.Fix: item.Token = token; entityTouched = true; changes.Add("filter -> " + token.TokenString); break;
                                    case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                                    case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                                    case FixTokenResult.RegenerateEntity: RegenerateWordTemplateAndFile(ctx, wt); return;
                                }
                            }
                        }
                    }

                    if (wt.Orders.Any())
                    {
                        using (DelayedConsole.Delay(() => Console.WriteLine(" Orders:")))
                        {
                            foreach (var item in wt.Orders.ToList())
                            {
                                QueryTokenEmbedded token = item.Token!;
                                var r = QueryTokenSynchronizer.FixToken(ctx, ref token, qd, SubTokensOptions.CanElement, " Orders", allowRemoveToken: false, allowReCreate: wt.Model != null);
                                switch (r)
                                {
                                    case FixTokenResult.Nothing: break;
                                    case FixTokenResult.RemoveToken: wt.Orders.Remove(item); entityTouched = true; changes.Add("order removed"); break;
                                    case FixTokenResult.Fix: item.Token = token; entityTouched = true; changes.Add("order -> " + token.TokenString); break;
                                    case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                                    case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                                    case FixTokenResult.RegenerateEntity: RegenerateWordTemplateAndFile(ctx, wt); return;
                                }
                            }
                        }
                    }

                    var modelType = wt.Model == null ? null : wt.Model?.ToType();

                    foreach (var item in wt.Filters.Where(f => !f.IsGroup).ToList())
                    {
                    retry:
                        string? val = item.ValueString;
                        switch (QueryTokenSynchronizer.FixValue(ctx, wt.Query!.Key, item.Token!.TokenString, item.Token!.Token.Type, ref val, allowRemoveToken: true, isListOrPair: item.Operation!.Value.IsListOrPair(), fixInstead: true, modelType))
                        {
                            case FixTokenResult.Nothing: break;
                            case FixTokenResult.RemoveToken: wt.Filters.Remove(item); entityTouched = true; changes.Add("filter value removed"); break;
                            case FixTokenResult.Fix: item.ValueString = val; entityTouched = true; changes.Add("filter value -> " + val); goto retry;
                            case FixTokenResult.FixTokenInstead:
                                QueryTokenEmbedded itoken = item.Token;
                                switch (QueryTokenSynchronizer.FixToken(ctx, ref itoken, qd, SubTokensOptions.CanAnyAll | SubTokensOptions.CanElement | SubTokensOptions.CanAggregate,
                                    " {0} {1}".FormatWith(item.Operation, item.ValueString), allowRemoveToken: true, allowReCreate: false, forceChange: true))
                                {
                                    case FixTokenResult.Nothing: break;
                                    case FixTokenResult.RemoveToken: wt.Filters.Remove(item); entityTouched = true; changes.Add("filter removed"); break;
                                    case FixTokenResult.Fix: item.Token = itoken; entityTouched = true; changes.Add("filter -> " + itoken.TokenString); goto retry;
                                    case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                                    case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                                }
                                break;

                            case FixTokenResult.FixOperationInstead:
                                var newOperation = SafeConsole.AskMultiLine($"New filter operation for: {item.Token} {item.Operation} {item.ValueString}?", EnumEntity.GetValues(typeof(FilterOperation)).Select(a => a.ToString()).ToArray());
                                if (newOperation != null) { item.Operation = Enum.Parse<FilterOperation>(newOperation); entityTouched = true; changes.Add("filter operation -> " + newOperation); }
                                goto retry;
                            case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                            case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                        }
                    }
                }

                try
                {
                    var sc = new TemplateSynchronizationContext(wt, ctx, sd, qd, wt.Model?.ToType());
                    var newFileName = TextTemplateParser.Synchronize(wt.FileName, sc);
                    if (newFileName != wt.FileName)
                    {
                        wt.FileName = newFileName;
                        entityTouched = true;
                        changes.Add("FileName -> " + newFileName);
                    }
                }
                catch (TemplateSyncException ex)
                {
                    switch (ex.Result)
                    {
                        case FixTokenResult.SkipEntity: SkipWordTemplate(ctx, wt); return;
                        case FixTokenResult.DeleteEntity: DeleteWordTemplateAndFile(ctx, wt); return;
                        case FixTokenResult.RegenerateEntity: RegenerateWordTemplateAndFile(ctx, wt); return;
                        default: throw new UnexpectedValueException(ex.Result);
                    }
                }

                if (!entityTouched && !fileTouched)
                    return;

                if (ctx.Mode == TokenSyncMode.Apply)
                {
                    try
                    {
                        SaveWordTemplate(wt, file, fileTouched, entityTouched);
                    }
                    catch (Exception ex) { ctx.LogError(wt, ex); }
                }
            }
        }
        catch (Exception ex)
        {
            ctx.LogError(wt, ex);
        }
    }

    /// <summary>
    /// Records or replays a Skip decision on <paramref name="wt"/>. In Record mode appends the action
    /// into <see cref="TokenSyncContext.Recording"/>; in Apply mode there's no DB side-effect (the
    /// entity is left untouched). Either way the report carries the action so the operator log shows
    /// it in the right colour.
    /// </summary>
    static void SkipWordTemplate(TokenSyncContext ctx, WordTemplateEntity wt)
    {
        if (ctx.Mode == TokenSyncMode.Record)
            ctx.AddUserAssetAction(wt, UserAssetEntityActionType.Skip);
    }

    /// <summary>
    /// Records or executes a Delete on <paramref name="wt"/> and its FileEntity. The Apply path
    /// owns its own transaction so the caller doesn't need to wrap it.
    /// </summary>
    static void DeleteWordTemplateAndFile(TokenSyncContext ctx, WordTemplateEntity wt)
    {
        if (ctx.Mode == TokenSyncMode.Record)
        {
            ctx.AddUserAssetAction(wt, UserAssetEntityActionType.Delete);
        }
        else
        {
            using (var tr = Transaction.ForceNew())
            {
                var file = wt.Template.RetrieveAndRemember();
                wt.Delete();
                file.Delete();
                tr.Commit();
            }
        }
    }

    /// <summary>
    /// Records or executes a Regenerate: rebuilds the docx + FileEntity contents from the
    /// WordModel's default template. Apply owns its own transaction.
    /// </summary>
    static void RegenerateWordTemplateAndFile(TokenSyncContext ctx, WordTemplateEntity wt)
    {
        if (ctx.Mode == TokenSyncMode.Record)
        {
            ctx.AddUserAssetAction(wt, UserAssetEntityActionType.Regenerate);
            return;
        }

        if (wt.Model == null)
            return;

        var newTemplate = WordModelLogic.CreateDefaultTemplate(wt.Model);
        if (newTemplate == null)
            return;

        using (var tr = Transaction.ForceNew())
        {
            var file = wt.Template.RetrieveAndRemember();
            using (file.AllowChanges())
            {
                file.BinaryFile = newTemplate.Template.Entity.BinaryFile;
                file.FileName = newTemplate.Template.Entity.FileName;
                file.Save();
            }
            wt.Save();
            tr.Commit();
        }
    }

    /// <summary>
    /// Persists pending file/entity changes in a single transaction. Caller pre-loaded
    /// <paramref name="file"/> via <c>wt.Template.RetrieveAndRemember()</c>.
    /// </summary>
    static void SaveWordTemplate(WordTemplateEntity wt, FileEntity file, bool fileTouched, bool entityTouched)
    {
        using (var tr = Transaction.ForceNew())
        {
            if (fileTouched) file.Save();
            using (OperationLogic.AllowSave<WordTemplateEntity>())
                if (entityTouched) wt.Save();
            tr.Commit();
        }
    }

    public static byte[] ProcessOpenXmlPackage(this WordTemplateEntity template, Action<OpenXmlPackage> processPackage)
    {
        var file = template.Template.RetrieveAndRemember();

        using (var memory = new MemoryStream())
        {
            memory.WriteAllBytes(file.BinaryFile);

            var ext = Path.GetExtension(file.FileName).ToLower();

            var document = 
                ext == ".docx" ? (OpenXmlPackage)WordprocessingDocument.Open(memory, true) :
                ext == ".pptx" ? (OpenXmlPackage)PresentationDocument.Open(memory, true) :
                ext == ".xlsx" ? (OpenXmlPackage)SpreadsheetDocument.Open(memory, true) :
                throw new InvalidOperationException("Extension '{0}' not supported".FormatWith(ext));

            using (document)
            {
                processPackage(document);
            }

            return memory.ToArray();
        }
    }
    
    public static bool Regenerate(WordTemplateEntity wt)
    {
        var newTemplate = wt.Model == null ? null : WordModelLogic.CreateDefaultTemplate(wt.Model);
        if (newTemplate == null)
            return false;

        var file = wt.Template.RetrieveAndRemember();

        var newFile = newTemplate.Template.Entity;

        newTemplate.SetId(wt.IdOrNull);
        newTemplate.SetIsNew(false);
        newTemplate.Ticks = wt.Ticks;

        //The file is immutable: an unchanged one is kept, a changed one is saved as a new file
        if (file.FileName == newFile.FileName && file.BinaryFile.AsSpan().SequenceEqual(newFile.BinaryFile))
            newTemplate.Template = wt.Template;

        if (GraphExplorer.IsGraphModified(newTemplate))
        {
            newTemplate.Save();
            return true;
        }
        return false;
    }

    public static IEnumerable<OpenXmlPartRootElement> AllRootElements(this OpenXmlPartContainer document)
    {
        return AllParts(document).Select(p => p.RootElement).NotNull();
    }

    public static IEnumerable<OpenXmlPart> AllParts(this OpenXmlPartContainer container)
    {
        var roots = container.Parts.Select(a => a.OpenXmlPart);
        var result = DirectedGraph<OpenXmlPart>.Generate(roots, c => c.Parts.Select(a => a.OpenXmlPart));
        return result;
    }

    public static void GenerateDefaultTemplates()
    {
        var wordModels = Database.Query<WordModelEntity>().Where(se => !se.WordTemplates().Any()).ToList();

        List<string> exceptions = new List<string>();

        foreach (var se in wordModels)
        {
            try
            {
                var defaultTemplate = WordModelLogic.CreateDefaultTemplate(se);
                if (defaultTemplate != null)
                    defaultTemplate.Save();
            }
            catch (Exception ex)
            {
                exceptions.Add("{0} in {1}:\n{2}".FormatWith(ex.GetType().Name, se.ClassName, ex.Message.Indent(4)));
            }
        }

        if (exceptions.Any())
            throw new Exception(exceptions.ToString("\n\n"));
    }

    public static void OverrideWordTemplatesConsole()
    {
        var wordTemplates = Database.Query<WordTemplateEntity>().Where(a=>a.Model != null).GroupToDictionary(a => a.Model!);

        var wordModels = Database.Query<WordModelEntity>().ToList();

        List<string> exceptions = new List<string>();
        bool? rememberedAnswer = null;

        foreach (var se in wordModels)
        {
            try
            {
                var defaultTemplate = WordModelLogic.CreateDefaultTemplate(se);
                if (defaultTemplate != null && defaultTemplate.Template != null)
                {
                    var already = wordTemplates.TryGetC(se);

                    if (already == null)
                    {
                        defaultTemplate.Save();
                        SafeConsole.WriteLineColor(ConsoleColor.Green, $"Created {se.ClassName}");
                    }
                    else
                    {
                        var toModify = already.Only() ?? already.ChooseConsole();

                        if (toModify != null)
                        {
                            if (toModify.Template == null)
                            {
                                toModify.Template = defaultTemplate.Template;
                                toModify.Save();
                                SafeConsole.WriteLineColor(ConsoleColor.Yellow, $"Initialized {se.ClassName}");
                            }
                            else if (MemoryExtensions.SequenceEqual<byte>(toModify.Template.Retrieve().BinaryFile, defaultTemplate.Template.Entity.BinaryFile))
                            {
                                SafeConsole.WriteLineColor(ConsoleColor.DarkGray, $"Identical {se.ClassName}");
                            }
                            else
                            {
                                if (SafeConsole.Ask(ref rememberedAnswer, $"Override {se.ClassName}?"))
                                {
                                    toModify.Template = defaultTemplate.Template;
                                    toModify.Save();
                                    SafeConsole.WriteLineColor(ConsoleColor.Yellow, $"Overriden {se.ClassName}");
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SafeConsole.WriteLineColor(ConsoleColor.Red, se.ClassName);
                SafeConsole.WriteLineColor(ConsoleColor.Red, "{0} in {1}:\n{2}".FormatWith(ex.GetType().Name, se.ClassName, ex.Message.Indent(4)));
            }
        }
    }
}
