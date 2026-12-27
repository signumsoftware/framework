using Microsoft.AspNetCore.Mvc;
using Signum.Security;

namespace Signum.TimeMachine;

public class TimeMachineController : ControllerBase
{
    [HttpGet("api/retrieveVersion/{typeName}/{id}")]
    public EntityDump RetrieveVersion(string typeName, string id, DateTime asOf)
    {
        TimeMachinePermission.ShowTimeMachine.AssertAuthorized();

        var type = TypeLogic.GetType(typeName);
        var pk = PrimaryKey.Parse(id, type);

        using (SystemTime.Override(asOf.ToKind(DateTimeKind.Utc)))
        using (ExecutionMode.UserInterface()) //The dump is plain text, not filtered by the serializer
        {
            var entity = Database.Retrieve(type, pk);
            return new EntityDump
            {
                Entity = entity,
                Dump = GetDump(entity)
            };
        }
    }

    private string GetDump(Entity entity)
    {
        using (CultureInfoUtils.ChangeBothCultures(Schema.Current.ForceCultureInfo))
            return ObjectDumper.Dump(entity);
    }

}

public class EntityDump
{
    public required Entity Entity;
    public required string Dump; 
}
