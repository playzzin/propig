# Build only. The executable's filename determines the direction at launch.
[CmdletBinding()]
param([string]$OutputPath = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'XeneonPages.cs'
[IO.Directory]::CreateDirectory($OutputPath) | Out-Null
foreach ($direction in 'Prev', 'Next') {
    $target = Join-Path $OutputPath "Xeneon-$direction.exe"
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$target" $source
    if ($LASTEXITCODE) { throw "Cannot build Xeneon-$direction" }
}
