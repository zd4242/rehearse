using Rehearse.Enums;
using Rehearse.Features.MainWindow;
using Rehearse.Services.Contracts;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public sealed class AppUpdateViewModelTests
{
    [Fact]
    public async Task AutomaticModeDownloadsSmallUpdateQuietly()
    {
        var updates = new FakeAppUpdateService
        {
            NextCheckResult = new AvailableAppUpdate("1.1.0", "https://example.com/v1.1.0", 2_000_000, IsDelta: true)
        };
        var vm = CreateViewModel(updates, out var settings, out _);
        settings.Current.UpdateMode = AppUpdateMode.Automatic;

        await vm.CheckAsync(manual: false);

        Assert.Equal(1, updates.DownloadCalls);
        Assert.Equal(AppUpdateState.Ready, vm.State);
        Assert.Equal("1.1.0", vm.ReadyVersion);
    }

    [Fact]
    public async Task AutomaticModeWaitsAtAvailableForLargeUpdate()
    {
        var updates = new FakeAppUpdateService
        {
            NextCheckResult = new AvailableAppUpdate(
                "1.1.0",
                "https://example.com/v1.1.0",
                AppUpdateViewModel.AutoDownloadMaxBytes + 1,
                IsDelta: false)
        };
        var vm = CreateViewModel(updates, out var settings, out _);
        settings.Current.UpdateMode = AppUpdateMode.Automatic;

        await vm.CheckAsync(manual: false);

        Assert.Equal(0, updates.DownloadCalls);
        Assert.Equal(AppUpdateState.Available, vm.State);
    }

    [Fact]
    public async Task NotifyOnlyModeDoesNotAutoDownloadSmallUpdate()
    {
        var updates = new FakeAppUpdateService
        {
            NextCheckResult = new AvailableAppUpdate("1.1.0", "https://example.com/v1.1.0", 500_000, IsDelta: true)
        };
        var vm = CreateViewModel(updates, out var settings, out _);
        settings.Current.UpdateMode = AppUpdateMode.NotifyOnly;

        await vm.CheckAsync(manual: false);

        Assert.Equal(0, updates.DownloadCalls);
        Assert.Equal(AppUpdateState.Available, vm.State);
    }

    [Fact]
    public async Task OffModeSkipsAutomaticChecksButAllowsManualChecks()
    {
        var updates = new FakeAppUpdateService
        {
            NextCheckResult = new AvailableAppUpdate("1.1.0", "https://example.com/v1.1.0", 500_000, IsDelta: true)
        };
        var vm = CreateViewModel(updates, out var settings, out _);
        settings.Current.UpdateMode = AppUpdateMode.Off;

        await vm.CheckAsync(manual: false);
        Assert.Equal(0, updates.CheckCalls);
        Assert.Equal(AppUpdateState.None, vm.State);

        await vm.CheckAsync(manual: true);
        Assert.Equal(1, updates.CheckCalls);
        Assert.Equal(AppUpdateState.Available, vm.State);
    }

    [Fact]
    public async Task SkippedVersionIsSuppressedAutomaticallyAndShownManually()
    {
        var updates = new FakeAppUpdateService
        {
            NextCheckResult = new AvailableAppUpdate("1.1.0", "https://example.com/v1.1.0", 500_000, IsDelta: true)
        };
        var vm = CreateViewModel(updates, out var settings, out _);
        settings.Current.UpdateMode = AppUpdateMode.NotifyOnly;

        await vm.CheckAsync(manual: false);
        vm.SkipVersionCommand.Execute().Subscribe();

        Assert.Equal("1.1.0", settings.Current.SkippedAppVersion);
        Assert.Equal(AppUpdateState.None, vm.State);

        await vm.CheckAsync(manual: false);
        Assert.Equal(AppUpdateState.None, vm.State);

        await vm.CheckAsync(manual: true);
        Assert.Equal(AppUpdateState.Available, vm.State);
    }

    [Fact]
    public void PrepareForExitCreatesPreUpdateBackupOnce()
    {
        var updates = new FakeAppUpdateService
        {
            CurrentVersion = "1.0.0",
            PendingVersion = "1.1.0"
        };
        var backupCalls = 0;
        var backups = new CountingBackupService(() => backupCalls++);
        using var vm = new AppUpdateViewModel(
            updates,
            new FakeSettingsService(),
            new FakeNotificationService(),
            backups,
            new FakeLoggingService());

        vm.PrepareForExit();
        vm.PrepareForExit();

        Assert.Equal(1, backupCalls);
        Assert.Equal("1.0.0", backups.LastFrom);
        Assert.Equal("1.1.0", backups.LastTo);
    }

    private static AppUpdateViewModel CreateViewModel(
        FakeAppUpdateService updates,
        out FakeSettingsService settings,
        out FakeBackupService backups)
    {
        settings = new FakeSettingsService();
        backups = new FakeBackupService();
        return new AppUpdateViewModel(
            updates,
            settings,
            new FakeNotificationService(),
            backups,
            new FakeLoggingService());
    }

    private sealed class CountingBackupService(Action onCreate) : IBackupService
    {
        public string BackupDirectory => string.Empty;
        public string? LastFrom { get; private set; }
        public string? LastTo { get; private set; }
        public Task CreateBackupIfDueAsync(IReadOnlyList<Rehearse.Models.Song> songs) => Task.CompletedTask;
        public Task<List<Rehearse.Models.Song>?> RestoreLatestBackupAsync() => Task.FromResult<List<Rehearse.Models.Song>?>(null);
        public IReadOnlyList<FileInfo> GetBackupsNewestFirst() => [];
        public int PruneBackups(int keepCount) => 0;
        public IReadOnlyList<PreUpdateBackupInfo> GetPreUpdateBackupsNewestFirst() => [];

        public Task<string?> CreatePreUpdateBackupAsync(string fromVersion, string toVersion)
        {
            LastFrom = fromVersion;
            LastTo = toVersion;
            onCreate();
            return Task.FromResult<string?>("pre-update");
        }
    }
}
