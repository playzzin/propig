using System.Runtime.InteropServices;

namespace ProPig.Habits;

// Read-only Core Audio session metadata. The Skydive input bar can keep
// listening after its task window is hidden. No recording client is opened.
internal sealed partial class GeuttunDeckAudio
{
    internal static bool? Capturing(uint pid)
    {
        if (pid == 0) return null;
        try
        {
            // Use the same COM interfaces as the PC mic key. Their RCWs can
            // be shared when both keys are polled on the same timer tick.
            var enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            try
            {
                enumerator.EnumAudioEndpoints(DataFlow.Capture, 1, out var devices); // DEVICE_STATE_ACTIVE
                try
                {
                    devices.GetCount(out var count);
                    bool unread = false;
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice? device = null;
                        try
                        {
                            devices.Item(i, out device);
                            if (ContainsActiveSession(device, pid)) return true;
                        }
                        // Starting to listen can switch a headset to another device in this very moment.
                        // A device that is gone records nothing; one that fails leaves the answer open.
                        catch (COMException e) when (e.HResult is unchecked((int)0x88890004) or unchecked((int)0x80070490)) { }
                        catch (Exception e) when (Unreadable(e)) { unread = true; }
                        finally { if (device != null) Marshal.ReleaseComObject(device); }
                    }
                    return unread ? null : false;
                }
                finally { Marshal.ReleaseComObject(devices); }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch (Exception e) when (Unreadable(e)) { return null; }
    }

    private static bool Unreadable(Exception e) =>
        e is COMException or InvalidCastException or InvalidOperationException or UnauthorizedAccessException or ArgumentException;

    private static bool ContainsActiveSession(IMMDevice device, uint pid)
    {
        var iid = typeof(ISessionManager).GUID;
        device.Activate(in iid, 0x17, 0, out var manager);
        try
        {
            ((ISessionManager)manager).GetSessionEnumerator(out var sessions);
            try
            {
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    sessions.GetSession(i, out var session);
                    try
                    {
                        var control = (ISessionControl2)session;
                        control.GetState(out int state);
                        if (state != 1) continue; // AudioSessionStateActive
                        control.GetProcessId(out uint owner);
                        if (owner == pid) return true;
                    }
                    finally { Marshal.ReleaseComObject(session); }
                }
                return false;
            }
            finally { Marshal.ReleaseComObject(sessions); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionManager
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessions sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionControl2
    {
        void GetState(out int state);
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier();
        void GetProcessId(out uint pid);
    }
}
