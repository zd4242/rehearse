using System;
using System.Reactive.Subjects;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class NotificationService : INotificationService
{
    private readonly Subject<Notification> _notificationSubject = new();
    public IObservable<Notification> Notifications => _notificationSubject;

    private static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3);

    public void Show(string message, NotificationSeverity severity = NotificationSeverity.Info, TimeSpan? duration = null)
    {
        var notification = new Notification(
            message,
            severity,
            duration ?? DefaultDuration,
            Guid.NewGuid()
        );
        
        _notificationSubject.OnNext(notification);
    }

    public void ShowSuccess(string message, TimeSpan? duration = null)
        => Show(message, NotificationSeverity.Success, duration);

    public void ShowError(string message, TimeSpan? duration = null)
        => Show(message, NotificationSeverity.Error, duration);

    public void ShowWarning(string message, TimeSpan? duration = null)
        => Show(message, NotificationSeverity.Warning, duration);
}