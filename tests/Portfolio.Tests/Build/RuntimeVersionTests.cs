using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portfolio.Api.Functions;
using Portfolio.Client.Services;
using Portfolio.Shared.Contact;

namespace Portfolio.Tests.Build;

/// <summary>
/// The .NET version is written in several files that must move together; the .NET 10
/// migration (#28) changes them in one pull request. Azure deploys the API on apiRuntime, and a
/// mismatch with the API's target framework fails the deploy with only "Failed to deploy the
/// Azure Functions": the message Azure already gives for .NET 10 itself (#42), so a missed edit
/// would be blamed on Azure (#122). Each copy the build, the deployment or the tooling reads is
/// checked against the API's target framework. Not the ".NET 8" pills and text, which are page
/// content.
/// </summary>
public class RuntimeVersionTests
{
    private static string Published(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));

    /// <summary>"8.0", from an assembly's TargetFrameworkAttribute (".NETCoreApp,Version=v8.0").</summary>
    private static string VersionOf(Assembly assembly)
    {
        var attribute = assembly.GetCustomAttribute<TargetFrameworkAttribute>();
        Assert.NotNull(attribute);
        return new FrameworkName(attribute.FrameworkName).Version.ToString(2);
    }

    private static string ApiVersion() => VersionOf(typeof(ContactFunction).Assembly);

    [Theory]
    [InlineData(typeof(ContactApiClient))]      // the client
    [InlineData(typeof(ContactValidator))]      // Shared
    [InlineData(typeof(RuntimeVersionTests))]   // the tests themselves
    public void Assemblies_TargetTheApisVersion(Type type)
    {
        Assert.Equal(ApiVersion(), VersionOf(type.Assembly));
    }

    [Fact]
    public void ApiRuntime_IsTheApisVersion()
    {
        using var config = JsonDocument.Parse(Published("staticwebapp.config.json"));
        var runtime = config.RootElement.GetProperty("platform").GetProperty("apiRuntime").GetString();

        Assert.Equal($"dotnet-isolated:{ApiVersion()}", runtime);
    }

    [Fact]
    public void SwaCliApiVersion_IsTheApisVersion()
    {
        using var config = JsonDocument.Parse(Published("swa-cli.config.json"));
        var versions = config.RootElement.GetProperty("configurations").EnumerateObject()
            .Select(c => c.Value.GetProperty("apiVersion").GetString())
            .ToList();

        Assert.NotEmpty(versions);
        Assert.All(versions, version => Assert.Equal(ApiVersion(), version));
    }

    [Fact]
    public void GlobalJsonFloor_IsTheApisVersion()
    {
        using var config = JsonDocument.Parse(Published("global.json"));
        var sdk = config.RootElement.GetProperty("sdk").GetProperty("version").GetString();

        // A floor such as 8.0.100: a real SDK version, which setup-dotnet requires.
        Assert.Matches($@"^{Regex.Escape(ApiVersion())}\.[1-9]\d{{2}}$", sdk);
    }

    [Fact]
    public void FrameworkTiedPackages_AreOnTheApisMajorVersion()
    {
        // The Microsoft.AspNetCore.* packages ship with the framework: 8.0.x for net8.0. They
        // move with the target framework in the migration, never on their own (#127 review).
        var major = ApiVersion().Split('.')[0];
        var packages = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Where(p => ((string?)p.Attribute("Include"))?.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) == true)
            .Select(p => (Name: (string?)p.Attribute("Include"), Version: (string?)p.Attribute("Version")))
            .ToList();

        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.StartsWith(major + ".", package.Version, StringComparison.Ordinal));
    }

    [Fact]
    public void WorkflowsSetUpTheApisVersion()
    {
        // Every workflow, so one added later is checked too. The csproj links them all.
        var settings = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "workflows"), "*.yml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"dotnet-version:\s*""?(?<version>[^""\s]+)""?")
                .Select(match => (File: Path.GetFileName(file), Version: match.Groups["version"].Value)))
            .ToList();

        // ci.yml and the deploy workflow's test job, today.
        Assert.True(settings.Count >= 2, $"Expected the workflows to set up .NET at least twice, found {settings.Count}.");
        Assert.All(settings, setting => Assert.Equal($"{ApiVersion()}.x", setting.Version));
    }
}
