using Microsoft.AspNetCore.Mvc;
using Signum.Security;

namespace Signum.DiffLog;

public class DiffLogController : ControllerBase
{

    [HttpGet("api/diffLog/previous/{id}")]
    public PreviousLog? GetPreviousOperationLog(string id)
    {
        using var _ = ExecutionMode.UserInterface(); //The dump is plain text, not filtered by the serializer

        var log = Lite.ParsePrimaryKey<OperationLogEntity>(id).InDB(a => new { a.Target, a.Start });

        AssertTargetAllowed(log.Target);

        var prev = Database.Query<OperationLogEntity>().Where(a => a.Exception == null && a.Target.Is(log.Target))
            .Where(a => a.End < log.Start).OrderByDescending(a => a.End).FirstOrDefault();

        if (prev == null)
            return null;
        
        string prevFinal = prev.Mixin<DiffLogMixin>().FinalState.Text!;

        return new PreviousLog
        {
            OperationLog = prev.ToLite(),
            Dump = prevFinal
        };
    }

    [HttpGet("api/diffLog/next/{id}")]
    public NextLog GetNextOperationLog(string id)
    {
        using var _ = ExecutionMode.UserInterface(); //The dump is plain text, not filtered by the serializer

        var log = Lite.ParsePrimaryKey<OperationLogEntity>(id).InDB(a => new { a.Target, a.End });

        AssertTargetAllowed(log.Target);

        var next = Database.Query<OperationLogEntity>().Where(a => a.Exception == null && a.Target.Is(log.Target))
          .Where(a => a.Start > log.End).OrderBy(a => a.Start).FirstOrDefault();

        if (next == null)
        {
            return new NextLog
            {
                Dump = !log.Target!.Exists() ? null : GetDump(log.Target!)
            };
        }
        
        return new NextLog
        {
            OperationLog = next.ToLite(),
            Dump = next.Mixin<DiffLogMixin>().InitialState.Text!
        };
    }

    //A dump contains every property of the target, so the target type has to be visible in the user interface
    static void AssertTargetAllowed(Lite<IEntity>? target)
    {
        if (target != null)
            Schema.Current.AssertAllowed(target.EntityType, inUserInterface: true);
    }

    private string GetDump(Lite<IEntity> target)
    {
        var entity = target.Retrieve();

        using (CultureInfoUtils.ChangeBothCultures(Schema.Current.ForceCultureInfo))
            return ObjectDumper.Dump(entity);
    }
}

public class PreviousLog
{
    public Lite<OperationLogEntity> OperationLog { get; internal set; }
    public string Dump { get; internal set; }
}

public class NextLog
{
    public Lite<OperationLogEntity>? OperationLog { get; internal set; }
    public string? Dump { get; internal set; }
}

