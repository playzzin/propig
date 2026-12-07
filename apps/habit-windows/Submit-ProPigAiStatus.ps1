# ProPig status-line receiver
param([Parameter(Mandatory=$true)][ValidateSet('claude','antigravity')][string]$Provider, [string]$Relay)
# Called by the provider's documented statusLine hook. Never persist or print the original payload.
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

function Read-Field($item, [string]$name) {
    if ($null -eq $item) { return $null }
    $prop = $item.PSObject.Properties[$name]
    if ($null -ne $prop) { return $prop.Value }
}

function Read-Number($value, [double]$maximum) {
    if ($value -isnot [int] -and $value -isnot [long] -and $value -isnot [double] -and
        $value -isnot [decimal] -and $value -isnot [float]) { return $null }
    if ($value -ge 0 -and $value -le $maximum) { return [double]$value }
}

function Read-ClaudeWindow($window, [long]$observed) {
    $used = Read-Number (Read-Field $window 'used_percentage') 100
    $end = Read-Number (Read-Field $window 'resets_at') 4102444800
    $reset = if ($null -ne $end -and $end -ge 1000000000 -and $end -eq [math]::Truncate($end)) { [long]$end * 1000 }
    if ($null -ne (Read-Field $window 'resets_at') -and ($null -eq $reset -or $reset -le $observed)) {
        return @{ Remaining=$null; Reset=$null }
    }
    $amount = if ($null -ne $used) { [math]::Round(100 - $used, 2) }
    return @{ Remaining=$amount; Reset=$reset }
}

function Read-GeminiWindow($quota, [string[]]$bucketNames, [long]$observed) {
    foreach ($name in $bucketNames) {
        $window = Read-Field $quota $name
        if ($null -eq $window -or (Read-Field $window 'disabled') -eq $true) { continue }
        # remaining_amount is an absolute quantity with no denominator.
        $fraction = Read-Number (Read-Field $window 'remaining_fraction') 1
        if ($null -eq $fraction) { continue }
        $stamp = Read-Field $window 'reset_time'
        $reset = $null
        [DateTimeOffset]$date = [DateTimeOffset]::MinValue
        if ($stamp -is [string] -and $stamp -cmatch '^\d{4}-\d{2}-\d{2}T.*(?:Z|[+-]\d{2}:\d{2})$' -and
            [DateTimeOffset]::TryParse($stamp, $inv, [Globalization.DateTimeStyles]::None, [ref]$date)) {
            $reset = $date.ToUnixTimeMilliseconds()
        } elseif ($null -eq $stamp) {
            $until = Read-Number (Read-Field $window 'reset_in_seconds') (8*24*3600)
            if ($null -ne $until) { $reset = $observed + [long]([math]::Floor($until) * 1000) }
        }
        if ($null -ne $reset -and ($reset -lt 1000000000000 -or $reset -gt 4102444800000)) { $reset = $null }
        return @{ Remaining=[math]::Round(100 * $fraction, 2); Reset=$reset }
    }
    return @{ Remaining=$null; Reset=$null }
}

function Save-Measurement([string]$dir, $row, [bool]$awaitingResponse) {
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $destination = [IO.Path]::Combine($dir, "$Provider.json")
    # Status lines can run multiple times per second. Refresh a stable observation at most once a minute.
    if ($Relay -and -not [IO.File]::Exists($destination)) { return }
    if ($awaitingResponse) {
        if ([IO.File]::Exists($destination)) { return }
        $row.status = 'WAIT'
        $row.measuredAt = $null
    }
    if ([IO.File]::Exists($destination)) {
        try {
            $file = [IO.FileInfo]::new($destination)
            if ($file.Length -le 4096) {
                $previous = [IO.File]::ReadAllText($destination) | ConvertFrom-Json
                $stamp = Read-Number $previous.measuredAt 4102444800000
                $age = $row.measuredAt - $stamp
                if ($null -ne $stamp -and $stamp -ge 1000000000000 -and $age -ge -60000) {
                    if ($age -lt 0 -and ($previous.status -ceq 'OK' -or $row.status -cne 'OK')) { return }
                    # A new session can publish its status before the first API response. Never redate an older observation.
                    if ($Provider -eq 'claude' -and $row.status -ceq 'NONE' -and $previous.status -ceq 'OK' -and
                        ($null -ne (Read-Number $previous.short 100) -or $null -ne (Read-Number $previous.weekly 100))) { return }
                }
                if ($null -ne $previous.measuredAt -and $age -ge 0 -and $age -lt 60000 -and
                    $row.status -ceq $previous.status -and $row.short -eq $previous.short -and
                    $row.weekly -eq $previous.weekly -and $row.shortReset -eq $previous.shortReset -and
                    $row.weeklyReset -eq $previous.weeklyReset -and $row.planTier -eq $previous.planTier) { return }
            }
        } catch { }
    }
    $tmp = [IO.Path]::Combine($dir, ".$Provider-$([Guid]::NewGuid().ToString('N')).tmp")
    try {
        $json = ConvertTo-Json -InputObject $row -Depth 3 -Compress
        [IO.File]::WriteAllText($tmp, $json, [Text.UTF8Encoding]::new($false))
        if (-not [IO.File]::Exists($destination)) {
            try { [IO.File]::Move($tmp, $destination); return } catch [IO.IOException] {
                if (-not [IO.File]::Exists($destination)) { throw }
            }
        }
        [IO.File]::Replace($tmp, $destination, [System.Management.Automation.Language.NullString]::Value)
    } finally {
        if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
    }
}

