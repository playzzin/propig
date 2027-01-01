# PowerShell 7.7+. Simulated windows outside the virtual desktop. Never drive the real dashboard.
param([string]$AssemblyPath=(Join-Path $env:LOCALAPPDATA 'XeneonChat\App-1.1.0\EdgeChat.dll'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;using System.Windows.Forms;
public sealed class LocalLayer:Form{
 public LocalLayer(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;}
 protected override bool ShowWithoutActivation=>true;
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,uint flags);
}
'@ -ReferencedAssemblies System.Windows.Forms,System.Drawing.Primitives,System.ComponentModel.Primitives,System.Windows.Forms.Primitives
$m=[LocalLayer]::SetThreadDpiAwarenessContext([IntPtr](-4))
$hostmock=New-Object LocalLayer
$chat=New-Object LocalLayer
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$t=$assembly.GetType('EdgeChat.Page')
$mock=[Activator]::CreateInstance($t,$true)
$space=[Windows.Forms.SystemInformation]::VirtualScreen
$base=[Drawing.Rectangle]::new(($space.Left-4000),($space.Top-2000),2560,720)
$t.GetProperty("Edge").SetValue($mock,$base)
$t.GetProperty("HostPresent").SetValue($mock,$true)
try{
  $prev=[LocalLayer]::GetForegroundWindow()
  $hostmock.Bounds=$base
  $chat.Bounds=$mock.Work
  $chat.Show()
  $hostmock.Show()
  [Windows.Forms.Application]::DoEvents()
  $t.GetField("hostWindow",[Reflection.BindingFlags]'Instance,NonPublic').SetValue($mock,$hostmock.Handle)
  $ok=0
  for($i=0;$i -lt 8;$i++){
   [void][LocalLayer]::SetWindowPos($chat.Handle,[IntPtr](-2),0,0,0,0,0x213)
   [void][LocalLayer]::SetWindowPos($hostmock.Handle,[IntPtr]0,0,0,0,0,0x213)
   [Windows.Forms.Application]::DoEvents()
   $before=$t::InFront($chat.Handle,$mock.Work)
   $mock.CheckBoard($chat.Handle)
   [Windows.Forms.Application]::DoEvents()
   $after=$t::InFront($chat.Handle,$mock.Work)
   $top=$t::IsTopmost($chat.Handle)
   if($after -and !$before -and $top){$ok++}
  }
  if($ok -ne 8){throw "Board stayed obscured"}
  [void][LocalLayer]::SetWindowPos($chat.Handle,[IntPtr](-2),0,0,0,0,0x213)
  [void][LocalLayer]::SetWindowPos($hostmock.Handle,[IntPtr]0,0,0,0,0,0x213)
  $t.GetField("hostWindow",[Reflection.BindingFlags]'Instance,NonPublic').SetValue($mock,[IntPtr]1)
  $mock.CheckBoard($chat.Handle)
  if($t::IsTopmost($chat.Handle) -or $t::InFront($chat.Handle,$mock.Work)){throw "Raised over an unrelated window"}
  [pscustomobject]@{UnrelatedIgnored=$true;MockHostRegained=$ok; WasInFront=$before;IsInFront=$after;HasTopmost=$top;NoFocusChange=($prev -eq [LocalLayer]::GetForegroundWindow())} |Format-List
}finally{
 $chat.Close();$hostmock.Close();$chat.Dispose();$hostmock.Dispose()
 [void][LocalLayer]::SetThreadDpiAwarenessContext($m)
}
