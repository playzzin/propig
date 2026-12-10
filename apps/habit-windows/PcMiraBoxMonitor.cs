using System.Diagnostics;
using System.IO;

namespace ProPig.Habits;

// Legacy device-only settings and launcher adapters. Independent decks instantiate WindowsLaunchMonitor directly.
internal sealed class PcMiraBoxMonitor(Func<WindowsLaunchMonitor.Display[]>? inventory = null,
    Func<string, string?>? browser = null,
    Func<ProcessStartInfo, WindowsLaunchMonitor.Display, Func<bool>, Task<bool>>? place = null,
    Func<(nint Window, uint? InputTick)>? activation = null) : WindowsLaunchMonitor(inventory, browser, place, activation)
{
    internal const string DisplayVariable = "MIRABOX_TARGET_DISPLAY";
    private const string PreparationProduct = "MiraBox Dev Server Launcher (Prepare Web v1)";
    private static readonly string DriveLauncher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Rainmeter", "Skins", "Neon Glass", "@Resources", "Dock", "OpenGoogleDrive.exe");

    internal PcLocalMiraMonitor[] Options() => Displays().Select(screen => new PcLocalMiraMonitor(screen.Id, screen.Label)).ToArray();
    internal PcLocalMiraSettings Settings(bool syncDevice, string? id, nint host)
    {
        var displays = Displays();
        return new(syncDevice, id, displays.Select(screen => new PcLocalMiraMonitor(screen.Id, screen.Label)).ToArray(),
            Resolve(displays, id, displays.FirstOrDefault(screen => host != 0 && screen.Handle == host)?.Id)?.Id);
    }

    internal async Task<string> LaunchOnDisplay(ProcessStartInfo launch, string kind, string? id,
        Action<ProcessStartInfo> startNormally, Func<bool> stillConnected, Func<string?>? validateLaunch = null,
        nint hostMonitor = 0, string? shortcut = null, string? appId = null, Func<string, uint>? activatePackage = null)
        => (await LaunchObservedAsync(launch, kind, id, startNormally, stillConnected, validateLaunch, hostMonitor,
            shortcut, appId, activatePackage)).Message;

    protected override async Task<(ProcessStartInfo Launch, string Kind, string? Error)> PrepareAsync(ProcessStartInfo launch,
        string kind, string? id, Func<string?> validate)
    {
        if (kind == "앱" && PreparedWebUrl(launch) is { } localUrl)
        {
            if (validate() is string error) return (launch, kind, error);
            if (!await PrepareLocalServer(launch)) return (launch, kind, "개발 서버가 준비되지 않아 브라우저를 열지 못했습니다.");
            if (validate() is string changed) return (launch, kind, changed);
            launch = new ProcessStartInfo(localUrl) { UseShellExecute = true };
            kind = "웹";
        }
        else if (kind == "앱" && Same(launch.FileName, DriveLauncher))
        {
            if (MountedGoogleDrive() is { } root)
            {
                launch = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                launch.ArgumentList.Add(root);
                kind = "폴더";
            }
            else if (id != null) return (launch, kind, "Google Drive가 Windows에 연결되면 선택한 모니터에서 열 수 있습니다.");
        }

        return (launch, kind, null);
    }

    private static string? PreparedWebUrl(ProcessStartInfo launch)
    {
        if (launch.ArgumentList.Count > 0 || launch.Arguments.Length > 0) return null;
        var url = Path.GetFileName(launch.FileName).ToLowerInvariant() switch
        {
            "cy-dev.exe" => "http://localhost:3000/",
            "propig-dev.exe" => "http://127.0.0.1:3002/propig",
            "propig-live-data.exe" => "http://localhost:3002/propig",
            _ => null
        };
        return url != null && FileVersionInfo.GetVersionInfo(launch.FileName).ProductName == PreparationProduct ? url : null;
    }

    private static async Task<bool> PrepareLocalServer(ProcessStartInfo launch)
    {
        var request = new ProcessStartInfo(launch.FileName)
        {
            WorkingDirectory = launch.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        request.ArgumentList.Add("--prepare-web");
        using var process = Process.Start(request);
        if (process == null) return false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(7));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException) { return false; }
    }

    private static string? MountedGoogleDrive()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Network)) continue;
            try
            {
                if (drive.IsReady && Same(drive.VolumeLabel, "Google Drive")) return drive.RootDirectory.FullName;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

}
