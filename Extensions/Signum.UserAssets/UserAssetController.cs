using System.ComponentModel.DataAnnotations;
using System.IO;
using Microsoft.AspNetCore.Mvc;
using Signum.Security;
using System.Collections.ObjectModel;
using System.Text.Json;
using Signum.API.Controllers;
using Signum.API;
using Signum.API.Filters;
using Signum.Files;
using Signum.DynamicQuery.Tokens;
using System.Text.Json.Serialization;

namespace Signum.UserAssets;

[ValidateModelFilter]
public class UserAssetController : ControllerBase
{
    public class ParseFiltersRequest
    {
        public string queryKey;
        public bool canAggregate;
        public bool canTimeSeries;
        public List<QueryFilterItem> filters;
        public Lite<Entity> entity;
    }

    [HttpPost("api/userAssets/parseFilters")]
    public List<FilterNode> ParseFilters([Required, FromBody]ParseFiltersRequest request)
    {
        var queryName = QueryLogic.ToQueryName(request.queryKey);
        var qd = QueryLogic.Queries.QueryDescription(queryName);
        var options = SubTokensOptions.CanAnyAll | SubTokensOptions.CanElement | (request.canAggregate ? SubTokensOptions.CanAggregate : 0) | (request.canTimeSeries ? SubTokensOptions.CanTimeSeries : 0);

        Entity? currentEntity = null;
        if (request.entity != null)
        {
            using (ExecutionMode.UserInterface()) //The caller chooses the entity, so it has to be visible in the user interface
                currentEntity = request.entity.RetrieveAndRemember();
        }

        using (currentEntity != null ? CurrentEntityConverter.SetCurrentEntity(currentEntity) : null)
        {
            var result = ParseFilterInternal(request.filters, qd, options, 0).ToList();

            return result;
        }
    }

    [HttpPost("api/userAssets/parseDate")]
    public DateTime ParseDate([Required, FromBody] string dateExpression)
    {
        return (DateTime)FilterValueConverter.Parse(dateExpression, typeof(DateTime), false)!;
    }

    [HttpPost("api/userAssets/stringifyDate")]
    public string StringifyDate([Required, FromBody] DateTime dateValue)
    {
        return FilterValueConverter.ToString(dateValue, typeof(DateTime))!;
    }


    static List<FilterNode> ParseFilterInternal(IEnumerable<QueryFilterItem> filters, QueryDescription qd, SubTokensOptions options, int indent)
    {
        return filters.GroupWhen(filter => filter.indentation == indent).Select(gr =>
        {
            if (!gr.Key.isGroup)
            {
                if (gr.Count() != 0)
                    throw new InvalidOperationException("Unexpected childrens of condition");

                var filter = gr.Key;

                var token = QueryUtils.Parse(filter.tokenString!, qd, options);

                var value = FilterValueConverter.Parse(filter.valueString, token.Type, filter.operation!.Value.IsList(), filter.operation!.Value.IsPair());

                return new FilterNode
                {
                    token = new QueryTokenTS(token, true),
                    realToken = token,
                    operation = filter.operation.Value,
                    value = value,
                    pinned = filter.pinned,
                    dashboardBehaviour = filter.dashboardBehaviour,
                };
            }
            else
            {
                var group = gr.Key;

                var token = group.tokenString == null ? null : QueryUtils.Parse(group.tokenString!, qd, options);

                var subFilters = ParseFilterInternal(gr, qd, options, indent + 1).ToList();

                object? value = null;
                if (group.valueString.HasText())
                {
                    var filterConditions = subFilters.SelectMany(f => f.FilterConditions()).ToList();

                    var types = filterConditions.Select(a => a.realToken!.Type).Distinct().ToList();

                    var commonType = types.Only() ?? (types.All(a => a.IsLite()) ? typeof(Lite<Entity>) : typeof(string));

                    value = FilterValueConverter.Parse(group.valueString, commonType, filterConditions.Any(a => a.operation?.IsList() == true));
                }

                return new FilterNode
                {
                    groupOperation = group.groupOperation!.Value,
                    token = token == null ? null : new QueryTokenTS(token, true),
                    pinned = group.pinned,
                    dashboardBehaviour = group.dashboardBehaviour,
                    filters = subFilters,
                    value = value
                };
            }
        }).ToList();
    }

    public class StringifyFiltersRequest
    {
        public string queryKey;
        public bool canAggregate;
        public bool canTimeSeries;
        public List<FilterNode> filters;
    }

