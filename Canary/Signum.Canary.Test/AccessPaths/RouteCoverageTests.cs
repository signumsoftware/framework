namespace Signum.Canary.Test.AccessPaths;

[Collection(CanaryHost.Collection)]
public class RouteCoverageTests
{
    /// <summary>
    /// Every route of the running host needs test cases (<see cref="Routes.Covered"/>) or an exemption with a reason
    /// (<see cref="RouteExemptions"/>). A new controller action in the Framework fails here until somebody decides.
    /// </summary>
    [Fact]
    public void EveryRouteIsCoveredOrExempt()
    {
        var all = CanaryHost.Current.AllRoutes();

        var covered = Routes.Covered.ToHashSet();
        var exempt = RouteExemptions.All;

        var unknown = all.Where(r => !covered.Contains(r) && !exempt.ContainsKey(r)).ToList();
        var both = covered.Where(exempt.ContainsKey).ToList();
        var stale = covered.Concat(exempt.Keys).Where(r => !all.Contains(r)).ToList();

        Assert.True(unknown.Count == 0 && both.Count == 0 && stale.Count == 0,
            "\n" + new[]
            {
                unknown.Count == 0 ? null : $"{unknown.Count} route(s) without test cases and without exemption:\n" + unknown.ToString(a => "  " + a, "\n"),
                both.Count == 0 ? null : $"{both.Count} route(s) covered AND exempt, remove the exemption:\n" + both.ToString(a => "  " + a, "\n"),
                stale.Count == 0 ? null : $"{stale.Count} route(s) covered or exempt that the host does not have anymore:\n" + stale.ToString(a => "  " + a, "\n"),
            }.NotNull().ToString("\n"));
    }
}
