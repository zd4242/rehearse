using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Appearance;

public class AppearanceSettingsViewModel : ViewModelBase
{
    private const double ZoomStep = 0.1;
    private const double ZoomMin = 0.5;
    private const double ZoomMax = 3.0;

    private readonly ISettingsService _settingsService;

    [Reactive] public AppTheme Theme { get; set; }
    [Reactive] public double UiScale { get; private set; }

    public string UiScaleDisplay => $"{Math.Round(UiScale * 100):0}%";

    public IReadOnlyList<AppTheme> ThemeOptions { get; } = [AppTheme.Dark, AppTheme.Light];

    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ResetZoomCommand { get; }

    public AppearanceSettingsViewModel(ISettingsService settingsService)
    {
        _settingsService = settingsService;
        Theme = settingsService.Current.Theme;
        UiScale = settingsService.Current.UiScale;

        this.WhenAnyValue(x => x.Theme)
            .Skip(1)
            .Subscribe(theme => _settingsService.Update(s => s.Theme = theme))
            .DisposeWith(Disposables);

        settingsService.SettingsChanged
            .Select(s => s.UiScale)
            .DistinctUntilChanged()
            .Subscribe(scale => UiScale = scale)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.UiScale)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(UiScaleDisplay)))
            .DisposeWith(Disposables);

        var canZoomIn = this.WhenAnyValue(x => x.UiScale).Select(s => s < ZoomMax);
        var canZoomOut = this.WhenAnyValue(x => x.UiScale).Select(s => s > ZoomMin);
        var canReset = this.WhenAnyValue(x => x.UiScale).Select(s => Math.Abs(s - 1.0) > 0.001);

        ZoomInCommand = ReactiveCommand.Create(
            () => _settingsService.Update(s => s.UiScale = Math.Clamp(Math.Round(s.UiScale + ZoomStep, 1), ZoomMin, ZoomMax)),
            canZoomIn);
        ZoomOutCommand = ReactiveCommand.Create(
            () => _settingsService.Update(s => s.UiScale = Math.Clamp(Math.Round(s.UiScale - ZoomStep, 1), ZoomMin, ZoomMax)),
            canZoomOut);
        ResetZoomCommand = ReactiveCommand.Create(
            () => _settingsService.Update(s => s.UiScale = 1.0),
            canReset);
    }
}
