using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Backup;

public class BackupSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;

    [Reactive] public bool AutoBackupEnabled { get; set; }
    [Reactive] public int AutoBackupIntervalDays { get; set; }
    [Reactive] public string CustomBackupPath { get; set; }

    public BackupSettingsViewModel(ISettingsService settingsService)
    {
        _settingsService = settingsService;

        var current = settingsService.Current;
        AutoBackupEnabled = current.AutoBackupEnabled;
        AutoBackupIntervalDays = current.AutoBackupIntervalDays;
        CustomBackupPath = current.CustomBackupPath ?? string.Empty;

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