function Receive-Limits([byte[]]$bytes, [long]$observed) {
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    $payload = ConvertFrom-Json -InputObject ($utf8.GetString($bytes).TrimStart([char]0xFEFF))
    $plan = $null
    if ($Provider -eq 'claude') {
        $limits = Read-Field $payload 'rate_limits'
        $short = Read-ClaudeWindow (Read-Field $limits 'five_hour') $observed
        $week = Read-ClaudeWindow (Read-Field $limits 'seven_day') $observed
        $label = 'Claude'
    } else {
        $reportedTier = Read-Field $payload 'plan_tier'
        if ($reportedTier -is [string] -and
            $reportedTier.Trim() -match '^(free|(?:google )?(?:ai )?(?:plus|pro|ultra)|trial|enterprise|antigravity starter quota)$') {
            $plan = $reportedTier.Trim()
        }
        $quota = Read-Field $payload 'quota'
        # Accept only group IDs that explicitly describe the Gemini group and indicated window.
        $short = Read-GeminiWindow $quota @('gemini-5h','gemini-5-hour','gemini-five-hour') $observed
        $week = Read-GeminiWindow $quota @('gemini-weekly','gemini-7d','gemini-seven-day') $observed
        $label = 'Antigravity'
    }
    $hasValues = $null -ne $short.Remaining -or $null -ne $week.Remaining
    $state = if ($hasValues) { 'OK' } else { 'NONE' }
    $mutex = [Threading.Mutex]::new($false, "Local\ProPig.QuotaStatus.$Provider")
    $held = $false
    try {
        try { $held = $mutex.WaitOne(500) } catch [Threading.AbandonedMutexException] { $held = $true }
        if ($held) {
            $awaitingResponse = $Provider -eq 'claude' -and $null -eq $limits -and
                $null -eq (Read-Field (Read-Field $payload 'context_window') 'current_usage')
            Save-Measurement $PSScriptRoot ([ordered]@{status=$state; measuredAt=$observed; short=$short.Remaining;
                weekly=$week.Remaining; shortReset=$short.Reset; weeklyReset=$week.Reset; planTier=$plan}) $awaitingResponse
        }
    } finally {
        if ($held) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
    if ($Relay) { return }
    $parts = @($label)
    if ($null -ne $short.Remaining) { $parts += ('5h {0}%' -f $short.Remaining.ToString('0.##',$inv)) }
    if ($null -ne $week.Remaining) { $parts += ('7d {0}%' -f $week.Remaining.ToString('0.##',$inv)) }
    if (-not $hasValues) { $parts += 'quota pending' }
    [Console]::WriteLine(($parts -join ' | '))
}

function Start-Original([string]$encoded) {
    if ($Provider -ne 'claude' -or $encoded.Length -gt 16384) { throw 'Invalid relay.' }
    $spec = ConvertFrom-Json -InputObject ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded)))
    $path = $spec.File
    if ($path -isnot [string] -or $path -cnotmatch '^[A-Za-z]:[\\/][\p{L}\p{Nd}._,+=/\\@-]+(?i:\.cmd)\z' -or
        ![IO.Path]::GetFullPath($path).Equals($path, [StringComparison]::OrdinalIgnoreCase) -or
        $spec.Arguments -isnot [array] -or $spec.Arguments.Length -gt 12) { throw 'Unsupported relay path.' }
    # Only the deliberately limited token grammar the installer accepts can reach cmd. No shell expression is evaluated.
    foreach ($part in $spec.Arguments) {
        if ($part -isnot [string] -or $part -cnotmatch '^(?:[\p{L}\p{Nd}_.,+=@-]+|"[\p{L}\p{Nd} _.,+=@-]*")\z') { throw 'Unsupported relay argument.' }
    }
    for ($item = $path; $item; $item = [IO.Path]::GetDirectoryName($item)) {
        if (([IO.File]::GetAttributes($item) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Linked relay path.' }
    }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = [IO.Path]::Combine([Environment]::SystemDirectory, 'cmd.exe')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $tail = if ($spec.Arguments.Length) { ' ' + ($spec.Arguments -join ' ') } else { '' }
    $start.Arguments = '/d /v:off /s /c ""' + $path + '"' + $tail + '"'
    return [Diagnostics.Process]::Start($start)
}

$original = $null
try {
    if ($Relay) { $original = Start-Original $Relay }
    $observed = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $source = [Console]::OpenStandardInput()
    $copy = [IO.MemoryStream]::new()
    $chunk = [byte[]]::new(8192)
    $collect = $true
    $pipe = if ($original) { $original.StandardInput.BaseStream }
    while (($n = $source.Read($chunk, 0, $chunk.Length)) -gt 0) {
        if ($null -ne $pipe) {
            try { $pipe.Write($chunk, 0, $n) } catch [IO.IOException] { $pipe = $null }
        }
        if ($collect -and $copy.Length + $n -gt 65536) { $collect = $false }
        if ($collect) { $copy.Write($chunk, 0, $n) }
    }
    if ($original) { $original.StandardInput.BaseStream.Close() }
    try { if ($collect) { Receive-Limits $copy.ToArray() $observed } }
    catch { if (!$Relay) { [Console]::WriteLine('ProPig | quota unavailable') } }
    finally { $copy.Dispose() }
} catch {
    if (!$Relay) { [Console]::WriteLine('ProPig | quota unavailable') }
    elseif (!$original) { [Console]::Error.WriteLine('ProPig: the original status line could not be started.'); [Environment]::Exit(1) }
} finally {
    if ($original) {
        $original.StandardInput.BaseStream.Close()
        $original.WaitForExit()
        $code = $original.ExitCode
        $original.Dispose()
        [Environment]::Exit($code)
    }
}
