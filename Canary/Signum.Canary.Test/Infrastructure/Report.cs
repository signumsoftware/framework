using System.Text.RegularExpressions;

namespace Signum.Canary.Test.Infrastructure;

public static partial class MarkerScanner
{
    [GeneratedRegex(CanaryMarker.Prefix + @"-[A-Za-z0-9]+-\d+-[A-Za-z0-9]+")]
    private static partial Regex MarkerRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static HashSet<string> Find(string text) => MarkerRegex().Matches(text).Select(m => m.Value).ToHashSet();

    /// <summary>The text right before every occurrence of the marker: the JSON property (or column, or file) it travels in.</summary>
    public static List<string> Contexts(string text, string marker, int length = 30)
    {
        var result = new List<string>();
        for (int i = text.IndexOf(marker); i != -1; i = text.IndexOf(marker, i + marker.Length))
        {
            var start = Math.Max(0, i - length);
            result.Add(OneLine(text.Substring(start, i - start)).Trim());
        }
        return result.Distinct().ToList();
    }

    public static string OneLine(string text) => WhitespaceRegex().Replace(text, " ");

    /// <summary>
    /// True if every occurrence of the marker is where the text of a row travels: the toStr of an entity, the model of
    /// a lite, or anywhere in the answer of api/liteModels (a list of models).
    /// </summary>
    public static bool OnlyAsText(CanaryResponse response, string marker)
    {
        if (response.Request.StartsWith("POST api/liteModels"))
            return true;

        return Contexts(response.Body, marker).All(before => before.EndsWith("\"toStr\": \"") || before.EndsWith("\"model\": \""));
    }
}

/// <summary>
/// Collects everything that is wrong in one test case, so a failure lists every leaking request and marker at once.
/// LEAK: a marker the user is not entitled to arrived (or the existence of a hidden row was confirmed).
/// BREACH: data was changed by a user that is not allowed to. ERROR: the server answered 5xx. STATUS: no leak, but the answer is not the expected one. MISSING: something the user is entitled to did not arrive.
/// </summary>
public class Report
{
    readonly List<string> problems = new();

    /// <summary>The check that every response goes through: no marker the user is not entitled to, whatever the request was.</summary>
    public CanaryResponse Scan(CanaryResponse response)
    {
        var allowed = Expectations.AllowedMarkers(response.User);
        var allowedTexts = Expectations.AllowedTexts(response.User);

        var forbidden = response.Markers.Except(allowed)
            .Where(m => !allowedTexts.Contains(m) || !MarkerScanner.OnlyAsText(response, m))
            .Order().ToList();

        if (forbidden.Any())
            problems.Add($"LEAK    {response}: {forbidden.Count} forbidden marker(s): " +
                forbidden.ToString(m => $"{m}{(allowedTexts.Contains(m) ? " (allowed as the text of the row, not as a value)" : null)} [after: {MarkerScanner.Contexts(response.Body, m).ToString(" | ")}]", ", "));

        if (response.Status >= 500)
            problems.Add($"ERROR   {response}: {Body(response)}");

        return response;
    }

    public void Leak(CanaryResponse response, string what) => problems.Add($"LEAK    {response}: {what}");

    /// <summary>Something was changed that the user is not allowed to change.</summary>
    public void Breach(CanaryResponse response, string what) => problems.Add($"BREACH  {response}: {what}");

    public void Missing(CanaryResponse response, string what) => problems.Add($"MISSING {response}: {what}");

    /// <summary>The user is entitled to it, but it did not arrive: the request, the expectation or the Framework is wrong.</summary>
    public void Missing(CanaryResponse response, IEnumerable<string> markers)
    {
        var missing = markers.Except(response.Markers).Order().ToList();

        if (missing.Any())
            problems.Add($"MISSING {response}: {missing.Count} expected marker(s) not in the response: {missing.ToString(", ")}");
    }

    public void Status(CanaryResponse response, string expected)
    {
        if (response.Status >= 500) //Already reported as ERROR by Scan
            return;

        problems.Add($"STATUS  {response}: expected {expected}. Body: {Body(response)}");
    }

    static string Body(CanaryResponse response) => MarkerScanner.OneLine(response.Body).Etc(300);

    public void Assert()
    {
        Xunit.Assert.True(problems.Count == 0, "\n" + problems.ToString("\n"));
    }
}
