using Signum.Entities;
using System.Reflection;

namespace Signum.Canary.Test.Infrastructure;

public static class Cases
{
    public const string Anonymous = "anonymous";

    //By reflection, so listing the test cases does not need to start the host
    static readonly List<Type> types = typeof(CanaryEntity).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(CanaryEntity).IsAssignableFrom(t))
        .OrderBy(t => t.Name)
        .ToList();

    public static CanaryUser? User(string userName) => userName == Anonymous ? null : CanaryUsers.Get(userName);

    public static CanaryTypeInfo Type(string cleanName)
    {
        _ = CanaryHost.Current; //The list of types is filled when the engine starts

        return CanaryLogic.Types.SingleEx(a => a.CleanName == cleanName);
    }

    public static IEnumerable<string> UserNames => CanaryUsers.All.Select(a => a.UserName).Append(Anonymous);

    /// <summary>Every canary type with every user and without session.</summary>
    public static TheoryData<string, string> TypeAndUser() => Combine(types);

    /// <summary>
    /// For api/fetchAll and api/query/allLites, that refuse transactional types for everybody
    /// (they would bring a whole table): only the master data types can be asked for.
    /// </summary>
    public static TheoryData<string, string> MasterTypeAndUser() =>
        Combine(types.Where(t => t.GetCustomAttribute<EntityKindAttribute>()!.EntityData == EntityData.Master));

    static TheoryData<string, string> Combine(IEnumerable<Type> types)
    {
        var data = new TheoryData<string, string>();
        foreach (var t in types)
            foreach (var u in UserNames)
                data.Add(CanaryMarker.CleanName(t), u);
        return data;
    }

    public static TheoryData<string> Users()
    {
        var data = new TheoryData<string>();
        foreach (var u in UserNames)
            data.Add(u);
        return data;
    }
}
