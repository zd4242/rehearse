using ReactiveUI;
using SongLibrary.Core;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Features.Components.Notifications;

public class NotificationViewModel : ViewModelBase
{
    private string _message = string.Empty;
    public string Message
    {
        get => _message;
        private set => this.RaiseAndSetIfChanged(ref _message, value);
    }

    private NotificationSeverity _severity;
    public NotificationSeverity Severity
    {
        get => _severity;
        private set => this.RaiseAndSetIfChanged(ref _severity, value);
    }

    public Guid Id { get; }

    public NotificationViewModel(Notification notification)
    {
        Message = notification.Message;
        Severity = notification.Severity;
        Id = notification.Id;
    }
}