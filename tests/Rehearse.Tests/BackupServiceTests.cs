using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public sealed class BackupServiceTests : IDisposable
{
    private readonly string _backupDirectory = Path.Combine(Path.GetTempPath(), "RehearseTests", Guid.NewGuid().ToString());
    private readonly FakeSettingsService _settings = new();
    private readonly BackupService _backupService;

    public BackupServiceTests()
    {
        _settings.Current.CustomBackupPath = _backupDirectory;
        _backupService = new BackupService(new FakeLoggingService(), _settings);
    }

    public void Dispose()
    {
        if (Directory.Exists(_backupDirectory))
            Directory.Delete(_backupDirectory, recursive: true);
    }

    [Fact]
    public async Task CreatesBackupOnlyOncePerInterval()
    {
        _settings.Current.AutoBackupIntervalDays = 7;

        await _backupService.CreateBackupIfDueAsync([CreateSong()]);
        await _backupService.CreateBackupIfDueAsync([CreateSong()]);

        Assert.Single(Directory.GetFiles(_backupDirectory));
    }

    [Fact]
    public async Task SkipsBackupWhenDisabled()
    {
        _settings.Current.AutoBackupEnabled = false;

        await _backupService.CreateBackupIfDueAsync([CreateSong()]);

        Assert.False(Directory.Exists(_backupDirectory) && Directory.EnumerateFiles(_backupDirectory).Any());
    }

    [Fact]
    public async Task RestoresCurrentFormatBackup()
    {
        var song = CreateSong();
        await _backupService.CreateBackupIfDueAsync([song]);

        var restored = await _backupService.RestoreLatestBackupAsync();

        var restoredSong = Assert.Single(restored!);
        Assert.Equal(song.Id, restoredSong.Id);
        var video = Assert.IsType<YouTubeVideoMedia>(Assert.Single(restoredSong.Media));
        Assert.Equal("Intro", Assert.IsType<LoopSection>(Assert.Single(video.Items)).Name);
    }

    [Fact]
    public async Task RestoresV2BackupWithLoopSections()
    {
        Directory.CreateDirectory(_backupDirectory);
        await File.WriteAllTextAsync(Path.Combine(_backupDirectory, "songs_backup_20240101_000000.json"), """
            {
              "Version": 2,
              "Songs": [{
                "Title": "Old Backup",
                "Media": [{
                  "$type": "youtube",
                  "Id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
                  "LoopSections": [{ "Name": "Bridge", "StartTime": "00:01:00", "EndTime": "00:01:10" }]
                }]
              }]
            }
            """);

        var restored = await _backupService.RestoreLatestBackupAsync();

        var video = Assert.IsType<YouTubeVideoMedia>(Assert.Single(Assert.Single(restored!).Media));
        Assert.Equal("Bridge", Assert.IsType<LoopSection>(Assert.Single(video.Items)).Name);
    }

    [Fact]
    public async Task RestoreReturnsNullWithoutBackups()
    {
        Assert.Null(await _backupService.RestoreLatestBackupAsync());
    }

    [Fact]
    public void PruneBackupsKeepsNewestFilesAndDeletesOlderOnes()
    {
        Directory.CreateDirectory(_backupDirectory);
        var baseTime = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 5; i++)
        {
            var path = Path.Combine(_backupDirectory, $"songs_backup_2026010{i + 1}_000000.json");
            File.WriteAllText(path, "{}");
            File.SetLastWriteTimeUtc(path, baseTime.AddDays(i));
        }

        var deleted = _backupService.PruneBackups(keepCount: 2);
        var remaining = _backupService.GetBackupsNewestFirst();

        Assert.Equal(3, deleted);
        Assert.Equal(2, remaining.Count);
        Assert.Equal("songs_backup_20260105_000000.json", remaining[0].Name);
        Assert.Equal("songs_backup_20260104_000000.json", remaining[1].Name);
    }

    [Fact]
    public async Task CreatePreUpdateBackupSavesAllDataFilesAndSurvivesPruning()
    {
        var root = Path.Combine(Path.GetTempPath(), "RehearseTests", Guid.NewGuid().ToString());
        try
        {
            var paths = new AppDataPaths(root);
            Directory.CreateDirectory(paths.RootDirectory);
            await File.WriteAllTextAsync(paths.SongsFilePath, """{"Songs":[]}""");
            await File.WriteAllTextAsync(paths.SongStateFilePath, """{"Version":1,"Songs":{}}""");
            await File.WriteAllTextAsync(paths.SettingsFilePath, """{"Theme":0}""");

            _settings.Current.AutoBackupEnabled = false;
            var service = new BackupService(new FakeLoggingService(), _settings, paths);

            var snapshotDir = await service.CreatePreUpdateBackupAsync("1.0.0", "1.1.0");
            Assert.NotNull(snapshotDir);
            Assert.True(File.Exists(Path.Combine(snapshotDir!, "songs.json")));
            Assert.True(File.Exists(Path.Combine(snapshotDir!, "song-state.json")));
            Assert.True(File.Exists(Path.Combine(snapshotDir!, "settings.json")));
            Assert.True(File.Exists(Path.Combine(snapshotDir!, "manifest.json")));

            service.PruneBackups(keepCount: 0);

            var preUpdates = service.GetPreUpdateBackupsNewestFirst();
            var entry = Assert.Single(preUpdates);
            Assert.Equal("1.0.0", entry.FromVersion);
            Assert.Equal("1.1.0", entry.ToVersion);
            Assert.True(Directory.Exists(snapshotDir));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static Song CreateSong()
    {
        var video = new YouTubeVideoMedia { YouTubeUrl = "https://youtu.be/Man4Xw8Xypo" };
        video.Items.Add(new LoopSection { Name = "Intro", StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromSeconds(4) });

        var song = new Song { Title = "Backed Up" };
        song.Media.Add(video);
        return song;
    }
}
