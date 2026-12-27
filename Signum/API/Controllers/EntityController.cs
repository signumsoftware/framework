using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Signum.API.Filters;
using System.ComponentModel.DataAnnotations;

namespace Signum.API.ApiControllers;

public class EntitiesController : ControllerBase
{
    [HttpGet("api/entity/{type}/{id}"), ProfilerActionSplitter("type")]
    public Entity GetEntity(string type, string id, [FromQuery]int? partitionId)
    {
        var entityType = TypeLogic.GetType(type);

        var primaryKey = PrimaryKey.Parse(id, entityType);
        var lite = Lite.Create(entityType, primaryKey, partitionId: partitionId);

        return ExecutionMode.ApiRetrievedScope(lite, "EntitiesController.GetEntity").Using(() =>
        {
            Entity entity;
            using (ExecutionMode.UserInterface())
                entity = Database.Retrieve(lite);

            return entity;
        });

    }

    [HttpGet("api/entityPackLight/{type}/{id}"), ProfilerActionSplitter("type")]
    public ActionResult<EntityPackTS> GetEntityPackLight(string type, string id, [FromQuery] int? partitionId)
    {
        try
        {
            var ep = GetEntityPack(type, id, partitionId);
            ep.canExecute = new Dictionary<string, string?>();
            ep.extension = new Dictionary<string, object?>();
            return ep;
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new ProblemDetails
            {
                Title = "Error en GetEntityPackLight",
                Detail = ex.Message,
                Status = StatusCodes.Status500InternalServerError
            });
        }
    }

    [HttpGet("api/entityPack/{type}/{id}"), ProfilerActionSplitter("type")]
    public EntityPackTS GetEntityPack(string type, string id, [FromQuery] int? partitionId)
    {
        var entityType = TypeLogic.GetType(type);

        var primaryKey = PrimaryKey.Parse(id, entityType);
        var lite = Lite.Create(entityType, primaryKey, partitionId: partitionId);

        return ExecutionMode.ApiRetrievedScope(lite, "EntitiesController.GetEntityPack").Using(() =>
        {
            Entity entity;
            using (ExecutionMode.UserInterface())
                entity = Database.Retrieve(lite);

            return SignumServer.GetEntityPack(entity);
        });
    }

    [HttpPost("api/entityPackEntity")/*, ValidateModelFilter*/]
    public EntityPackTS GetEntityPackEntity([Required, FromBody]Entity entity)
    {
        return SignumServer.GetEntityPack(entity);
    }

    [HttpPost("api/liteModels")]
    public object[] LiteModels([Required, FromBody]Lite<Entity>[] lites)
    {
        if (lites == null || lites.Length == 0)
            throw new ArgumentNullException(nameof(lites));

        using (ExecutionMode.UserInterface())
            return lites.Select(a => Database.GetLiteModel(a.EntityType, a.Id, a.ModelType)).ToArray();
    }

    [HttpGet("api/fetchAll/{typeName}"), ProfilerActionSplitter("typeName")]
    public List<Entity> FetchAll(string typeName)
    {
        if (typeName == null)
            throw new ArgumentNullException(typeName);

        var type = TypeLogic.GetType(typeName);

        if (EntityKindCache.GetEntityData(type) == EntityData.Transactional)
            throw new ArgumentNullException($"{typeName} is a Transactional entity");


        using (ExecutionMode.UserInterface())
            return Database.RetrieveAll(type);
    }

    [HttpPost("api/validateEntity"), ValidateModelFilter]
    public void ValidateEntity([Required, FromBody]ModifiableEntity entity)
    {
        return;
    }

    [HttpGet("api/exists/{type}/{id}")]
    public bool Exists(string type, string id)
    {
        var entityType = TypeLogic.GetType(type);

        var primaryKey = PrimaryKey.Parse(id, entityType);

        using (ExecutionMode.UserInterface())
            return Database.Exists(entityType, primaryKey);
    }
}
