using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace XeneonDashboard;

// A single local Android development profile. The Google and SK sessions never
// leave Android. No phone discovery, account export, remote ADB or root access.
sealed class PurifierDesktop
{
    internal const string Name="Xeneon_Purifier", Serial="emulator-5586", Port="15409";
    internal record Pins(string Adb,string Emulator,string Runner);
    readonly string home,sdk,user,exe,runner;
    readonly Pins? pins;
    bool first=true;
    long started;
    internal bool Starting=>started!=0&&Environment.TickCount64-started<90000;
    internal void Booted()=>started=0;
    internal string Adb=>Path.Combine(sdk,"platform-tools","adb.exe");
    internal string Hash=>pins?.Adb??"";
    internal PurifierDesktop(string directory)
    {
        home=Path.Combine(directory,"Purifier-PC");
        sdk=Path.Combine(home,"sdk");
        user=Path.Combine(home,"private");
        exe=Path.Combine(sdk,"emulator","emulator.exe");
        runner=Path.Combine(sdk,"emulator","qemu","windows-x86_64","qemu-system-x86_64.exe");
        var file=new FileInfo(Path.Combine(directory,"purifier-pc.json"));
        if(file.Length is >0 and <1024)pins=JsonSerializer.Deserialize<Pins>(File.ReadAllText(file.FullName));
    }
    internal void EnvironmentFor(ProcessStartInfo process)
    {
        var env=process.Environment;
        env["ANDROID_HOME"]=env["ANDROID_SDK_ROOT"]=sdk;
        env["ANDROID_USER_HOME"]=env["ANDROID_EMULATOR_HOME"]=user;
        env["ANDROID_AVD_HOME"]=Path.Combine(user,"avd");
        env["ANDROID_ADB_SERVER_PORT"]=Port;
        env.Remove("ADB_SERVER_SOCKET");
        env.Remove("ANDROID_ADB_SERVER_ADDRESS");
        env.Remove("ANDROID_SERIAL");
    }
    static async Task<bool> Match(string path,string expected,CancellationToken ct)
    {
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream,ct))==expected;
    }
    nint Window()
    {
        var list=Process.GetProcessesByName("qemu-system-x86_64");
        try{
            foreach(var p in list){
                try{
                    if(p.MainWindowTitle.EndsWith(Name+":5586",StringComparison.Ordinal)&&
                       string.Equals(p.MainModule?.FileName,runner,StringComparison.OrdinalIgnoreCase))
                        return p.MainWindowHandle;
                }catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
            return 0;
        }finally{foreach(var p in list)p.Dispose();}
    }
    internal async Task<string?> Prepare(bool show,CancellationToken ct)
    {
        var window=Window();
        var auto=first;
        first=false;
        if(window!=0){
            if(show){ShowWindowAsync(window,9);SetForegroundWindow(window);}
            return null;
        }
        if(Starting)return "boot";
        // A deliberate close stays closed until the owner asks to reopen.
        if(!auto&&!show)return "closed";
        if(pins==null||!File.Exists(Path.Combine(user,"avd",Name+".avd","config.ini"))||
           !await Match(exe,pins.Emulator,ct)||!await Match(runner,pins.Runner,ct))return "binding";
        var start=new ProcessStartInfo(exe){
            WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,
            WindowStyle=show?ProcessWindowStyle.Normal:ProcessWindowStyle.Minimized,
            Arguments="-avd "+Name+" -port 5586 -no-snapshot -no-metrics -no-audio -no-boot-anim "+
                      "-gpu host -feature -Vulkan -timezone Asia/Seoul -no-location-ui -no-mouse-reposition"
        };
        EnvironmentFor(start);
        ct.ThrowIfCancellationRequested();
        using var launched=Process.Start(start);
        if(launched==null)return "closed";
        started=Environment.TickCount64;
        return "boot";
    }
    [DllImport("user32")] static extern bool ShowWindowAsync(nint h,int command);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
}
