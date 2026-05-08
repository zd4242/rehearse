using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;
using Rehearse.Models;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace Rehearse.Features.Shared.MediaControls;

public partial class MediaControlsView : ReactiveUserControl<MediaControlsViewModel>
{
    private bool _listboxItemHovering = false;

    public MediaControlsView()
    {
        InitializeComponent();

        var timeline = this.FindControl<VideoTimelineControl>("Timeline")!;
        timeline.SeekRequested += (_, time) => ViewModel?.Seek(time);
        timeline.LoopSectionClicked += (_, section) => ViewModel?.SeekToLoopSection(section);
        timeline.PreviewedSectionsChanged += (_, sections) =>
        {
            if (sections == null && _listboxItemHovering) return;
            if (ViewModel is { } vm)
                vm.LoopingManager.PreviewedLoopSections = BuildPreviewList(vm, sections);
        };

        var listBox = this.FindControl<ListBox>("LoopSectionsListBox")!;
        listBox.ContainerPrepared += (_, e) =>
        {
            if (e.Container is not ListBoxItem item) return;
            item.PointerEntered += OnListboxItemPointerEntered;
            item.PointerExited += OnListboxItemPointerExited;
        };
        listBox.ContainerClearing += (_, e) =>
        {
            if (e.Container is not ListBoxItem item) return;
            item.PointerEntered -= OnListboxItemPointerEntered;
            item.PointerExited -= OnListboxItemPointerExited;
        };

        this.WhenActivated(d =>
        {
            bool initialized = false;
            this.WhenAnyValue(x => x.ViewModel)
                .Subscribe(vm =>
                {
                    if (vm is null || initialized) return;
                    initialized = true;

                    bool svInitialized = false;
                    bool suppress = false;

                    vm.AutoTrackSelectionWrapper = action =>
                    {
                        // Lazy-find the ItemsPresenter on first call (visual tree is ready by then).
                        // Add a RequestBringIntoView handler that cancels the scroll while suppressed.
                        // This intercepts the event before ScrollContentPresenter can act on it,
                        // preventing any scroll or flicker — unlike offset-restoration which races
                        // against Avalonia's layout pass.
                        if (!svInitialized)
                        {
                            svInitialized = true;
                            var listBox = this.FindControl<ListBox>("LoopSectionsListBox");
                            var itemsPresenter = listBox?.GetVisualDescendants()
                                .OfType<ItemsPresenter>().FirstOrDefault();

                            itemsPresenter?.AddHandler(
                                RequestBringIntoViewEvent,
                                (_, e) => { if (suppress) e.Handled = true; },
                                RoutingStrategies.Bubble
                            );
                        }

                        suppress = true;
                        action();
                        // Safety net: clear flag if the item was already visible (event never fired).
                        Dispatcher.UIThread.Post(() => suppress = false, DispatcherPriority.Background);
                    };

                    d.Add(Disposable.Create(() => vm.AutoTrackSelectionWrapper = null));

                    d.Add(vm.RenameStarted
                        .ObserveOn(RxApp.MainThreadScheduler)
                        .Subscribe(section =>
                        {
                            var lb = this.FindControl<ListBox>("LoopSectionsListBox")!;
                            var container = lb.ContainerFromItem(section) as ListBoxItem;
                            Dispatcher.UIThread.Post(() =>
                            {
                                var textBox = container?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
                                textBox?.Focus();
                                textBox?.SelectAll();
                            }, DispatcherPriority.Input);
                        }));
                })
                .DisposeWith(d);
        });
    }

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        var delta = 0.05;

        switch (e.Delta.Y)
        {
            case > 0:
                viewModel?.AdjustPlaybackRate(delta);
                break;

            case < 0:
                viewModel.AdjustPlaybackRate(-delta);
                break;
        }
    }

    private void OnNumLoopIntroTicksWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                viewModel.LoopingManager.IncreaseNumLoopIntroTicks();
                break;

            case < 0:
                viewModel.LoopingManager.DecreaseNumLoopIntroTicks();
                break;
        }
    }

    private async void OnActiveLoopStartTimeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                await viewModel.AdjustActiveLoopStartTime(.05);
                break;

            case < 0:
                await viewModel.AdjustActiveLoopStartTime(-.05);
                break;
        }
    }

    private async void OnActiveLoopEndTimeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        switch (e.Delta.Y)
        {
            case > 0:
                await viewModel.AdjustActiveLoopEndTime(.05);
                break;

            case < 0:
                await viewModel.AdjustActiveLoopEndTime(-.05);
                break;
        }
    }

    private void OnListboxItemPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is not ListBoxItem item || item.DataContext is not LoopSection section || ViewModel is not { } vm)
            return;
        _listboxItemHovering = true;
        vm.LoopingManager.PreviewedLoopSections = BuildPreviewList(vm, [section]);
    }

    private static IReadOnlyList<LoopSection>? BuildPreviewList(MediaControlsViewModel vm, IReadOnlyList<LoopSection>? incoming)
    {
        if (incoming == null) return null;
        if (!vm.LoopingManager.MultiLoopSectionModeActive) return incoming;
        return [.. vm.LoopingManager.SelectedLoopSections.Concat(incoming).Distinct()];
    }

    private void OnListboxItemPointerExited(object? sender, PointerEventArgs e)
    {
        _listboxItemHovering = false;
        if (ViewModel is { } vm)
            vm.LoopingManager.PreviewedLoopSections = null;
    }

    private void OnLoopSectionItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;
        if (sender is not Control { DataContext: LoopSection section })
            return;
        if (section.IsRenaming)
            return;

        if (!viewModel.LoopingManager.MultiLoopSectionModeActive
            && viewModel.LoopingManager.SelectedLoopSections.Contains(section))
        {
            viewModel.SeekToLoopSection(section);
        }
    }

    private async void OnRenameTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: LoopSection section } || ViewModel is not { } vm)
            return;

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.CommitRenameAsync(section);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.CancelRename(section);
        }
    }

    private async void OnRenameTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { DataContext: LoopSection section } || ViewModel is not { } vm)
            return;
        if (!section.IsRenaming)
            return;

        await vm.CommitRenameAsync(section);
    }

    private void OnVolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MediaControlsViewModel viewModel)
            return;

        var changeAmnt = 3;
        var delta = e.Delta.Y > 0 ? changeAmnt : -changeAmnt;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            delta /= 5;

        viewModel.AdjustVolume(delta);

        // Mark as handled to prevent page scrolling if applicable
        e.Handled = true;
    }
}