    [HttpPost("api/userAssets/stringifyFilters")]
    public List<QueryFilterItem> StringifyFilters([Required, FromBody]StringifyFiltersRequest request)
    {
        var queryName = QueryLogic.ToQueryName(request.queryKey);
        var qd = QueryLogic.Queries.QueryDescription(queryName);
        var options = SubTokensOptions.CanAnyAll | SubTokensOptions.CanElement | (request.canAggregate ? SubTokensOptions.CanAggregate : 0) | (request.canTimeSeries ? SubTokensOptions.CanTimeSeries : 0);

        List<QueryFilterItem> result = new List<QueryFilterItem>();
        foreach (var f in request.filters)
        {
            result.AddRange(ToQueryFiltersEmbedded(f, qd, options, 0));
        }

        return result;
    }

    public static IEnumerable<QueryFilterItem> ToQueryFiltersEmbedded(FilterNode filter, QueryDescription qd, SubTokensOptions options, int ident = 0)
    {
        if (filter.groupOperation == null)
        {
            var token = QueryUtils.Parse(filter.tokenString!, qd, options);

            var expectedValueType = filter.operation!.Value.IsList() || filter.operation!.Value.IsPair() ? typeof(ObservableCollection<>).MakeGenericType(token.Type.Nullify()) : token.Type;
            
            var val = filter.value is JsonElement jtok ?
                 jtok.ToObject(expectedValueType, SignumServer.JsonSerializerOptions) :
                 filter.value;
            
            yield return new QueryFilterItem
            {
                token = new QueryTokenTS(token, true),
                operation = filter.operation,
                valueString = FilterValueConverter.ToString(val, token.Type),
                indentation = ident,
                pinned = filter.pinned,
            };
        }
        else
        {
            var token = filter.tokenString == null ? null : QueryUtils.Parse(filter.tokenString, qd, options);


            yield return new QueryFilterItem
            {
                isGroup = true,
                groupOperation = filter.groupOperation,
                token = token == null ? null : new QueryTokenTS(token, true),
                indentation = ident,
                valueString = filter.value != null ? FilterValueConverter.ToString(filter.value, typeof(string)) : null,
                pinned = filter.pinned,
            };

            foreach (var f in filter.filters!)
            {
                foreach (var fe in ToQueryFiltersEmbedded(f, qd, options, ident + 1))
                {
                    yield return fe;
                }
            }
        }
    }

    public class QueryFilterItem
    {
        public QueryTokenTS? token;
        public string? tokenString;
        public bool isGroup;
        public FilterGroupOperation? groupOperation;
        public FilterOperation? operation;
        public string? valueString;
        public PinnedFilter pinned;
        public DashboardBehaviour? dashboardBehaviour; 
        public int indentation;
    }

    public class PinnedFilter
    {
        public string label;
        public int? column;
        public int? colSpan;
        public int? row;
        public PinnedFilterActive? active;
        public bool? splitValue;
    }

    public class FilterNode
    {
        public FilterGroupOperation? groupOperation;
        public string? tokenString; //For Request

        [JsonIgnore]
        public QueryToken? realToken; //For internal
        
        public QueryTokenTS? token; //For response
        public FilterOperation? operation;
        public object? value;
        public List<FilterNode>? filters;
        public PinnedFilter pinned;
        public DashboardBehaviour? dashboardBehaviour;

        internal IEnumerable<FilterNode> FilterConditions()
        {
            if (filters.IsNullOrEmpty())
                return new[] { this };

            return filters.SelectMany(f => f.FilterConditions());
        }

        public override string ToString()
        {
            if (operation != null)
            {
                return "{0} {1} {2}".FormatWith(token, operation, value);
            }
            else
            {
                return "{0} ({1})".FormatWith(groupOperation, filters!.Count + "filters");
            }
        }
    }

    public class FilterElement
    {

    }
    
    [HttpPost("api/userAssets/export")]
    public FileStreamResult Export([Required, FromBody]Lite<IUserAssetEntity>[] lites)
    {
        UserAssetPermission.UserAssetsToXML.AssertAuthorized();

        var bytes = UserAssetsExporter.ToXml(lites.RetrieveList().ToArray().OrderBy(a => a.Id).ToArray());

        string typeName = lites.Select(a => a.EntityType).Distinct().SingleEx().Name;
        var fileName = "{0}{1}.xml".FormatWith(typeName, lites.ToString(a => a.Id.ToString(), "_"));

        return MimeMapping.GetFileStreamResult(new MemoryStream(bytes), fileName);
    }

    [HttpPost("api/userAssets/importPreview")]
    public UserAssetPreviewModel ImportPreview([Required, FromBody]FileUpload file)
    {
        UserAssetPermission.UserAssetsToXML.AssertAuthorized();

        return UserAssetsImporter.Preview(file.content);
    }

    [HttpPost("api/userAssets/import")]
    public void Import([Required, FromBody] FileUploadWithModel<UserAssetPreviewModel> file)
    {
        UserAssetPermission.UserAssetsToXML.AssertAuthorized();

        UserAssetsImporter.Import(file.file.content, file.model);
    }

}
