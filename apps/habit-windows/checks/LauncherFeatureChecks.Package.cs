using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using ProPig.Habits;

internal static partial class LauncherFeatureChecks
{
    private static void Package()
    {
        if(!DesktopLayerChecks.OnFixtureDesktop()) throw new InvalidOperationException();
        var dir=Environment.GetEnvironmentVariable("PROPIG_CHECK_PACKAGE")??AppContext.BaseDirectory;
        var deck=Path.Combine(dir,"ProPig.Habits.exe");
        var launcher=Path.Combine(dir,QuickLauncherEntry.Executable);
        var assembly=Path.Combine(dir,"ProPig.Habits.dll");
        // Fail closed before launching if directed at an older build that could forward to a live instance.
        if(!System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(assembly)).Contains(GeuttunPackageCheck.Argument) &&
            !System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(assembly).AsSpan(1)).Contains(GeuttunPackageCheck.Argument))
            throw new InvalidDataException("Missing isolated package verification entry point");
        Pass(SHA256.HashData(File.ReadAllBytes(deck)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(launcher))) &&
            File.Exists(Path.Combine(dir,"Licenses","AgentMeter-LICENSE.txt")) &&
            File.Exists(Path.Combine(dir,"Licenses","Meteocons-LICENSE.txt")),"packaged apphosts and licenses");
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            foreach(var (file,entry) in new[]{(deck,"deck"),(launcher,"launcher")})
            {
                var clock=Stopwatch.StartNew();
                var start=new ProcessStartInfo(file) { WorkingDirectory=temp.FullName, UseShellExecute=false,
                    RedirectStandardOutput=true, CreateNoWindow=true, ArgumentList={GeuttunPackageCheck.Argument} };
                using var process=Process.Start(start)!;
                var report=process.StandardOutput.ReadToEndAsync();
                if(!process.WaitForExit(24000))
                {
                    process.Kill();
                    throw new TimeoutException(entry);
                }
                var output=report.GetAwaiter().GetResult().Trim();
                Pass(process.ExitCode==0 && output=="READY "+entry,$"{entry} isolated package WPF load + exit {clock.ElapsedMilliseconds} ms, rc={process.ExitCode} {output}");
            }
        }
        finally { temp.Delete(true); }
    }
}
