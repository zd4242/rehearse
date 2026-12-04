using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Archived;
using Rehearse.Models.Media;

namespace Rehearse.Services;

/// <summary>
/// Reads song data in any format version the app has ever written and upgrades it to the current
/// model. Shared by the main data file and backups so both go through the same migrations.
/// </summary>
public static class SongDataReader
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public sealed record Result(
        List<Song> Songs,
        SongVersion SourceVersion,
        bool AssignedMissingMediaIds,
        bool AssignedMissingLoopSectionIds = false)
    {
        public bool WasMigrated => SourceVersion != SongData.CurrentVersion;

        /// <summary>
        /// Whether the in-memory songs differ from what was read, so the source should be rewritten.
        /// </summary>
        public bool NeedsSave => WasMigrated || AssignedMissingMediaIds || AssignedMissingLoopSectionIds;
    }

    public static async Task<Result> ReadAsync(Stream stream)
    {
        var root = await JsonNode.ParseAsync(stream)
                   ?? throw new JsonException("Song data file is empty.");

        var version = DetermineVersion(root);
        var assignedSectionIds = version == SongVersion.V3 && EnsureV3LoopSectionIds(root);

        var songs = version switch
        {
            SongVersion.V1 => ReadV1(root),
            SongVersion.V2 => ReadV2(root),
            SongVersion.V3 => root.Deserialize<SongData>(JsonOptions)?.Songs ?? [],
            _ => throw new NotSupportedException($"Unsupported data format version: {version}")
        };

        var assignedMediaIds = AssignMissingMediaIds(songs);
        assignedSectionIds |= AssignMissingLoopSectionIds(songs);
        return new Result(songs, version, assignedMediaIds, assignedSectionIds);
    }

    public static SongVersion DetermineVersion(JsonNode root)
    {
        // The original format was unversioned: either a bare array or an object without "Version".
        if (root is not JsonObject obj || !obj.TryGetPropertyValue(nameof(SongData.Version), out var versionNode))
            return SongVersion.V1;

        if (versionNode is JsonValue value
            && value.TryGetValue<int>(out var versionInt)
            && Enum.IsDefined(typeof(SongVersion), versionInt))
        {
            return (SongVersion)versionInt;
        }

        throw new NotSupportedException($"Unsupported data format version: {versionNode?.ToJsonString()}");
    }

    private static List<Song> ReadV1(JsonNode root)
    {
        var oldSongs = root is JsonArray
            ? root.Deserialize<List<OldV1Song>>(JsonOptions)
            : root.Deserialize<OldV1SongData>(JsonOptions)?.Songs;

        return (oldSongs ?? []).Select(MigrateFromV1).ToList();
    }

    // V2 stored loop sections as `LoopSections: [...]` on each VideoMediaBase. V3 stores them as
    // `Items: [...]` of polymorphic ILoopItem. The JSON tree is rewritten before deserialization
    // so the polymorphic deserializer sees `Items` with a `$type` discriminator on each section.
    private static List<Song> ReadV2(JsonNode root)
    {
        RewriteV2LoopSectionsToV3Items(root);
        return root.Deserialize<SongData>(JsonOptions)?.Songs ?? [];
    }

    private static void RewriteV2LoopSectionsToV3Items(JsonNode root)
    {
        // Case-insensitive lookup because JsonOptions is too.
        foreach (var (parent, key, value) in FindPropertiesNamed(root, "LoopSections").ToList())
        {
            if (value is not JsonArray legacy)
                continue;

            var items = new JsonArray();
            foreach (var entry in legacy.ToList())
            {
                if (entry is null)
                    continue;

                legacy.Remove(entry);
                if (entry is JsonObject section && !section.ContainsKey("$type"))
                {
                    // Polymorphic discriminator must be the first property per STJ requirement.
                    var rebuilt = new JsonObject { ["$type"] = "section" };
                    foreach (var (propertyName, propertyValue) in section.ToList())
                    {
                        section.Remove(propertyName);
                        rebuilt[propertyName] = propertyValue;
                    }
                    items.Add(rebuilt);
                }
                else
                {
                    items.Add(entry);
                }
            }

            parent.Remove(key);
            parent["Items"] = items;
        }
    }

    private static IEnumerable<(JsonObject Parent, string Key, JsonNode? Value)> FindPropertiesNamed(JsonNode node, string name)
    {
        if (node is JsonObject obj)
        {
            foreach (var (key, value) in obj.ToList())
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    yield return (obj, key, value);

                if (value is not null)
                    foreach (var inner in FindPropertiesNamed(value, name))
                        yield return inner;
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
            {
                if (child is not null)
                    foreach (var inner in FindPropertiesNamed(child, name))
                        yield return inner;
            }
        }
    }

    private static Song MigrateFromV1(OldV1Song old) => new()
    {
        Id = old.Id,
        Title = old.Title,
        Artist = old.Artist,
        Notes = old.Notes,
        DateAdded = old.DateAdded,
        LastPracticed = old.LastPracticed,
        IsFavorite = old.IsFavorite,
        Tags = new ObservableCollection<string>(old.Tags),
        Media = new ObservableCollection<MediaBase>(CreateMediaFromV1(old))
    };

    private static IEnumerable<MediaBase> CreateMediaFromV1(OldV1Song oldSong)
    {
        if (!string.IsNullOrEmpty(oldSong.YouTubeUrl))
        {
            yield return new YouTubeVideoMedia
            {
                YouTubeUrl = oldSong.YouTubeUrl,
                Items = new ObservableCollection<ILoopItem>(oldSong.LoopSections)
            };
        }

        if (oldSong.ImageIds.Any())
        {
            yield return new TablatureMedia
            {
                ImageIds = new ObservableCollection<Guid>(oldSong.ImageIds)
            };
        }
    }

    private static bool AssignMissingMediaIds(IEnumerable<Song> songs)
    {
        var changed = false;
        foreach (var media in songs.SelectMany(s => s.Media).Where(m => m.Id == Guid.Empty))
        {
            media.Id = Guid.NewGuid();
            changed = true;
        }
        return changed;
    }

    // Legacy V3 files predate LoopSection.Id. Checking the JSON tree before deserialization
    // detects omitted Ids (which would otherwise silently pick up a fresh random Guid on each launch).
    private static bool EnsureV3LoopSectionIds(JsonNode root)
    {
        var changed = false;
        foreach (var (_, _, value) in FindPropertiesNamed(root, "Items").ToList())
        {
            if (value is not JsonArray items)
                continue;

            foreach (var entry in items)
            {
                if (entry is not JsonObject obj)
                    continue;

                var typeDiscriminator = GetStringPropertyIgnoreCase(obj, "$type");
                if (string.Equals(typeDiscriminator, "group", StringComparison.OrdinalIgnoreCase))
                {
                    if (GetPropertyIgnoreCase(obj, "Sections") is not JsonArray groupSections)
                        continue;

                    foreach (var child in groupSections)
                    {
                        if (child is JsonObject sectionObj && EnsureObjectHasValidGuidId(sectionObj))
                            changed = true;
                    }
                }
                else if (string.Equals(typeDiscriminator, "section", StringComparison.OrdinalIgnoreCase))
                {
                    if (EnsureObjectHasValidGuidId(obj))
                        changed = true;
                }
            }
        }

        return changed;
    }

    private static bool EnsureObjectHasValidGuidId(JsonObject obj)
    {
        string? existingKey = null;
        JsonNode? idNode = null;
        foreach (var (key, value) in obj)
        {
            if (string.Equals(key, "Id", StringComparison.OrdinalIgnoreCase))
            {
                existingKey = key;
                idNode = value;
                break;
            }
        }

        if (idNode is JsonValue idValue
            && idValue.TryGetValue<string>(out var idStr)
            && Guid.TryParse(idStr, out var parsed)
            && parsed != Guid.Empty)
        {
            return false;
        }

        if (existingKey != null)
            obj.Remove(existingKey);

        obj["Id"] = Guid.NewGuid().ToString();
        return true;
    }

    private static JsonNode? GetPropertyIgnoreCase(JsonObject obj, string name)
    {
        foreach (var (key, value) in obj)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        return null;
    }

    private static string? GetStringPropertyIgnoreCase(JsonObject obj, string name)
    {
        return GetPropertyIgnoreCase(obj, name) is JsonValue value
               && value.TryGetValue<string>(out var str)
            ? str
            : null;
    }

    private static bool AssignMissingLoopSectionIds(IEnumerable<Song> songs)
    {
        var changed = false;
        var sections = songs
            .SelectMany(s => s.Media.OfType<VideoMediaBase>())
            .SelectMany(v => v.AllLoopSections)
            .Where(s => s.Id == Guid.Empty);

        foreach (var section in sections)
        {
            section.Id = Guid.NewGuid();
            changed = true;
        }

        return changed;
    }
}
