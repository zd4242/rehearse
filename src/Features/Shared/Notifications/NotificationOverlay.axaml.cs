using Rehearse.Converters;

namespace Rehearse.Features.Shared.Notifications;

public partial class NotificationOverlay : UserControl
{
    public NotificationOverlay()
    {
        InitializeComponent();

        Resources.Add("SeverityToIconConverter", new SeverityToIconConverter());
    }
}