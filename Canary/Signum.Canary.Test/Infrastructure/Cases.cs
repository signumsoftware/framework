namespace Signum.Canary.Test.Infrastructure;

public static class Cases
{
    public const string Anonymous = "anonymous";

    //By reflection, so listing the test cases does not need to start the host
    static readonly List<string> typeNames = typeof(CanaryEntity).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(CanaryEntity).IsAssignableFrom(t))
        .Select(CanaryMarker.CleanName)
        .Order()
        .ToList();

    public static CanaryUser? User(string userName) => userName == Anonymous ? null : CanaryUsers.Get(userName);

    public static CanaryTypeInfo Type(string cleanName)
    {
        _ = CanaryHost.Current; //The list of types is filled when the engine starts

        return CanaryLogic.Types.SingleEx(a => a.CleanName == cleanName);
    }

    public static IEnumerable<string> UserNames => CanaryUsers.All.Select(a => a.UserName).Append(Anonymous);

    /// <summary>Every canary type with every user and without session.</summary>
    public static TheoryData<string, string> TypeAndUser()
    {
        var data = new TheoryData<string, string>();
        foreach (var t in typeNames)
            foreach (var u in UserNames)
                data.Add(t, u);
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
