using System;
using System.Collections.ObjectModel;
using System.Reactive.Linq;
using SongLibrary.Services.Contracts;
using ReactiveUI;

namespace SongLibrary.ViewModels.Components;

public class NotificationOverlayViewModel : ViewModelBase
{
    private readonly ObservableCollection<NotificationViewModel> _notifications;
    public ReadOnlyObservableCollection<NotificationViewModel> Notifications { get; }

    public NotificationOverlayViewModel(INotificationService notificationService)
    {
        _notifications = new ObservableCollection<NotificationViewModel>();
        Notifications = new ReadOnlyObservableCollection<NotificationViewModel>(_notifications);

        Disposables.Add(
            notificationService.Notifications
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(notification =>
                {
                    var vm = new NotificationViewModel(notification);
                    _notifications.Add(vm);

                    // Remove the notification after its duration
                    Observable.Timer(notification.Duration)
                        .ObserveOn(RxApp.MainThreadScheduler)  // Ensure we're on the UI thread when removing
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