using System.Reactive.Linq;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public class SongStateServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SongStateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"rehearse-state-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task RoundTripsSongVideoTablatureAndLayoutState()
    {
        var songId = Guid.NewGuid();
        var videoId = Guid.NewGuid();
        var tablatureId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();

        using (var writer = new JsonSongStateService(new FakeLoggingService(), _tempDir))
        {
            writer.UpdateSongState(songId, s =>
            {
                s.SelectedTabMediaId = videoId;
                s.IsHomeTabSelected = false;
                s.ActiveVideoMediaId = videoId;
                s.HasExplicitDockedState = true;
                s.DockedTablatureMediaId = tablatureId;
                s.IsSidebarOpen = true;
                s.SidebarPanel = SidebarPanel.Notes;
                s.IsTransportBarOpen = false;

                var v = s.GetOrCreateVideoState(videoId);
                v.PositionSeconds = 82.45;
                v.PlaybackRate = 0.75;
                v.Volume = 42.5;
                v.LoopingActive = true;
                v.MultiLoopSectionModeActive = true;
                v.SelectedLoopSectionIds = [sectionId];
                v.PlayLoopIntroTicks = true;
                v.NumLoopIntroTicks = 4;

                var t = s.GetOrCreateTablatureState(tablatureId);
                t.SelectedImageId = imageId;
                t.Zoom = 1.5;
            });

            await writer.FlushAsync();
        }

        using var reader = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        await reader.LoadAsync();

        Assert.True(await reader.HasSavedStates.FirstAsync());
        var loaded = reader.GetSongState(songId);
        Assert.NotNull(loaded);
        Assert.Equal(videoId, loaded.SelectedTabMediaId);
        Assert.False(loaded.IsHomeTabSelected);
        Assert.Equal(tablatureId, loaded.DockedTablatureMediaId);
        Assert.True(loaded.HasExplicitDockedState);
        Assert.Equal(SidebarPanel.Notes, loaded.SidebarPanel);
        Assert.False(loaded.IsTransportBarOpen);

        Assert.NotNull(loaded.Videos);
        var loadedVideo = loaded.Videos[videoId];
        Assert.Equal(82.45, loadedVideo.PositionSeconds);
        Assert.Equal(0.75, loadedVideo.PlaybackRate);
        Assert.Equal(42.5, loadedVideo.Volume);
        Assert.True(loadedVideo.LoopingActive);
        Assert.True(loadedVideo.MultiLoopSectionModeActive);
        Assert.Equal([sectionId], loadedVideo.SelectedLoopSectionIds);
        Assert.True(loadedVideo.PlayLoopIntroTicks);
        Assert.Equal(4, loadedVideo.NumLoopIntroTicks);

        Assert.NotNull(loaded.Tablatures);
        var loadedTab = loaded.Tablatures[tablatureId];
        Assert.Equal(imageId, loadedTab.SelectedImageId);
        Assert.Equal(1.5, loadedTab.Zoom);
    }

    [Fact]
    public async Task RecoversGracefullyFromCorruptFile()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "song-state.json"), "{ not valid json");

        using var service = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        await service.LoadAsync();

        Assert.False(await service.HasSavedStates.FirstAsync());
        Assert.Null(service.GetSongState(Guid.NewGuid()));
    }

    [Fact]
    public async Task PrunesOrphanedSongsAndMediaEntries()
    {
        var keptSong = new Song { Title = "Kept" };
        var keptVideo = new YouTubeVideoMedia { YouTubeUrl = "https://youtu.be/Man4Xw8Xypo" };
        keptSong.Media.Add(keptVideo);

        var deletedSongId = Guid.NewGuid();
        var deletedMediaId = Guid.NewGuid();

        using var service = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        service.UpdateSongState(deletedSongId, s => s.IsSidebarOpen = false);
        service.UpdateSongState(keptSong.Id, s =>
        {
            s.SelectedTabMediaId = deletedMediaId;
            s.DockedTablatureMediaId = deletedMediaId;
            s.GetOrCreateVideoState(keptVideo.Id).PositionSeconds = 12.5;
            s.GetOrCreateVideoState(deletedMediaId).PositionSeconds = 99;
        });

        service.PruneOrphans([keptSong]);
        await service.FlushAsync();

        Assert.Null(service.GetSongState(deletedSongId));
        var state = service.GetSongState(keptSong.Id);
        Assert.NotNull(state);
        Assert.Null(state.SelectedTabMediaId);
        Assert.Null(state.DockedTablatureMediaId);
        Assert.NotNull(state.Videos);
        Assert.True(state.Videos.ContainsKey(keptVideo.Id));
        Assert.False(state.Videos.ContainsKey(deletedMediaId));
    }

    [Fact]
    public async Task ClearAllAsyncRemovesAllStatesAndPersistsEmptyStore()
    {
        var songId = Guid.NewGuid();
        using var service = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        service.UpdateSongState(songId, s => s.IsSidebarOpen = false);
        await service.FlushAsync();
        Assert.True(await service.HasSavedStates.FirstAsync());

        await service.ClearAllAsync();

        Assert.False(await service.HasSavedStates.FirstAsync());
        Assert.Null(service.GetSongState(songId));

        using var reloaded = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        await reloaded.LoadAsync();
        Assert.False(await reloaded.HasSavedStates.FirstAsync());
        Assert.Null(reloaded.GetSongState(songId));
    }

    [Fact]
    public void RemoveMediaStateCleansMatchingMediaAndTabReferences()
    {
        var songId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();

        using var service = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        service.UpdateSongState(songId, s =>
        {
            s.SelectedTabMediaId = mediaId;
            s.ActiveVideoMediaId = mediaId;
            s.GetOrCreateVideoState(mediaId).PositionSeconds = 30;
        });

        service.RemoveMediaState(songId, mediaId);

        Assert.Null(service.GetSongState(songId));
    }

    [Fact]
    public void FlushSynchronouslyDoesNotDeadlockOnBlockingSynchronizationContext()
    {
        var songId = Guid.NewGuid();
        using var service = new JsonSongStateService(new FakeLoggingService(), _tempDir);
        service.UpdateSongState(songId, s => s.IsSidebarOpen = true);

        // Simulates a UI thread SynchronizationContext that cannot pump while blocked.
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new NonPumpingSyncContext());
        try
        {
            service.FlushSynchronously();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Assert.True(File.Exists(Path.Combine(_tempDir, "song-state.json")));
    }

    private sealed class NonPumpingSyncContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Intentionally drops continuations to simulate a blocked UI thread.
        }
    }
}
