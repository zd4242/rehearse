using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Appearance;

public class AppearanceSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;

    [Reactive] public AppTheme Theme { get; set; }

    public IReadOnlyList<AppTheme> ThemeOptions { get; } = [AppTheme.Dark, AppTheme.Light];

    public AppearanceSettingsViewModel(ISettingsService settingsService)
    {
        _settingsService = settingsService;
        Theme = settingsService.Current.Theme;

        this.WhenAnyValue(x => x.Theme)
            .Skip(1)
            .Subscribe(theme => _settingsService.Update(s => s.Theme = theme))
            .DisposeWith(Disposables);
    }
}
