using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Backup;

public class BackupSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly IBackupService _backupService;

    [Reactive] public bool AutoBackupEnabled { get; set; }
    [Reactive] public int AutoBackupIntervalDays { get; set; }
    [Reactive] public string CustomBackupPath { get; set; }

    public ReactiveCommand<Unit, Unit> BrowseBackupFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenBackupFolderCommand { get; }

    /// <summary>"2 kept, from updates", or what to expect when there are none yet.</summary>
    public string PreUpdateBackupsText
    {
        get
        {
            var count = _backupService.GetPreUpdateBackupsNewestFirst().Count;
            return count == 0
                ? "None yet. A copy of your songs and settings is saved here each time Rehearse updates itself."
                : $"{count} saved from past updates. These are kept separately and never removed automatically.";
        }
    }

    public BackupSettingsViewModel(ISettingsService settingsService, IBackupService backupService, IFilePickerService filePickerService)
    {
        _settingsService = settingsService;
        _backupService = backupService;

        var current = settingsService.Current;
        AutoBackupEnabled = current.AutoBackupEnabled;
        AutoBackupIntervalDays = current.AutoBackupIntervalDays;
        CustomBackupPath = current.CustomBackupPath ?? string.Empty;

        BrowseBackupFolderCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (await filePickerService.OpenFolderPickerAsync("Choose a backup folder") is { } folder)
                CustomBackupPath = folder;
        }).DisposeWith(Disposables);

        OpenBackupFolderCommand = ReactiveCommand.Create(() =>
        {
            Directory.CreateDirectory(backupService.BackupDirectory);
            ShellIntegration.OpenFolderInFileBrowser(backupService.BackupDirectory);
        }).DisposeWith(Disposables);

        this.WhenAnyValue(x => x.AutoBackupEnabled)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.AutoBackupEnabled = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.AutoBackupIntervalDays)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.AutoBackupIntervalDays = v))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CustomBackupPath)
            .Skip(1)
            .Subscribe(v => _settingsService.Update(s => s.CustomBackupPath = string.IsNullOrWhiteSpace(v) ? null : v))
            .DisposeWith(Disposables);
    }
}
