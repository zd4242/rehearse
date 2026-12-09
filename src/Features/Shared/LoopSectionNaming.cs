using System.Text.RegularExpressions;
using Rehearse.Models;

namespace Rehearse.Features.Shared;

/// <summary>
/// Pure naming engine for auto-generated and grouped loop sections and groups.
/// Loose auto-named sections use compact numerical names (#1, #2, ...); grouped auto-named
/// sections derive a concise prefix from their parent group with a 1-based positional suffix
/// (e.g. "Intro 1", "pt 2.1", "Group 5.1"). Custom-named items are never overwritten.
/// </summary>
public static partial class LoopSectionNaming
{
    public const int MaxGroupPrefixLength = 16;

    private static readonly char[] _trailingPrefixTrimChars = [' ', '-', '.', ':', '_', ',', '/'];

    [GeneratedRegex(@"^Section\s+\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyAutoSectionNameRegex();

    [GeneratedRegex(@"^Group\s+\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyAutoGroupNameRegex();

    public static string FormatLooseSectionName(int oneBasedIndex) =>
        $"#{Math.Max(1, oneBasedIndex)}";

    public static string FormatGroupName(int oneBasedIndex) =>
        $"Group {Math.Max(1, oneBasedIndex)}";

    public static string FormatGroupedSectionName(string? groupName, int oneBasedIndex)
    {
        var index = Math.Max(1, oneBasedIndex);
        var prefix = GetGroupPrefix(groupName);
        if (string.IsNullOrEmpty(prefix))
            return FormatLooseSectionName(index);

        var separator = char.IsDigit(prefix[^1]) ? "." : " ";
        return $"{prefix}{separator}{index}";
    }

    /// <summary>
    /// Extracts a concise prefix from a group name so long group titles don't crowd section rows
    /// or timeline labels, breaking on word boundaries when truncation is needed.
    /// </summary>
    public static string? GetGroupPrefix(string? groupName)
    {
        var trimmed = groupName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        if (trimmed.Length <= MaxGroupPrefixLength)
            return trimmed;

        var words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return null;

        if (words[0].Length > MaxGroupPrefixLength)
            return words[0][..MaxGroupPrefixLength].TrimEnd(_trailingPrefixTrimChars);

        var prefix = words[0];
        for (int i = 1; i < words.Length; i++)
        {
            var candidate = $"{prefix} {words[i]}";
            if (candidate.Length > MaxGroupPrefixLength)
                break;

            prefix = candidate;
        }

        var cleaned = prefix.TrimEnd(_trailingPrefixTrimChars);
        return string.IsNullOrEmpty(cleaned) ? trimmed[..MaxGroupPrefixLength] : cleaned;
    }

    public static bool IsLegacyAutoSectionName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && LegacyAutoSectionNameRegex().IsMatch(name.Trim());

    public static bool IsLegacyAutoGroupName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && LegacyAutoGroupNameRegex().IsMatch(name.Trim());

    /// <summary>
    /// Upgrades a legacy default "Section N" section to auto-named so grouping or renaming a group
    /// updates it seamlessly on songs saved before auto-naming existed.
    /// </summary>
    public static void AdoptLegacyAutoNameIfApplicable(LoopSection section)
    {
        if (!section.IsAutoNamed && IsLegacyAutoSectionName(section.Name))
            section.IsAutoNamed = true;
    }

    /// <summary>
    /// Recomputes names for all auto-named groups and sections in <paramref name="items"/>
    /// based on their current container and 1-based position. Custom-named items are left untouched.
    /// </summary>
    public static void RefreshAutoNames(IReadOnlyList<ILoopItem> items)
    {
        int groupIndex = 0;
        int looseSectionIndex = 0;

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is LoopSectionGroup group)
            {
                groupIndex++;
                if (group.IsAutoNamed)
                {
                    var expectedGroupName = FormatGroupName(groupIndex);
                    if (group.Name != expectedGroupName)
                        group.Name = expectedGroupName;
                }

                for (int j = 0; j < group.Sections.Count; j++)
                {
                    var child = group.Sections[j];
                    if (!child.IsAutoNamed)
                        continue;

                    var expectedChildName = FormatGroupedSectionName(group.Name, j + 1);
                    if (child.Name != expectedChildName)
                        child.Name = expectedChildName;
                }
            }
            else if (items[i] is LoopSection section)
            {
                looseSectionIndex++;
                if (!section.IsAutoNamed)
                    continue;

                var expectedName = FormatLooseSectionName(looseSectionIndex);
                if (section.Name != expectedName)
                    section.Name = expectedName;
            }
        }
    }

    /// <summary>
    /// Formats a section label for the timeline hover popup, omitting the "Group › " prefix
    /// when the section name already starts with its parent group's name or prefix.
    /// </summary>
    public static string FormatTimelinePreviewLabel(LoopSection section)
    {
        var sectionLabel = string.IsNullOrWhiteSpace(section.Name) ? "Loop Section" : section.Name.Trim();
        var groupName = section.Group?.Name?.Trim();
        if (string.IsNullOrEmpty(groupName))
            return sectionLabel;

        if (StartsWithPrefixToken(sectionLabel, groupName))
            return sectionLabel;

        var prefix = GetGroupPrefix(groupName);
        if (!string.IsNullOrEmpty(prefix) && StartsWithPrefixToken(sectionLabel, prefix))
            return sectionLabel;

        return $"{groupName} › {sectionLabel}";
    }

    private static bool StartsWithPrefixToken(string label, string prefix)
    {
        if (!label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        if (label.Length == prefix.Length)
            return true;

        var next = label[prefix.Length];
        return next is ' ' or '.' or '-' or ':';
    }
}
