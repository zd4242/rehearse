using System;
using System.Collections.ObjectModel;
using System.Reactive.Linq;
using SongLibrary.Services;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels.Components;

public class NotificationOverlayViewModel : ViewModelBase
{
    private readonly ObservableCollection<NotificationViewModel> _notifications;
    public ReadOnlyObservableCollection<NotificationViewModel> Notifications { get; }

    public NotificationOverlayViewModel(INotificationService notificationService)
    {
        _notifications = new ObservableCollection<NotificationViewModel>();
        Notifications = new ReadOnlyObservableCollection<NotificationViewModel>(_notifications);

        var service = (NotificationService)notificationService;
        
        // Subscribe to new notifications
        Disposables.Add(
            service.Notifications.Subscribe(notification =>
            {
                var vm = new NotificationViewModel(notification);
                _notifications.Add(vm);

                // Remove the notification after its duration
                Observable.Timer(notification.Duration)
                    .Subscribe(_ =>
                    {
                        if (_notifications.Contains(vm))
                        {
                            _notifications.Remove(vm);
                        }
                    });
            })
        );
    }
}