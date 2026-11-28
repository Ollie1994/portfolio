using System.Reflection;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Portfolio.Api.Functions;

namespace Portfolio.Tests.Contact;

/// <summary>
/// A submission is delivered as a log line, so the Functions host's logging settings in
/// host.json decide whether it is kept. Two things about them were measured with the
/// host locally (#110), and neither is visible from the code:
/// <list type="bullet">
/// <item>The host reads <c>logging.logLevel</c> and ignores any other spelling. The
/// repository had <c>logLevels</c>, so for months nothing was filtered at all.</item>
/// <item>The worker's log lines reach the host under <c>Function.&lt;name&gt;</c>
/// categories, not under the worker's class names. A rule for <c>Portfolio.Api</c>, which
/// the repository had, keeps none of them: with the key corrected it would have dropped
/// every submission.</item>
/// </list>
/// </summary>
public class HostLoggingTests
{
    /// <summary>The keys under <c>logging</c> this host is known to read. Add one only
    /// after checking the host reads it: an unknown key is silently ignored.</summary>
    private static readonly string[] KnownLoggingKeys = ["logLevel", "applicationInsights"];

    [Fact]
    public void Logging_UsesOnlyKeysTheHostReads()
    {
        var keys = Logging().EnumerateObject().Select(p => p.Name).ToList();

        Assert.Contains("logLevel", keys);
        Assert.All(keys, key => Assert.Contains(key, KnownLoggingKeys));
    }

    [Fact]
    public void Sampling_IsOff()
    {
        // A sampled-out trace is a lost message (CLAUDE.md).
        var sampling = Logging().GetProperty("applicationInsights").GetProperty("samplingSettings");

        Assert.False(sampling.GetProperty("isEnabled").GetBoolean());
    }

    [Theory]
    [InlineData(".User")] // the worker's own lines: the submission itself
    [InlineData("")]      // the host's Executing and Executed lines for the function
    public void SubmissionCategories_AreKeptAtInformation(string suffix)
    {
        var category = $"Function.{ContactFunctionName()}{suffix}";

        Assert.True(
            LevelFor(category) <= LogLevel.Information,
            $"host.json keeps {category} only at {LevelFor(category)}, so submissions, logged at Information, would be dropped.");
    }

    [Fact]
    public void RequestTelemetry_IsKeptAtInformation()
    {
        // Host.Results is the category behind the requests table (#59).
        Assert.True(LevelFor("Host.Results") <= LogLevel.Information);
    }

    private static JsonElement Logging()
    {
        // Linked into the test output from the API project by the csproj.
        using var host = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "host.json")));
        return host.RootElement.GetProperty("logging").Clone();
    }

    /// <summary>
    /// The level the host applies to a category: the rule whose name is the longest
    /// prefix of it, ignoring case, as Microsoft.Extensions.Logging selects filter rules;
    /// "default" when none matches.
    /// </summary>
    private static LogLevel LevelFor(string category)
    {
        var rules = Logging().GetProperty("logLevel").EnumerateObject()
            .ToDictionary(rule => rule.Name, rule => Enum.Parse<LogLevel>(rule.Value.GetString()!), StringComparer.OrdinalIgnoreCase);

        var match = rules.Keys
            .Where(name => !name.Equals("default", StringComparison.OrdinalIgnoreCase)
                && category.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            .MaxBy(name => name.Length);

        return match is null ? rules["default"] : rules[match];
    }

    private static string ContactFunctionName() =>
        typeof(ContactFunction).GetMethods()
            .Select(method => method.GetCustomAttribute<FunctionAttribute>())
            .Single(attribute => attribute is not null)!
            .Name;
}
