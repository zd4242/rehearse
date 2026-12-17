using System.Reactive;
using Avalonia.Input;
using ReactiveUI;
using Rehearse.Core.Input;
using Rehearse.Features.MainWindow;
using Rehearse.Features.Settings;
using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public class HotkeyServiceTests
{
    [Fact]
    public void ExclusiveScopeBlocksOtherKeyAndMouseRegistrations()
    {
        var service = new HotkeyService();
        var backgroundScope = new object();
        var overlayScope = new object();
        var playCommand = ReactiveCommand.Create(() => { });
        var backCommand = ReactiveCommand.Create(() => { });
        var overlayBackCommand = ReactiveCommand.Create(() => { });

        var space = new KeyGesture(Key.Space);
        var mouseBack = new MouseGesture(MouseButton.XButton1);

        service.ActiveScope = backgroundScope;
        service.RegisterKey(space, playCommand, scope: backgroundScope);
        service.RegisterMouse(mouseBack, backCommand);

        Assert.Same(playCommand, service.ResolveKeyCommand(space));
        Assert.Same(backCommand, service.ResolveMouseCommand(mouseBack));

        using (service.PushExclusiveScope(overlayScope))
        using (service.RegisterMouse(mouseBack, overlayBackCommand, scope: overlayScope))
        {
            Assert.Null(service.ResolveKeyCommand(space));
            Assert.Same(overlayBackCommand, service.ResolveMouseCommand(mouseBack));
        }

        Assert.Same(playCommand, service.ResolveKeyCommand(space));
        Assert.Same(backCommand, service.ResolveMouseCommand(mouseBack));
    }

    [Fact]
    public void NestedExclusiveScopesRestorePreviousExclusiveScopeOnDispose()
    {
        var service = new HotkeyService();
        var outerScope = new object();
        var innerScope = new object();
        var outerCommand = ReactiveCommand.Create(() => { });
        var innerCommand = ReactiveCommand.Create(() => { });
        var escape = new KeyGesture(Key.Escape);

        using (service.PushExclusiveScope(outerScope))
        using (service.RegisterKey(escape, outerCommand, scope: outerScope))
        {
            Assert.Same(outerCommand, service.ResolveKeyCommand(escape));

            using (service.PushExclusiveScope(innerScope))
            using (service.RegisterKey(escape, innerCommand, scope: innerScope))
            {
                Assert.Same(innerCommand, service.ResolveKeyCommand(escape));
            }

            Assert.Same(outerCommand, service.ResolveKeyCommand(escape));
        }

        Assert.Null(service.ResolveKeyCommand(escape));
    }

    [Fact]
    public void SettingsViewModelIsolatesHotkeysUntilDisposed()
    {
        var service = new HotkeyService();
        var settingsService = new FakeSettingsService();
        var songScope = new object();
        var playCommand = ReactiveCommand.Create(() => { });
        var songBackCommand = ReactiveCommand.Create(() => { });
        var space = new KeyGesture(Key.Space);
        var mouseBack = new MouseGesture(MouseButton.XButton1);

        service.ActiveScope = songScope;
        service.RegisterKey(space, playCommand, scope: songScope);
        service.RegisterMouse(mouseBack, songBackCommand);

        var backupService = new FakeBackupService();
        var loggingService = new FakeLoggingService();
        var notificationService = new FakeNotificationService();
        var appUpdate = new AppUpdateViewModel(
            new FakeAppUpdateService(),
            settingsService,
            notificationService,
            backupService,
            loggingService);

        using (var settingsVm = new SettingsViewModel(
                   settingsService,
                   new FakeSongStateService(),
                   new FakeStorageAnalysisService(),
                   new FakeVideoOptimizationService(),
                   new FakeYouTubeVideoDownloaderService(),
                   backupService,
                   new FakeModalService(),
                   notificationService,
                   service,
                   appUpdate,
                   new FakeFfmpegPathService(),
                   new FakeFilePickerService(),
                   new FakeMobileSyncServer()))
        {
            Assert.Null(service.ResolveKeyCommand(space));
            Assert.Same(settingsVm.NavigateBackCommand, service.ResolveMouseCommand(mouseBack));
        }

        Assert.Same(playCommand, service.ResolveKeyCommand(space));
        Assert.Same(songBackCommand, service.ResolveMouseCommand(mouseBack));
    }
}
