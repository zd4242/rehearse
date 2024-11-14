using System;

namespace SongLibrary.Services.Contracts;

public enum NotificationSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public record Notification(
    string Message,
    NotificationSeverity Severity,
    TimeSpan Duration,
    Guid Id = default
);

public interface INotificationService
{
    IObservable<Notification> Notifications { get; }
    
    void Show(string message, NotificationSeverity severity = NotificationSeverity.Info, TimeSpan? duration = null);
    void ShowInformation(string message, TimeSpan? duration = null);
    void ShowSuccess(string message, TimeSpan? duration = null);
    void ShowError(string message, TimeSpan? duration = null);
    void ShowWarning(string message, TimeSpan? duration = null);
}