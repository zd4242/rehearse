using System.Reflection;

namespace Rehearse.Core;

/// <summary>Which build this is: the release workflow stamps the version from its tag, and the SDK adds the commit.</summary>
public static class AppVersion
{
    public const string RepoUrl = "https://github.com/zd4242/rehearse";
    public const string ReleasesUrl = RepoUrl + "/releases";

    private static readonly string? _informational =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    /// <summary>"1.2.0 (15b6f95)"; "0.0.0-dev (15b6f95)" for a build made outside the release workflow.</summary>
    public static string Text { get; } = Describe(_informational);

    /// <summary>This release's version, to compare with newer ones; null for a build made outside the release workflow.</summary>
    public static Version? Release { get; } = ReleaseOf(_informational);

    public static string ReleaseUrlFor(string version) => $"{ReleasesUrl}/tag/v{version.TrimStart('v')}";

    internal static Version? ReleaseOf(string? informational)
    {
        var core = informational?.Split('+')[0];
        if (core is null || core.Contains('-'))
            return null;

        return Version.TryParse(core, out var version) ? version : null;
    }

    /// <param name="informational">"1.2.0+15b6f95dbeb7522dd8e2318fd25fffae19d64634", as the SDK writes it.</param>
    internal static string Describe(string? informational)
    {
        if (string.IsNullOrEmpty(informational))
            return "unknown";

        var plus = informational.IndexOf('+');
        if (plus < 0)
            return informational;

        var commit = informational[(plus + 1)..];
        return $"{informational[..plus]} ({commit[..Math.Min(7, commit.Length)]})";
    }
}
