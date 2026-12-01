using System.Windows;

namespace ProPig.Habits;

internal sealed partial class HabitApp
{
    private DeviceRegistry? deviceRegistry;

    // Signed-in accounts only. The device ID is the PC share ID kept per account in widget-state.json.
    private DeviceRegistry Devices => deviceRegistry ??= new DeviceRegistry(
        () => firebase.Uid,
        uid => (choices.PcDevices.GetValueOrDefault(uid) ?? UpdateDevice(uid, _ => { })).Id.ToString("N"),
        uid => DeviceRegistry.ReadReport(choices.PcDevices.GetValueOrDefault(uid)),
        uid => DeviceRegistry.ReadWidgets(savedLayout, uid),
        firebase.WriteDeviceAsync,
        lifetime.Token,
        post: action => Application.Current?.Dispatcher.BeginInvoke(action));

    private void NotifyDeviceLayoutChanged()
    {
        if (!exiting) Devices.LayoutChanged();
    }

    private void DeviceHeartbeat()
    {
        if (!exiting) _ = Devices.Tick();
    }
}
