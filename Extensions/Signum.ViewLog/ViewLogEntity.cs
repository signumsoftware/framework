namespace Signum.ViewLog;

[EntityKind(EntityKind.System, EntityData.Transactional)]
public class ViewLogEntity : Entity
{
    public ViewLogEntity()
    {
        BindParent();
    }

    [ImplementedByAll]
    public Lite<Entity> Target { get; set; }
    
    public Lite<IUserEntity> User { get; set; }

    [StringLengthValidator(Min = 3, Max = 100)]
    public string ViewAction { get; set; }

    [Format("G")]
    public DateTime StartDate { get; private set; } = Clock.Now;

    [Format("G")]
    public DateTime EndDate { get; set; }

    [BindParent]
    public BigStringEmbedded Data { get; set; } = new BigStringEmbedded();

    /// <summary>
    /// Set when what was being viewed threw (not authorized, not found...): the entity or query was requested, not returned.
    /// </summary>
    public Lite<ExceptionEntity>? Exception { get; set; }

    /// <summary>The request was cancelled before finishing (the user navigated away, a timeout...). Not logged as an exception.</summary>
    public bool Cancelled { get; set; }

    [AutoExpressionField, Unit("ms")]
    public double Duration => As.Expression(() => (EndDate - StartDate).TotalMilliseconds);
}

public enum ViewLogMessage
{
    ViewLogMyLast
}
