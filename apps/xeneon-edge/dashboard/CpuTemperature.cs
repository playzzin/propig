using System.Diagnostics;
using System.Security.Cryptography;

namespace XeneonDashboard;

static class CpuTemperature
{
    // This is the verified ALCPU x64 1.21 build already used by the local monitor.
    // Never accept paths or arguments from the web panel. Windows handles elevation.
    const string KnownBuild="51CC7C7B5A81B062824BE30EB5877601A7E1D9E7E8E7DB9851D8C7291797F187";
    internal static string Start()
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs","CoreTemp-1.21-x64");
        var path=Path.Combine(folder,"Core Temp.exe");
        try{
            var running=Process.GetProcessesByName("Core Temp");
            try{
                if(running.Any(p=>!p.HasExited))return "Core Temp가 실행 중입니다. 온도 공유 상태를 확인하세요.";
            }finally{foreach(var process in running)process.Dispose();}
            if(!File.Exists(path))return "설치된 Core Temp를 직접 열어 주세요.";
            using var file=File.OpenRead(path);
            if(Convert.ToHexString(SHA256.HashData(file))!=KnownBuild)
                return "Core Temp 버전이 달라요. 설치된 프로그램을 직접 열어 주세요.";
            using var launched=Process.Start(new ProcessStartInfo(path){
                UseShellExecute=true,WorkingDirectory=folder,WindowStyle=ProcessWindowStyle.Minimized
            });
            return "CPU 온도를 다시 확인하고 있어요.";
        }catch(System.ComponentModel.Win32Exception e)when(e.NativeErrorCode==1223){
            return "Core Temp 실행을 취소했어요.";
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidOperationException
            or CryptographicException or System.ComponentModel.Win32Exception){
            return "Core Temp를 열지 못했어요. PC에서 직접 실행해 주세요.";
        }
    }
}
