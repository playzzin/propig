using Microsoft.Win32;
using System.Runtime.InteropServices;
using Windows.Storage.Provider;

internal sealed class DriveUsage
{
    internal record Usage(ulong Used, ulong Total);
    internal record Snapshot(Usage? Google, Usage? OneDrive);

    // Avoid holding up network counters or other pages when a provider is offline.
    // Both the panel and the editor can be showing this widget at the same time.
    private sealed class QuotaReader(Func<Usage?> get)
    {
        private readonly object gate = new();
        private Task<Usage?>? query;
        private long expires;

        internal Task<Usage?> Read()
        {
            lock (gate)
            {
                long now=Environment.TickCount64;
                if (query == null || (query.IsCompleted && now >= expires))
                {
                    expires=now+25_000;
                    query=Task.Run(() => {
                        try { return get(); }
                        catch (Exception) { return null; } // Unmounted drive or unavailable sync client.
                    });
                }
                return query;
            }
        }
    }

    readonly QuotaReader google = new(Google);
    readonly QuotaReader oneDrive = new(MicrosoftDrive);

    internal async Task<Snapshot> ReadAsync()
    {
        var g=google.Read();
        var m=oneDrive.Read();
        try { await Task.WhenAll(g,m).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { }
        return new(g.IsCompletedSuccessfully ? g.Result : null,
                   m.IsCompletedSuccessfully ? m.Result : null);
    }

    static Usage? Google()
    {
        // Google's streaming volume reports the account quota in Windows.
        // Only inspect the mounted volume. Never measure the cache or scan user files.
        foreach (var d in DriveInfo.GetDrives().OrderByDescending(d=>d.Name.Equals(@"G:\",StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady ||
                    !d.VolumeLabel.Equals("Google Drive",StringComparison.OrdinalIgnoreCase)) continue;
                long total=d.TotalSize, free=d.TotalFreeSpace;
                if (total>0 && free>=0 && free<=total)
                    return new((ulong)(total-free),(ulong)total);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    static Usage? MicrosoftDrive()
    {
        // Use the signed-in Windows sync provider's quota for this user's personal account.
        var root=StorageProviderSyncRootManager.GetCurrentSyncRoots()
            .Where(x=>x.Id.StartsWith("OneDrive!",StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x=>x.Id.Contains("!Personal",StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (root is null) return null;
        using var registration=Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager\"+root.Id);
        if (!Guid.TryParse(registration?.GetValue("StorageProviderStatusUISourceFactory") as string,
                           out var clsid)) return null;
        Guid iid=typeof(IStorageProviderStatusUISourceFactory).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid,0,4,in iid,out var factory));
        IntPtr name=0, source=0, ui=0;
        try
        {
            string id=root.Id;
            Marshal.ThrowExceptionForHR(WindowsCreateString(id,id.Length,out name));
            var getSource=FirstMethod<GetStatusUISource>(factory);
            Marshal.ThrowExceptionForHR(getSource(factory,name,out source));
            if (source==0) return null;
            var getStatus=FirstMethod<GetStatusUI>(source);
            Marshal.ThrowExceptionForHR(getStatus(source,out ui));
            if (ui==0) return null;
            var quota=StorageProviderStatusUI.FromAbi(ui)?.QuotaUI;
            if (quota is null || quota.QuotaTotalInBytes<=0 || quota.QuotaUsedInBytes<0) return null;
            return new((ulong)quota.QuotaUsedInBytes,(ulong)quota.QuotaTotalInBytes);
        }
        finally
        {
            if (ui!=0) Marshal.Release(ui);
            if (source!=0) Marshal.Release(source);
            if (name!=0) WindowsDeleteString(name);
            Marshal.Release(factory);
        }
    }

    // WinRT's public IStorageProviderStatusUISourceFactory and IStorageProviderStatusUISource
    // expose these methods immediately after IInspectable (six inherited methods).
    // Use the native interfaces here because the .NET projection returns a null source on this client.
    static T FirstMethod<T>(IntPtr p) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p),6*IntPtr.Size));
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetStatusUISource(IntPtr self,IntPtr syncRootId,out IntPtr source);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetStatusUI(IntPtr self,out IntPtr status);
    [DllImport("ole32.dll")]
    static extern int CoCreateInstance(in Guid cls,IntPtr outer,uint flags,in Guid iid,out IntPtr v);
    [DllImport("combase.dll",CharSet=CharSet.Unicode)]
    static extern int WindowsCreateString(string source,int length,out IntPtr str);
    [DllImport("combase.dll")]
    static extern int WindowsDeleteString(IntPtr str);
}
