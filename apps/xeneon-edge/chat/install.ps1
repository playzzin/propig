# Installs only this user's standalone Page 6 companion. Requires PowerShell 7 and the .NET 10 SDK.
[CmdletBinding()]
param(
    [switch]$EnableNotifications,
    [switch]$AutoStart,
    [switch]$Start,
    [switch]$VerifyOnly
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$work=Join-Path $root 'output'
$out=Join-Path $work ("chat-publish-"+[guid]::NewGuid().ToString('N'))
$intermediate=Join-Path $work 'chat-obj'
$local=Join-Path $env:LOCALAPPDATA 'XeneonChat'
$version='1.2.0'
$target=Join-Path $local "App-$version"
$link=Join-Path ([Environment]::GetFolderPath('Startup')) 'Edge Chat.lnk'
$oldLink=Test-Path -LiteralPath $link
$settings=Join-Path $local 'options.json'
$status=Join-Path $local 'status.json'

function Assert-ChatDirectory([string] $Folder) {
    if(Test-Path -LiteralPath $Folder){
        $item=Get-Item -LiteralPath $Folder -Force
        if(!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw "Unsafe directory: $Folder"
        }
    }
}
foreach($folder in @($work,$intermediate,$local)){Assert-ChatDirectory $folder}
if(!$VerifyOnly){
    if(Test-Path -LiteralPath $target){throw 'This version already exists. No files were changed.'}
    if($oldLink){
        $previous=(New-Object -ComObject WScript.Shell).CreateShortcut($link)
        $oldTargets=@('1.0.0','1.0.1','1.1.0') | ForEach-Object {Join-Path $local "App-$_\EdgeChat.exe"}
        if($previous.TargetPath -notin $oldTargets -or $previous.Arguments -or !$AutoStart){
            throw 'A different startup shortcut already exists.'
        }
    }
    $running=@(Get-Process -Name EdgeChat -ErrorAction SilentlyContinue)
    # Prepare the next login without taking a currently open conversation down.
    # The current process and its settings must be left alone in this mode.
    if($running.Count -and ($Start -or $EnableNotifications -or !$oldLink -or !$AutoStart -or
        $running.Count -ne 1 -or $running[0].Path -ne $previous.TargetPath)){
        throw 'Edge Chat is already running. Keep the existing view open and stage with -AutoStart only.'
    }
}
dotnet publish (Join-Path $PSScriptRoot 'EdgeChat.csproj') -c Release -r win-x64 --self-contained false -o $out -v:q "-p:BaseIntermediateOutputPath=$intermediate/" "-p:BaseOutputPath=$work/chat-bin/" -p:DebugType=None -p:DebugSymbols=false
if($LASTEXITCODE){throw 'Publish failed.'}
$staged=Join-Path $out 'EdgeChat.exe'
$verify=Start-Process -FilePath $staged -ArgumentList '--test' -PassThru -WindowStyle Hidden -Wait
if($verify.ExitCode){throw 'WebView2 check failed.'}
$checks=Get-Content -LiteralPath (Join-Path $local 'test.json') -Raw | ConvertFrom-Json
if(!$checks.ok){throw 'Board tests did not finish.'}
"isolated checks = $($checks.Passed.Count)"
if($VerifyOnly){return}

# A new version has its own directory. Save the previous local options if any.
$snapshot=Join-Path $local ('Before-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $snapshot | Out-Null
$prior=Test-Path -LiteralPath $settings
if($prior){
    if((Get-Item -LiteralPath $settings -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Invalid options file.'}
    Copy-Item -LiteralPath $settings -Destination $snapshot
}
if($oldLink){Copy-Item -LiteralPath $link -Destination $snapshot}
@{version=$version;priorSettings=$prior;newShortcut=$AutoStart.IsPresent;priorShortcut=$oldLink} |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $snapshot 'installation.json') -Encoding utf8NoBOM
New-Item -ItemType Directory -Path $target | Out-Null
$files=Get-ChildItem -LiteralPath $out -Recurse -File | Where-Object { $_.Extension -in '.exe','.dll','.json' }
foreach($file in $files){
    $relative=[IO.Path]::GetRelativePath($out,$file.FullName)
    $destination=Join-Path $target $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    [IO.File]::Copy($file.FullName,$destination,$false)
    if((Get-FileHash -LiteralPath $destination).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){
        throw 'Copy verification failed.'
    }
}
if($EnableNotifications){
    $opt=if($prior){Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json -AsHashtable}else{@{}}
    $opt['Enabled']=$true
    $opt | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8NoBOM
}
$exe=Join-Path $target 'EdgeChat.exe'
if($AutoStart){
    $shell=New-Object -ComObject WScript.Shell
    $shortcut=$shell.CreateShortcut($link)
    $shortcut.TargetPath=$exe
    $shortcut.WorkingDirectory=$target
    $shortcut.Description='Edge Chat for XENEON EDGE page 6'
    $shortcut.Save()
    $saved=$shell.CreateShortcut($link)
    if($saved.TargetPath -ne $exe -or $saved.Arguments){throw 'Shortcut verification failed.'}
}
[pscustomobject]@{Installed=$exe;FilesChecked=$files.Count;Startup=$AutoStart.IsPresent;Backup=$snapshot} | Format-List
if($Start){
    $started=Get-Date
    $instance=Start-Process -FilePath $exe -WorkingDirectory $target -WindowStyle Hidden -PassThru
    do{
        Start-Sleep -Milliseconds 450
        if($instance.HasExited){throw 'Edge Chat exited during startup.'}
        if((Test-Path -LiteralPath $status) -and (Get-Item -LiteralPath $status).LastWriteTime -ge $started){
            $state=Get-Content -LiteralPath $status -Raw|ConvertFrom-Json
            if($state.ready -and $state.version -eq $version){
                $state | Select-Object version,ready,monitor,host,page,visible,notifications,total | Format-List
                return
            }
        }
    }while((Get-Date) -lt $started.AddSeconds(25))
    throw 'The board did not report ready yet. Check the EDGE display and status.json.'
}
