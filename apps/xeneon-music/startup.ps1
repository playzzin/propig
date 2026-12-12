param(
  [Parameter(Mandatory = $true)]
  [ValidateSet('Start','Enable','Disable')]
  [string]$Action,
  [string]$StartupPath = [Environment]::GetFolderPath('Startup')
)
$ErrorActionPreference = 'Stop'
$shortcutPath = Join-Path $StartupPath 'ProPig Edge Music.lnk'
$scriptFile = Join-Path $PSScriptRoot 'bridge.mjs'
$launch = '-WindowStyle Hidden -NoProfile -NonInteractive -File "' + $PSCommandPath + '" -Action Start'
$shell = New-Object -ComObject WScript.Shell
if ($Action -ne 'Start' -and (Test-Path -LiteralPath $shortcutPath)) {
  if ($shell.CreateShortcut($shortcutPath).Arguments -ne $launch) {
    throw 'A different Edge Music installation owns this shortcut. Disable that copy first.'
  }
}
if ($Action -eq 'Disable') {
  if (Test-Path -LiteralPath $shortcutPath) { Remove-Item -LiteralPath $shortcutPath }
  Write-Output 'Automatic startup is disabled. Sign out to stop the current helper.'
  return
}
$node = (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
if ([int]((& $node -p 'process.versions.node.split(".")[0]') | Select-Object -First 1) -lt 22) {
  throw 'Use Node.js 22 or newer.'
}
$alreadyRunning = Get-CimInstance Win32_Process -Filter "Name='node.exe'" |
  Where-Object { $_.CommandLine -like ('*"' + [WildcardPattern]::Escape($scriptFile) + '"*') }
if (-not $alreadyRunning) {
  $helper = Start-Process -FilePath $node -ArgumentList ('"' + $scriptFile + '"') -WorkingDirectory $PSScriptRoot -PassThru -WindowStyle Hidden
  if ($helper.WaitForExit(900)) { throw 'Could not start Edge Music. Check port 17832 or run Start.cmd for details.' }
}
if ($Action -eq 'Enable') {
  $link = $shell.CreateShortcut($shortcutPath)
  $link.TargetPath = Join-Path $PSHOME 'powershell.exe'
  $link.Arguments = $launch
  $link.WorkingDirectory = $PSScriptRoot
  $link.WindowStyle = 7
  $link.Save()
  Write-Output 'Edge Music is running. Automatic startup enabled for this Windows user.'
}
