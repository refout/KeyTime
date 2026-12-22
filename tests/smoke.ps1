param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\KeyMouseStats\bin\Release\net10.0-windows\KeyMouseStats.exe'),
    [switch]$SkipAutoStart
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$Exe = (Resolve-Path $Exe).Path
$testHome = Join-Path $projectRoot '.testrun'
$script:passed = 0
$script:failed = 0

function Write-Check([bool]$condition, [string]$message) {
    if ($condition) {
        $script:passed++
        Write-Host "  [PASS] $message"
    } else {
        $script:failed++
        Write-Host "  [FAIL] $message" -ForegroundColor Red
    }
}

function Get-TestPipeName([string]$dataDir) {
    $full = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($dataDir))
    $default = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'KeyMouseStats')))
    if ($full.Equals($default, [StringComparison]::OrdinalIgnoreCase)) { return 'KeyMouseStats.Control.v1' }
    [uint32]$h = 2166136261
    foreach ($ch in $full.ToLowerInvariant().ToCharArray()) {
        $h = $h -bxor [uint32][int]$ch
        $h = [uint32](([uint64]$h * 16777619) % 4294967296)
    }
    return 'KeyMouseStats.Control.v1.' + $h.ToString('x8')
}

function Get-DisplayWidth([string]$text) {
    $w = 0
    foreach ($ch in $text.ToCharArray()) {
        $c = [int]$ch
        if ($c -ge 0x1100 -and ($c -le 0x115F -or ($c -ge 0x2E80 -and $c -le 0xA4CF) -or ($c -ge 0xAC00 -and $c -le 0xD7A3) -or ($c -ge 0xF900 -and $c -le 0xFAFF) -or ($c -ge 0xFE30 -and $c -le 0xFE6F) -or ($c -ge 0xFF00 -and $c -le 0xFF60) -or ($c -ge 0xFFE0 -and $c -le 0xFFE6))) { $w += 2 }
        else { $w += 1 }
    }
    return $w
}

$pipeName = Get-TestPipeName $testHome

function Send-Ipc([string]$command, [int]$timeoutMs = 900) {
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [System.IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect($timeoutMs)
        $sw = [System.IO.StreamWriter]::new($pipe, [System.Text.UTF8Encoding]::new($false), 1024, $true)
        $sw.AutoFlush = $true
        $sr = [System.IO.StreamReader]::new($pipe, [System.Text.Encoding]::UTF8, $false, 1024, $true)
        $sw.WriteLine($command)
        $out = @()
        while ($true) {
            $line = $sr.ReadLine()
            if ($null -eq $line -or $line -eq 'END') { break }
            $out += $line
        }
        return ($out -join "`n")
    } finally {
        $pipe.Dispose()
    }
}

function ConvertFrom-Status([string]$text) {
    $map = @{}
    foreach ($line in ($text -split "`n")) {
        $i = $line.IndexOf('=')
        if ($i -gt 0) { $map[$line.Substring(0, $i).Trim()] = $line.Substring($i + 1).Trim() }
    }
    return $map
}

function Wait-Daemon([int]$seconds = 6) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try {
            if ((Send-Ipc 'PING' 250) -eq 'PONG') { return $true }
        } catch { }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

function Start-TestDaemon {
    $env:KEYMOUSE_STATS_TEST_API = '1'
    $env:KEYMOUSE_STATS_TEST_UNLOCKED = '1'
    $env:KEYMOUSE_STATS_TEST_ISOLATE = '1'
    $env:KEYMOUSE_STATS_COUNT_INJECTED = '1'
    $p = Start-Process -FilePath $Exe -ArgumentList @('--daemon', '--data-dir', $testHome) -PassThru -WindowStyle Hidden
    if (-not (Wait-Daemon 6)) { throw 'daemon did not answer PING' }
    return $p
}

$regPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$priorAutoStart = (Get-ItemProperty -Path $regPath -Name 'KeyMouseStats' -ErrorAction SilentlyContinue).KeyMouseStats
try {
    if (Test-Path -LiteralPath $testHome) { Remove-Item -LiteralPath $testHome -Recurse -Force }
    New-Item -ItemType Directory -Path $testHome | Out-Null

    Write-Host '== 1. CLI basics =='
    $version = (& $Exe --version | Out-String).Trim()
    Write-Check ($LASTEXITCODE -eq 0 -and $version -eq 'KeyMouseStats 1.0.0') '--version prints version'
    $help = & $Exe --help | Out-String
    Write-Check ($help -match '--daemon' -and $help -match '--keep-awake' -and $help -match '--export') '--help lists main commands'

    Write-Host '== 2. Empty snapshot =='
    $empty = @(& $Exe --once --data-dir $testHome --width 100 --height 30 | Out-String -Stream)
    Write-Check ($LASTEXITCODE -eq 0 -and $empty.Count -eq 30) '100x30 snapshot has exactly 30 lines'
    $emptyText = $empty -join "`n"
    Write-Check ($emptyText -match 'KeyMouseStats' -and $emptyText -match '\d{2}:\d{2}:\d{2}' -and $emptyText -notmatch '查看 \d{4}|· 今天' -and $emptyText -match '键盘按键') 'empty snapshot shows title, clock (no redundant date text) and cards'
    Write-Check (@($empty | Where-Object { (Get-DisplayWidth $_) -gt 100 }).Count -eq 0) 'no snapshot line exceeds 100 display columns'

    Write-Host '== 3. Daemon, input counting, time accounting =='
    $daemon = Start-TestDaemon
    Write-Check ($null -ne $daemon -and -not $daemon.HasExited) 'daemon started and answers PING'
    $log1 = Get-Content -LiteralPath (Join-Path $testHome 'daemon.log') -Encoding UTF8 -Raw
    Write-Check ($log1 -match 'keyboard hook installed' -and $log1 -match 'mouse hook installed') 'WH_KEYBOARD_LL and WH_MOUSE_LL hooks installed'

    $keys = [ordered]@{
        65=20; 83=8; 68=6; 70=6; 74=6; 75=6; 76=6; 13=5; 32=12; 8=4; 9=3; 27=2; 160=5; 162=3; 49=4; 50=4; 51=4;
        81=2; 87=2; 69=2; 82=2; 84=2; 89=2; 85=2; 73=2; 79=2; 80=2; 186=2; 222=2;
        189=1; 187=1; 219=1; 221=1; 220=1; 188=1; 190=1; 191=1; 192=1;
        112=1; 113=1; 114=1; 115=1; 116=1; 117=1; 118=1; 119=1; 120=1; 121=1; 122=1; 123=1
    }
    $keyTotal = 0
    foreach ($kv in $keys.GetEnumerator()) {
        $r = Send-Ipc "SIMULATE KEY $($kv.Key) $($kv.Value)"
        if ($r -ne 'OK') { throw "simulate key $($kv.Key) failed: $r" }
        $keyTotal += $kv.Value
    }
    $mouseCmds = @(
        @('SIMULATE MOUSE left 26', 26), @('SIMULATE MOUSE right 7', 7), @('SIMULATE MOUSE middle 3', 3),
        @('SIMULATE MOUSE x1 2', 2), @('SIMULATE MOUSE x2 1', 1),
        @('SIMULATE WHEEL v 120 15', 15), @('SIMULATE WHEEL v -120 6', 6),
        @('SIMULATE WHEEL v 30 4', 4), @('SIMULATE WHEEL v 60 1', 1), @('SIMULATE WHEEL v -120 1', 1),
        @('SIMULATE WHEEL h 120 3', 3), @('SIMULATE WHEEL h -120 1', 1),
        @('SIMULATE KEY 65 5', 5)
    )
    foreach ($item in $mouseCmds) {
        $r = Send-Ipc $item[0]
        if ($r -ne 'OK') { throw "simulate failed: $($item[0]) => $r" }
    }
    $keyTotal += 5
    $mouseTotal = 26 + 7 + 3 + 2 + 1
    $wheelTotal = 16 + 7 + 3 + 1

    $ka = ConvertFrom-Status (Send-Ipc 'KEEP_AWAKE 1h')
    Write-Check ($ka['KEEP_AWAKE_MODE'] -eq '1' -and [int]$ka['KEEP_AWAKE_REMAINING'] -ge 3590 -and [int]$ka['KEEP_AWAKE_REMAINING'] -le 3600) 'KEEP_AWAKE 1h enters timed mode with ~3600s remaining'

    Start-Sleep -Milliseconds 4600
    $dataFile = Join-Path $testHome 'data\2026-12-22.json'
    $json = Get-Content -LiteralPath $dataFile -Encoding UTF8 -Raw | ConvertFrom-Json
    $distinct = @($json.keyboard.PSObject.Properties).Count
    $sumKeys = (@($json.keyboard.PSObject.Properties) | Measure-Object -Property Value -Sum).Sum
    $sumMouse = (@($json.mouseButtons.PSObject.Properties) | Measure-Object -Property Value -Sum).Sum
    $sumWheel = (@($json.wheel.PSObject.Properties) | Measure-Object -Property Value -Sum).Sum

    Write-Check ($sumKeys -eq $keyTotal -and $distinct -eq 50) "keyboard total=$sumKeys expected=$keyTotal distinct=$distinct expected=50"
    Write-Check ($json.keyboard.A -eq 25 -and $json.keyboard.Space -eq 12 -and $json.keyboard.Enter -eq 5 -and $json.keyboard.LeftShift -eq 5 -and $json.keyboard.F12 -eq 1 -and $json.keyboard.PSObject.Properties[';'].Value -eq 2) 'key names A, Space, Enter, LeftShift, F12, ; counted correctly'
    Write-Check ($sumMouse -eq $mouseTotal -and $json.mouseButtons.Left -eq 26 -and $json.mouseButtons.Right -eq 7 -and $json.mouseButtons.Middle -eq 3 -and $json.mouseButtons.X1 -eq 2 -and $json.mouseButtons.X2 -eq 1) "mouse buttons total=$sumMouse expected=$mouseTotal"
    Write-Check ($sumWheel -eq $wheelTotal -and $json.wheel.Up -eq 16 -and $json.wheel.Down -eq 7 -and $json.wheel.Right -eq 3 -and $json.wheel.Left -eq 1) "wheel notches total=$sumWheel expected=$wheelTotal (Up=16 Down=7 Right=3 Left=1)"
    Write-Check ($json.screenOnSeconds -ge 3 -and $json.activeSeconds -ge 2 -and $json.idleSeconds -ge 0 -and $json.lockedSeconds -eq 0 -and $json.screenOffSeconds -eq 0) "durations: screenOn=$($json.screenOnSeconds) active=$($json.activeSeconds) idle=$($json.idleSeconds) locked=$($json.lockedSeconds)"
    Write-Check ($json.keepAwakeSeconds -ge 2) "keep-awake seconds accumulated: $($json.keepAwakeSeconds)"
    Write-Check ($null -ne $json.firstInputAt -and $null -ne $json.lastInputAt -and $json.updatedAt -match '^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$') 'input timestamps and updatedAt persisted'

    Write-Host '== 4. Keep-awake control =='
    $cycleExpected = @(@(1, 7000), @(2, 0), @(0, 0), @(1, 1700), @(1, 3500))
    foreach ($exp in $cycleExpected) {
        $st = ConvertFrom-Status (Send-Ipc 'KEEP_AWAKE_CYCLE')
        $mode = [int]$st['KEEP_AWAKE_MODE']; $rem = [int]$st['KEEP_AWAKE_REMAINING']
        $modeOk = $mode -eq $exp[0]
        $remOk = if ($exp[1] -eq 0) { $rem -eq 0 } else { $rem -ge $exp[1] }
        Write-Check ($modeOk -and $remOk) "cycle -> mode=$mode remaining=$rem"
    }
    $bad = Send-Ipc 'KEEP_AWAKE nonsense'
    Write-Check ($bad -like 'ERR=*') 'invalid keep-awake spec rejected'
    $short = ConvertFrom-Status (Send-Ipc 'KEEP_AWAKE 45s')
    Write-Check ($short['KEEP_AWAKE_MODE'] -eq '1' -and [int]$short['KEEP_AWAKE_REMAINING'] -le 45 -and [int]$short['KEEP_AWAKE_REMAINING'] -ge 40) 'explicit 45s duration accepted'
    $off = ConvertFrom-Status (Send-Ipc 'KEEP_AWAKE off')
    Write-Check ($off['KEEP_AWAKE_MODE'] -eq '0') 'KEEP_AWAKE off turns keep-awake off'

    Write-Host '== 5. CLI status/export =='
    $statusText = & $Exe --status --data-dir $testHome | Out-String
    Write-Check ($LASTEXITCODE -eq 0 -and $statusText -match '后台采集：运行中' -and $statusText -match "键盘按键：$($keyTotal.ToString('N0')) 次" -and $statusText -match '屏幕常亮') '--status reports running daemon and totals'
    $csvPath = Join-Path $testHome 'exports\smoke.csv'
    $exportOut = & $Exe --export csv --data-dir $testHome --out $csvPath | Out-String
    $csv = Get-Content -LiteralPath $csvPath -Encoding UTF8 -Raw
    Write-Check ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $csvPath) -and $exportOut -match '已导出') '--export csv writes file'
    Write-Check ($csv -match 'date,category,item,count' -and $csv -match ',keyboard,A,25' -and $csv -match ',mouse_button,Left,26' -and $csv -match ',wheel,Up,16' -and $csv -match ',duration_seconds,screen_on_seconds,') 'CSV contains expected rows'
    $jsonOutPath = Join-Path $testHome 'exports\smoke.json'
    & $Exe --export json --data-dir $testHome --out $jsonOutPath | Out-Null
    $exported = Get-Content -LiteralPath $jsonOutPath -Encoding UTF8 -Raw | ConvertFrom-Json
    Write-Check ($LASTEXITCODE -eq 0 -and $exported.keyboard.A -eq 25 -and $exported.wheel.Up -eq 16) '--export json writes valid snapshot'

    Write-Host '== 6. TUI snapshots =='
    $overview = @(& $Exe --once --data-dir $testHome --width 100 --height 30 | Out-String -Stream)
    $ovText = $overview -join "`n"
    Write-Check ($overview.Count -eq 30 -and @($overview | Where-Object { (Get-DisplayWidth $_) -gt 100 }).Count -eq 0) 'overview 100x30 fits the canvas'
    Write-Check ($ovText -match '键盘频率' -and $ovText -match ([regex]::Escape($keyTotal.ToString('N0')) + ' 次') -and $ovText -match '屏幕常亮' -and $ovText -match '\d{2}:\d{2}:\d{2}' -and $ovText -notmatch '查看 \d{4}|· 今天|后台采集中|开机自启') 'overview shows minimal header, cards, rankings and keep-awake block'
    $kb = @(& $Exe --once --data-dir $testHome --width 100 --height 30 --view keyboard | Out-String -Stream)
    $kbText = $kb -join "`n"
    Write-Check ($kb.Count -eq 30 -and $kbText -match '第 1 / 2 页' -and $kbText -match 'LeftShift' -and $kbText -match 'Space') 'keyboard view page 1 fits 100x30'
    $kb2 = @(& $Exe --once --data-dir $testHome --width 100 --height 30 --view keyboard --page 2 | Out-String -Stream)
    $kb2Text = $kb2 -join "`n"
    Write-Check ($kb2Text -match '第 2 / 2 页' -and $kb2Text -match '50\.') 'keyboard view page 2 shows remaining keys'
    $narrow = @(& $Exe --once --data-dir $testHome --width 80 --height 30 | Out-String -Stream)
    Write-Check ($narrow.Count -eq 30 -and @($narrow | Where-Object { (Get-DisplayWidth $_) -gt 80 }).Count -eq 0 -and ($narrow -join "`n") -match '键盘频率') 'narrow 80x30 layout fits 80 columns'
    $wide = @(& $Exe --once --data-dir $testHome --width 120 --height 36 --view keyboard | Out-String -Stream)
    Write-Check ($wide.Count -eq 36 -and @($wide | Where-Object { (Get-DisplayWidth $_) -gt 120 }).Count -eq 0 -and ($wide -join "`n") -match '第 1 / 1 页') 'wide 120x36 keyboard layout fits 120 columns'
    $small = (@(& $Exe --once --data-dir $testHome --width 70 --height 20 | Out-String -Stream)) -join "`n"
    Write-Check ($small -match '终端窗口太小') 'too-small terminal shows resize hint'

    Write-Host '== 7. Stop, persistence, restart =='
    $stopOut = & $Exe --stop --data-dir $testHome | Out-String
    $daemon.WaitForExit(4000) | Out-Null
    Write-Check ($LASTEXITCODE -eq 0 -and $daemon.HasExited -and $stopOut -match '已停止') '--stop shuts daemon down cleanly'
    $log2 = Get-Content -LiteralPath (Join-Path $testHome 'daemon.log') -Encoding UTF8 -Raw
    Write-Check ($log2 -notmatch 'wndproc error' -and $log2 -match 'daemon stopped') 'daemon log has no wndproc errors and records clean stop'
    $jsonAfter = Get-Content -LiteralPath $dataFile -Encoding UTF8 -Raw | ConvertFrom-Json
    Write-Check ($jsonAfter.keyboard.A -eq 25 -and $jsonAfter.mouseButtons.Left -eq 26) 'final flush preserved counters after stop'

    $daemon2 = Start-TestDaemon
    Send-Ipc 'SIMULATE KEY 65 1' | Out-Null
    Start-Sleep -Milliseconds 2600
    & $Exe --stop --data-dir $testHome | Out-Null
    $daemon2.WaitForExit(4000) | Out-Null
    $jsonReload = Get-Content -LiteralPath $dataFile -Encoding UTF8 -Raw | ConvertFrom-Json
    Write-Check ($jsonReload.keyboard.A -eq 26) 'restart loads existing daily file and keeps counting (A=26)'

    if (-not $SkipAutoStart) {
        Write-Host '== 8. Autostart registry roundtrip =='
        $installOut = & $Exe --install-autostart --data-dir $testHome | Out-String
        $regVal = (Get-ItemProperty -Path $regPath -Name 'KeyMouseStats' -ErrorAction SilentlyContinue).KeyMouseStats
        Write-Check ($LASTEXITCODE -eq 0 -and $null -ne $regVal -and $regVal -like "*--daemon*" -and $regVal -like "*--data-dir*$testHome*" -and $installOut -match '开机自启：已开启') '--install-autostart registers HKCU Run command and starts daemon'
        $stAuto = & $Exe --autostart-status --data-dir $testHome | Out-String
        Write-Check ($stAuto -match '已开启') '--autostart-status reports enabled'
        & $Exe --stop --data-dir $testHome | Out-Null
        Start-Sleep -Milliseconds 400
        $uninstallOut = & $Exe --uninstall-autostart --data-dir $testHome | Out-String
        $regAfter = (Get-ItemProperty -Path $regPath -Name 'KeyMouseStats' -ErrorAction SilentlyContinue).KeyMouseStats
        Write-Check ($LASTEXITCODE -eq 0 -and $null -eq $regAfter -and $uninstallOut -match '已关闭') '--uninstall-autostart removes HKCU Run value'
    }
}
finally {
    # Always clean up the test daemon and restore the user's own autostart value.
    try { & $Exe --stop --data-dir $testHome 2>$null | Out-Null } catch { }
    Get-Process -Name KeyMouseStats -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | ForEach-Object {
        try { if (-not $_.WaitForExit(1500)) { $_.Kill() } } catch { }
    }
    try {
        if ($null -ne $priorAutoStart) {
            Set-ItemProperty -Path $regPath -Name 'KeyMouseStats' -Value $priorAutoStart
        } else {
            Remove-ItemProperty -Path $regPath -Name 'KeyMouseStats' -ErrorAction SilentlyContinue
        }
    } catch { }
}

Write-Host ''
Write-Host "RESULT: passed=$script:passed failed=$script:failed"
if ($script:failed -gt 0) { exit 1 }
exit 0