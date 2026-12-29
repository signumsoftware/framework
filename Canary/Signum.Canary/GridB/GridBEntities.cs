using Signum.Files;

namespace Signum.Canary.GridB;

// Grid B: structure. Each type tests one way a hidden value can travel inside or next to a visible one.

/// <summary>
/// The e-mail body case: a type that is DBWriteUINone for the Reader with a big text stored as a file.
/// The body can be asked for through api/files/downloadEmbeddedFilePath without going through the serializer.
/// </summary>
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class BigTextEntity : CanaryEntity
{
    public const string BodyField = "Body";

    [DbType(Size = int.MaxValue)]
    BigStringEmbedded body = new BigStringEmbedded();
    [BindParent]
    public BigStringEmbedded Body
    {
        get { return body; }
        set { Set(ref body, value); }
    }
}

/// <summary>
/// The type is Read for the Reader but the property Secret is None, and ToString returns Secret:
/// every place that shows the text of a lite (lites, autocomplete, queries, lite models) can leak the hidden property.
/// </summary>
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class SecretToStringEntity : CanaryEntity
{
    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Secret);
}

[AutoInit]
public static class GridBOperation
{
    public static ExecuteSymbol<BigTextEntity> SaveBigText;
    public static ExecuteSymbol<SecretToStringEntity> SaveSecretToString;
}

[AutoInit]
public static class CanaryFileType
{
    public static FileTypeSymbol BigText;
}
