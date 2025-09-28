using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using SongLibrary.Core;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Features.Components.Notifications;

public class NotificationOverlayViewModel : ViewModelBase
{
    private readonly ObservableCollection<NotificationViewModel> _notifications;
    public ReadOnlyObservableCollection<NotificationViewModel> Notifications { get; }

    public NotificationOverlayViewModel(INotificationService notificationService)
    {
        _notifications = new ObservableCollection<NotificationViewModel>();
        Notifications = new ReadOnlyObservableCollection<NotificationViewModel>(_notifications);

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
            .DisposeWith(Disposables);
    }
}