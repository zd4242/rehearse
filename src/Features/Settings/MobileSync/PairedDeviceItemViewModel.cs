using System.Windows.Input;
using ReactiveUI;
using Rehearse.Models;

namespace Rehearse.Features.Settings.MobileSync;

public sealed class PairedDeviceItemViewModel : ReactiveObject
{
    public Guid Id { get; }
    public string DeviceName { get; }
    public string DetailsText { get; }
    public ICommand RevokeCommand { get; }

    public PairedDeviceItemViewModel(PairedMobileDevice device, Func<Guid, Task> revokeAsync)
    {
        Id = device.Id;
        DeviceName = string.IsNullOrWhiteSpace(device.DeviceName) ? "Android Device" : device.DeviceName;

        var pairedText = $"Paired {device.PairedAtUtc.ToLocalTime():MMM d, yyyy}";
        var lastSyncedText = device.LastSyncedAtUtc.HasValue
            ? $"Last synced {device.LastSyncedAtUtc.Value.ToLocalTime():MMM d, h:mm tt}"
            : "Never synced";

        DetailsText = $"{pairedText}  •  {lastSyncedText}";
        RevokeCommand = ReactiveCommand.CreateFromTask(() => revokeAsync(Id));
    }
}
