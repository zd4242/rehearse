using Avalonia.ReactiveUI;
using Rehearse.Converters;

namespace Rehearse.Features.Shared.Notifications;

public partial class NotificationOverlay : ReactiveUserControl<NotificationOverlayViewModel>
{
    public NotificationOverlay()
    {
        InitializeComponent();

        Resources.Add("SeverityToIconConverter", new SeverityToIconConverter());
    }
}