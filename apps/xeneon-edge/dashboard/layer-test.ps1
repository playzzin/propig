#Requires -Version 7.6
# Real HWNDs outside the virtual desktop. No physical dashboard or iCUE required.
param([Parameter(Mandatory)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public sealed class TestSurface : Form {
    public TestSurface() {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
    }
    protected override bool ShowWithoutActivation => true;
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
}
'@ -ReferencedAssemblies System.Windows.Forms,System.Drawing.Primitives,System.ComponentModel.Primitives,System.Windows.Forms.Primitives
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$layer = $assembly.GetType('XeneonDashboard.DisplayLayer', $true)
$check = $layer.GetMethod('CheckRail', [Reflection.BindingFlags]'NonPublic,Static')
$dpi = [TestSurface]::SetThreadDpiAwarenessContext(-4)
$dashboard = [TestSurface]::new()
$widget = [TestSurface]::new()
$chat = [TestSurface]::new()
$desktop = [Windows.Forms.SystemInformation]::VirtualScreen
$area = [Drawing.Rectangle]::new(($desktop.Left-4000), ($desktop.Top-2000), 2560, 720)
$known = [Func[IntPtr,bool]]{param($window) $window -eq $widget.Handle}
function Test-Rail { $check.Invoke($null, @($dashboard.Handle, $area, $known)) }
function Test-Pinned($form) { ([TestSurface]::GetWindowLongW($form.Handle,-20) -band 8) -ne 0 }
function Set-TestOrder($form, [int]$order) {
    if (![TestSurface]::SetWindowPos($form.Handle, [IntPtr]$order, 0,0,0,0,0x213)) { throw 'Setup failed' }
    [Windows.Forms.Application]::DoEvents()
}
try {
    $foreground = [TestSurface]::GetForegroundWindow()
    $dashboard.Bounds = $widget.Bounds = $area
    $widget.Text = 'iCUE'
    $dashboard.Show()
    $widget.Show()
    foreach ($pinned in $true, $false, $true) {
        $order = if ($pinned) { -1 } else { 0 }
        Set-TestOrder $widget $order
        # Matching title and rectangle alone must never authorize moving another app.
        if ($layer::Check($dashboard.Handle, $area) -or (Test-Pinned $widget) -ne $pinned) { throw 'Unrelated window moved' }
        if (!(Test-Rail) -or (Test-Pinned $widget) -or (Test-Pinned $dashboard)) { throw "Recovery failed for pinned=$pinned" }
    }
    $widget.Width = 900
    Set-TestOrder $widget -1
    if ((Test-Rail) -or !(Test-Pinned $widget)) { throw 'Partial widget moved' }
    $widget.Hide()
    $chat.Bounds = [Drawing.Rectangle]::new(($area.Left+92), $area.Top, 2468, 720)
    $chat.Show()
    Set-TestOrder $chat -1
    if (!$layer::Check($dashboard.Handle, $area) -or !(Test-Pinned $chat)) { throw 'Chat overlay conflict' }
    if ([TestSurface]::GetForegroundWindow() -ne $foreground) { throw 'Foreground changed during test' }
    'PASS - repeated recovery, unrelated window, partial widget, chat and focus'
} finally {
    foreach ($form in $chat, $widget, $dashboard) { $form.Dispose() }
    [void][TestSurface]::SetThreadDpiAwarenessContext($dpi)
}
