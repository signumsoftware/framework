using Signum.Files;
using Signum.Files.FileTypeAlgorithms;
using System.IO;

namespace Signum.Canary.GridB;

public static class GridBLogic
{
    /// <summary>BigString configurations have to be registered before the types are included in the schema.</summary>
    public static void ConfigureBigStrings(SchemaBuilder sb, string filesRoot)
    {
        FileTypeLogic.Register(CanaryFileType.BigText, new FileTypeAlgorithm(fp => Path.Combine(filesRoot, "BigText"), webPrefix: null));
        BigStringLogic.RegisterAll<BigTextEntity>(sb, new BigStringConfiguration(BigStringMode.File, CanaryFileType.BigText));
    }

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        CanaryLogic.Register(sb, GridBOperation.SaveBigText, cached: false, extraFields: [BigTextEntity.BodyField]);
        CanaryLogic.Register(sb, GridBOperation.SaveSecretToString, cached: false);
    }
}
