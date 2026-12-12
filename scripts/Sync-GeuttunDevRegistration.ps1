# Run after starting a verified unpackaged 9950X development build.
# Back up only the three owned strings, never the rest of the user's Run key.
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{8,40}$')]
    [string]$ExpectedCommit,
    [switch]$VerifyOnly
)

$ErrorActionPreference = 'Stop'
$app = @(Get-Process -Name 'ProPig.Habits' -ErrorAction SilentlyContinue)
if ($app.Count -ne 1) { throw 'Expected exactly one running ProPig.Habits development build.' }
$exe = $app[0].Path
$preview = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'ProPig\Preview')) + '\'
if (!$exe -or !$exe.StartsWith($preview, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The running app is not a local development preview.'
}
$dll = Join-Path (Split-Path -Parent $exe) 'ProPig.Habits.dll'
$version = (Get-Item -LiteralPath $dll).VersionInfo.ProductVersion
if ($version -notmatch ('\+' + $ExpectedCommit + '[0-9a-f]{0,32}$')) { throw 'The running build does not match the expected commit.' }

$protocol = 'Software\Classes\propig-widgets'
$values = @(
    @{ Key = 'Software\Microsoft\Windows\CurrentVersion\Run'; Name = 'ProPigGeuttun'; Suffix = ' --startup-widgets' }
    @{ Key = "$protocol\shell\open\command"; Name = ''; Suffix = ' "%1"' }
    @{ Key = "$protocol\DefaultIcon"; Name = ''; Suffix = ',0' }
)
function Format-RegistryString([string]$Text) {
    if ($Text -match '[\r\n]') { throw 'Unexpected multi-line registration.' }
    '"' + $Text.Replace('\', '\\').Replace('"', '\"') + '"'
}
function Read-Registration($Entry) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Entry.Key)
    try {
        if (!$key -or $key.GetValueKind($Entry.Name) -ne [Microsoft.Win32.RegistryValueKind]::String) {
            throw "Expected an existing REG_SZ at $($Entry.Key)."
        }
        $key.GetValue($Entry.Name)
    } finally { if ($key) { $key.Dispose() } }
}
function Write-Registration($Entry, [string]$Expected, [string]$Target) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Entry.Key, $true)
    try {
        if ($key.GetValue($Entry.Name) -cne $Expected) { throw 'Registration changed concurrently.' }
        $key.SetValue($Entry.Name, $Target, [Microsoft.Win32.RegistryValueKind]::String)
    } finally { if ($key) { $key.Dispose() } }
}

$lines = @('Windows Registry Editor Version 5.00', '')
foreach ($entry in $values) {
    $entry.Before = Read-Registration $entry
    if (!$entry.Before.EndsWith($entry.Suffix, [StringComparison]::Ordinal)) {
        throw "Unexpected command arguments at $($entry.Key)."
    }
    $entry.After = '"' + $exe + '"' + $entry.Suffix
    $label = if ($entry.Name) { Format-RegistryString $entry.Name } else { '@' }
    $lines += @("[HKEY_CURRENT_USER\$($entry.Key)]", ($label + '=' + (Format-RegistryString $entry.Before)), '')
}
$pending = @($values | Where-Object { $_.Before -cne $_.After })
$backup = $null
if ($pending.Count) {
    if ($VerifyOnly) { throw 'One or more development registrations do not match.' }
    if (!$PSCmdlet.ShouldProcess($exe, 'Export and align the existing startup, protocol and icon values')) { return }
    $folder = Join-Path $env:LOCALAPPDATA 'ProPig\RegistrationBackups'
    [void][IO.Directory]::CreateDirectory($folder)
    $backup = Join-Path $folder ('geuttun-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fffffff') + '-utc.reg')
    $body = $lines -join [Environment]::NewLine
    $writer = [IO.StreamWriter]::new([IO.File]::Open($backup, 'CreateNew', 'Write', 'None'), [Text.Encoding]::Unicode)
    try { $writer.Write($body) } finally { $writer.Dispose() }
    if ([IO.File]::ReadAllText($backup, [Text.Encoding]::Unicode) -cne $body) { throw 'Backup verification failed.' }
    Write-Output "Registration backup saved at $backup"
}
$written = @()
try {
    if (!$VerifyOnly) {
        foreach ($entry in $pending) {
            if ($app[0].HasExited) { throw 'The development build exited before registration.' }
            Write-Registration $entry $entry.Before $entry.After
            $written += $entry
        }
    }
    foreach ($entry in $values) {
        if ((Read-Registration $entry) -cne $entry.After) { throw 'Registration verification failed.' }
    }
    if ($app[0].HasExited) { throw 'The development build exited during registration.' }
} catch {
    foreach ($entry in $written) {
        try { Write-Registration $entry $entry.After $entry.Before }
        catch { Write-Warning "Check $($entry.Key) and the exported values at $backup." }
    }
    throw
}
[pscustomobject]@{
    Running = $exe
    Version = $version
    Startup = $values[0].After
    Protocol = $values[1].After
    Icon = $values[2].After
    Changed = $written.Count
    Backup = $backup
}
