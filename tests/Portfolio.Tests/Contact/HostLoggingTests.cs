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
        // Submissions are delivered as traces, so a sampled-out trace is a lost message.
        var sampling = Logging().GetProperty("applicationInsights").GetProperty("samplingSettings");

        Assert.False(sampling.GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public void ResponseHeaderInjection_IsOff()
    {
        // Otherwise the host adds Request-Context: appId=… to every API response, an
        // identifier of the Application Insights resource given to anyone who asks (#112).
        var options = Logging().GetProperty("applicationInsights").GetProperty("httpAutoCollectionOptions");

        Assert.False(options.GetProperty("enableResponseHeaderInjection").GetBoolean());
    }

    [Theory]
    [InlineData(".User")] // the worker's own lines: the submission itself
    [InlineData("")]      // the host's Executing and Executed lines for the function
    public void SubmissionCategories_AreKeptAtInformation(string suffix)
    {
        var category = $"Function.{ContactFunctionName()}{suffix}";
        var level = LevelFor(category, HostRules());

        Assert.True(
            level <= LogLevel.Information,
            $"host.json keeps {category} only at {level}, so submissions, logged at Information, would be dropped.");
    }

    [Theory]
    [InlineData("Host.Results")]    // the requests table (#59)
    [InlineData("Host.Aggregator")] // each function's count, successes and failures as metrics
    public void HostTelemetry_IsKeptAtInformation(string category)
    {
        // Both were collected while the filter was ignored; making it work should only
        // cut the host's noise, not these.
        Assert.True(LevelFor(category, HostRules()) <= LogLevel.Information);
    }

    [Theory]
    [InlineData("Function.Contact.User", LogLevel.Warning)]  // the wildcard rule, longer than "Function"
    [InlineData("Function.Contact", LogLevel.Information)]   // ends without ".User", so only "Function"
    [InlineData("FUNCTION.Other.user", LogLevel.Warning)]    // case is ignored
    [InlineData("Host.General", LogLevel.Error)]             // no rule: the default
    public void LevelFor_SelectsRulesAsTheLoggingLibraryDoes(string category, LogLevel expected)
    {
        // So a rule the host honours, such as one quietening "Function.*.User", is one this
        // test honours too, and cannot drop submissions behind a green test.
        var rules = new Dictionary<string, LogLevel>(StringComparer.OrdinalIgnoreCase)
        {
            ["default"] = LogLevel.Error,
            ["Function"] = LogLevel.Information,
            ["Function.*.User"] = LogLevel.Warning
        };

        Assert.Equal(expected, LevelFor(category, rules));
    }

    private static JsonElement Logging()
    {
        // Linked into the test output from the API project by the csproj.
        using var host = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "host.json")));
        return host.RootElement.GetProperty("logging").Clone();
    }

    /// <summary>host.json's <c>logging.logLevel</c> rules. Level names are read ignoring
    /// case, as the host reads them.</summary>
    private static Dictionary<string, LogLevel> HostRules() =>
        Logging().GetProperty("logLevel").EnumerateObject().ToDictionary(
            rule => rule.Name,
            rule => Enum.Parse<LogLevel>(rule.Value.GetString() ?? string.Empty, ignoreCase: true),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The level the host applies to a category, chosen as Microsoft.Extensions.Logging's
    /// LoggerRuleSelector chooses: a rule matches when the category starts with its name,
    /// or, for a name with one '*', starts with the part before it and ends with the part
    /// after it, ignoring case. The longest matching name wins; "default" when none does.
    /// </summary>
    private static LogLevel LevelFor(string category, IReadOnlyDictionary<string, LogLevel> rules)
    {
        var match = rules.Keys
            .Where(name => !name.Equals("default", StringComparison.OrdinalIgnoreCase) && Matches(name, category))
            .MaxBy(name => name.Length);

        return match is null ? rules["default"] : rules[match];
    }

    private static bool Matches(string ruleName, string category)
    {
        var wildcard = ruleName.IndexOf('*', StringComparison.Ordinal);
        var prefix = wildcard < 0 ? ruleName : ruleName[..wildcard];
        var suffix = wildcard < 0 ? string.Empty : ruleName[(wildcard + 1)..];

        return category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && category.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }

    private static string ContactFunctionName() =>
        typeof(ContactFunction).GetMethods()
            .Select(method => method.GetCustomAttribute<FunctionAttribute>())
            .OfType<FunctionAttribute>()
            .Single()
            .Name;
}
