param(
  [Parameter(Mandatory = $true)]
  [ValidateSet('Start','Enable','Disable')]
  [string]$Action,
  [string]$StartupPath = [Environment]::GetFolderPath('Startup')
)
# Backward-compatible entry point for existing PowerShell users.
$node = if ($Action -ne 'Disable') {
  (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
} else { '-' }
& "$env:SystemRoot\System32\cscript.exe" //nologo (Join-Path $PSScriptRoot 'startup.js') $Action $node $StartupPath
if ($LASTEXITCODE -ne 0) { throw 'Edge Music startup configuration failed.' }
