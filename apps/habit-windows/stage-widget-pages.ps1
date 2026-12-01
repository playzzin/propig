param([Parameter(Mandatory)][string]$Export, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$pages = New-Item -ItemType Directory -Path (Join-Path $Destination 'propig/desktop') -Force
foreach ($page in 'memo','todo') {
    $route = Join-Path $Export "propig/desktop/$page"
    $html = if (Test-Path -LiteralPath "$route.html") { "$route.html" } else { Join-Path $route 'index.html' }
    Copy-Item -LiteralPath $html -Destination (Join-Path $pages "$page.html")
}
$assets = New-Item -ItemType Directory -Force -Path (Join-Path $Destination '_next')
Copy-Item -LiteralPath (Join-Path $Export '_next/static') -Destination $assets -Recurse -Force
