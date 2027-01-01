# Opens SleekHub with a separate data folder, clicks through it, saves a picture of each page and reports start-up time, memory and idle CPU.
# Adds a sample Prism Launcher instance when Prism is not installed. Meant for CI. With -Log, small pictures are also written to the log as base64.
param([string]$Exe, [string]$Out = 'shots', [switch]$Log = $true, [switch]$Small, [ValidateSet('all', 'pages', 'tools', 'new', 'update', 'languages', 'more', 'plans', 'clips', 'tuner', 'wish', 'photos')][string]$Part = 'all')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Mouse { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, nint e); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[void][Mouse]::SetProcessDPIAware()
if ($env:CI) {
    # A new Windows account is first asked about its privacy settings, on top of everything else. Only on GitHub's own throw-away machines.
    Get-Process CloudExperienceHost*, WWAHost, UserOOBEBroker, WebExperienceHost* -ErrorAction SilentlyContinue | ForEach-Object { "CLOSING Windows' first questions: $($_.Name)"; Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
}
# GitHub's ARM machines set up their Linux subsystem at some moment, in a window on top of ours.
if ($env:CI -and $env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { Start-Job { while ($true) { Get-Process wsl -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 300 } } | Out-Null }
if (-not $Small) {
    if (Get-Command Set-DisplayResolution -ErrorAction SilentlyContinue) { try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null; Start-Sleep 3 } catch { "Resolution unchanged: $_" } }
    else {
        Add-Type 'using System; using System.Runtime.InteropServices; public static class Screen0 { [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(byte[] mode, int flags); public static int Set(int w, int h) { var m = new byte[220]; BitConverter.GetBytes((ushort)220).CopyTo(m, 68); BitConverter.GetBytes(0x180000).CopyTo(m, 72); BitConverter.GetBytes(w).CopyTo(m, 172); BitConverter.GetBytes(h).CopyTo(m, 176); return ChangeDisplaySettingsW(m, 0); } }'
        foreach ($s in (1920, 1080), (1600, 900), (1280, 1024), (1280, 720)) { if ([Screen0]::Set($s[0], $s[1]) -eq 0) { break } }
        Start-Sleep 3
    }
}
"SCREEN $([Windows.Forms.Screen]::PrimaryScreen.Bounds)"
New-Item -ItemType Directory -Force $Out | Out-Null

if ($env:CI) {
    if ($env:JAVA_HOME_21_X64) { $env:JAVA_HOME = $env:JAVA_HOME_21_X64 }
    $p = "$env:APPDATA\PrismLauncher"; $app = "$env:LOCALAPPDATA\Programs\PrismLauncher"
    if (-not (Test-Path $p)) {
        New-Item -ItemType Directory -Force "$p\instances\Sample\minecraft\logs", "$p\instances\Sample\minecraft\mods", $app | Out-Null
        Copy-Item "$env:WINDIR\System32\cmd.exe" "$app\prismlauncher.exe"
        Set-Content "$p\prismlauncher.cfg" "[General]`nInstanceDir=instances"
        Set-Content "$p\instances\Sample\instance.cfg" "[General]`nInstanceType=OneSix`nname=Fabric Sample`ntotalTimePlayed=5400`nlastLaunchTime=1760000000000"
        Set-Content "$p\instances\Sample\mmc-pack.json" '{"components":[{"uid":"net.minecraft","version":"1.21.1"},{"uid":"net.fabricmc.fabric-loader","version":"0.16.9"}],"formatVersion":1}'
        New-Item -ItemType Directory -Force "$p\instances\Sample\minecraft\saves\Hilltop\region", "$p\instances\Sample\minecraft\screenshots" | Out-Null
        [IO.File]::WriteAllBytes("$p\instances\Sample\minecraft\saves\Hilltop\level.dat", [Convert]::FromBase64String('H4sIAMTsLWsC/+NiYOBiYHFJLEnkYOD0SS1LzfFLzE1l4PHIzMkpyS9QcEosTmVm4HAHCoZUFqQyAAELA5dPYnFJQE5iZWoKAwPj7MAJh4DCABuuXWtKAAAA'))
        [IO.File]::WriteAllBytes("$p\instances\Sample\minecraft\saves\Hilltop\region\r.0.0.mca", (New-Object byte[] 2000000))
        1..5 | ForEach-Object { $b = New-Object Drawing.Bitmap 1280, 720; $g = [Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::FromArgb(30 * $_, 90, 200 - 30 * $_)); $g.Dispose(); $b.Save("$p\instances\Sample\minecraft\screenshots\2026-12-0$($_)_12.00.00.png"); $b.Dispose() }
        [IO.File]::WriteAllBytes("$p\instances\Sample\minecraft\servers.dat", [Convert]::FromBase64String('CgAACQAHc2VydmVycwoAAAACCAAEbmFtZQANUHVibGljIHNlcnZlcggAAmlwAAtoeXBpeGVsLm5ldAAIAARuYW1lAA1DbG9zZWQgc2VydmVyCAACaXAACzEyNy4wLjAuMToxAAA='))
        [IO.File]::WriteAllBytes("$p\instances\Sample\minecraft\mods\rei.jar", [Convert]::FromBase64String('UEsDBBQAAAAIAAEmmV3s6s4yUwAAAF8AAAAPAAAAZmFicmljLm1vZC5qc29uq1bKTFGyUlAqSs1U0lFQykvMTQVxg/JL0zNyKhVc80AMBc+S1NxikHxZalFxZn4eSIkhiJ+SWpCal1IM5FcrJefkl2ToJufnpWWmgxRoKdXWAgBQSwECFAMUAAAACAABJpld7OrOMlMAAABfAAAADwAAAAAAAAAAAAAAgAEAAAAAZmFicmljLm1vZC5qc29uUEsFBgAAAAABAAEAPQAAAIAAAAAAAA=='))
        New-Item -ItemType Directory -Force "$p\instances\Sample\minecraft\resourcepacks" | Out-Null
        [IO.File]::WriteAllBytes("$p\instances\Sample\minecraft\resourcepacks\Sample Pack.zip", [Convert]::FromBase64String('UEsDBBQAAAAIAAEmmV1rqdZqNgAAAD0AAAALAAAAcGFjay5tY21ldGGrVipITM5WslKoBjPi0/KLchNLgHxjEx0FpZTU4uSizIKSzPw8oJCSo0JxYm5BTqoCWE9tLQBQSwECFAMUAAAACAABJplda6nWajYAAAA9AAAACwAAAAAAAAAAAAAAgAEAAAAAcGFjay5tY21ldGFQSwUGAAAAAAEAAQA5AAAAXwAAAAAA'))
        # The oldest Mod Menu for this version, so there is a real update to find and install.
        try {
            $v = Invoke-RestMethod 'https://api.modrinth.com/v2/project/modmenu/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%221.21.1%22%5D' -UserAgent 'SleekHub-ui-check'
            $f = $v[-1].files[0]; Invoke-WebRequest $f.url -OutFile "$p\instances\Sample\minecraft\mods\$($f.filename)" -UserAgent 'SleekHub-ui-check'; "OLD MOD $($f.filename) of $($v.Count) versions"
        } catch { "OLD MOD not downloaded: $_" }
        # A Steam game, for the pages that games outside Minecraft have.
        $st = "$env:LOCALAPPDATA\SampleSteam"; New-Item -ItemType Directory -Force "$st\steamapps\common\Team Fortress 2", "$HOME\Saved Games\Team Fortress 2" | Out-Null
        Copy-Item "$env:WINDIR\System32\cmd.exe" "$st\steam.exe"; Set-Content "$HOME\Saved Games\Team Fortress 2\slot1.sav" 'one'
        Set-Content "$st\steamapps\libraryfolders.vdf" "`"libraryfolders`"`n{`n`"0`"`n{`n`"path`" `"$($st.Replace('\','\\'))`"`n}`n}"
        Set-Content "$st\steamapps\appmanifest_440.acf" "`"AppState`"`n{`n`"appid`" `"440`"`n`"name`" `"Team Fortress 2`"`n`"StateFlags`" `"4`"`n`"installdir`" `"Team Fortress 2`"`n`"SizeOnDisk`" `"26000000000`"`n}"
        New-Item 'HKCU:\Software\Valve\Steam' -Force | Out-Null; Set-ItemProperty 'HKCU:\Software\Valve\Steam' SteamPath $st
        $art = "$st\appcache\librarycache\440\art"; New-Item -ItemType Directory -Force $art | Out-Null
        try { Invoke-WebRequest 'https://cdn.cloudflare.steamstatic.com/steam/apps/440/library_hero.jpg' -OutFile "$art\library_hero.jpg" } catch { "NO WIDE PICTURE $_" }
        # Achievements the way Steam keeps them.
        New-Item -ItemType Directory -Force "$st\appcache\stats", "$st\userdata\55\config\librarycache" | Out-Null; Set-Content "$st\userdata\55\config\localconfig.vdf" 'x'
        [IO.File]::WriteAllBytes("$st\appcache\stats\UserGameStatsSchema_440.bin", [Convert]::FromBase64String('ADQ0MAABZ2FtZW5hbWUAVGVhbSBGb3J0cmVzcyAyAABzdGF0cwAAMQABdHlwZQA0AAFpZAAxAABiaXRzAAAwAAFuYW1lAFRGXzAAAmJpdAAAAAAAAGRpc3BsYXkAAG5hbWUAAWVuZ2xpc2gASGVhZCBvZiB0aGUgQ2xhc3MACABkZXNjAAFlbmdsaXNoAFBsYXkgYSBjb21wbGV0ZSByb3VuZCB3aXRoIGV2ZXJ5IGNsYXNzLgAIAWhpZGRlbgAwAAgIADEAAW5hbWUAVEZfMQACYml0AAEAAAAAZGlzcGxheQAAbmFtZQABZW5nbGlzaABXb3JsZCBUcmF2ZWxlcgAIAGRlc2MAAWVuZ2xpc2gAUGxheSBhIGNvbXBsZXRlIGdhbWUgb24gc2l4IGRpZmZlcmVudCBtYXBzLgAIAWhpZGRlbgAwAAgIADIAAW5hbWUAVEZfMgACYml0AAIAAAAAZGlzcGxheQAAbmFtZQABZW5nbGlzaABUZWFtIERvY3RvcgAIAGRlc2MAAWVuZ2xpc2gAQnVpbGQgdXAgNzAwMCBoZWFsIHBvaW50cyBhcyBhIE1lZGljLgAIAWhpZGRlbgAwAAgIADMAAW5hbWUAVEZfMwACYml0AAMAAAAAZGlzcGxheQAAbmFtZQABZW5nbGlzaABTZW50cnkgR3VubmVyAAgAZGVzYwABZW5nbGlzaABHZXQgMTAga2lsbHMgd2l0aCBhIHNpbmdsZSBzZW50cnkuAAgBaGlkZGVuADAACAgANAABbmFtZQBURl80AAJiaXQABAAAAABkaXNwbGF5AABuYW1lAAFlbmdsaXNoAE5lbWVzaXMACABkZXNjAAFlbmdsaXNoAEdldCBmaXZlIGRvbWluYXRpb25zLgAIAWhpZGRlbgAwAAgIADUAAW5hbWUAVEZfNQACYml0AAUAAAAAZGlzcGxheQAAbmFtZQABZW5nbGlzaABXaXRoIEZyaWVuZHMgTGlrZSBUaGVzZQAIAGRlc2MAAWVuZ2xpc2gAUGxheSBpbiBhIGdhbWUgd2l0aCBzZXZlbiBvciBtb3JlIGZyaWVuZHMuAAgBaGlkZGVuADAACAgANgABbmFtZQBURl82AAJiaXQABgAAAABkaXNwbGF5AABuYW1lAAFlbmdsaXNoAEhhcmQgdG8gS2lsbAAIAGRlc2MAAWVuZ2xpc2gAR2V0IGZpdmUga2lsbHMgaW4gYSByb3cgd2l0aG91dCBkeWluZy4ACAFoaWRkZW4AMAAICAgICAgI'))
        [IO.File]::WriteAllBytes("$st\appcache\stats\UserGameStats_55_440.bin", [Convert]::FromBase64String('AGNhY2hlAAJjcmMABQAAAAAxAAJkYXRhAAsAAAAAQWNoaWV2ZW1lbnRUaW1lcwACMAAAgSRpAjEAQMMzaQIzAIAFQ2kICAgI'))
        Set-Content "$st\userdata\55\config\librarycache\440.json" '[["achievements",{"version":2,"data":{"vecUnachieved":[{"strID":"TF_2","strName":"x","flAchieved":31.4},{"strID":"TF_4","strName":"x","flAchieved":22.8},{"strID":"TF_5","strName":"x","flAchieved":4.1},{"strID":"TF_6","strName":"x","flAchieved":18.0}]}}]]'
        $b = New-Object byte[] 3000000; (New-Object Random 1).NextBytes($b); New-Item -ItemType Directory -Force "$HOME\Videos\old" | Out-Null
        'clip.mp4', 'old\clip copy.mp4' | ForEach-Object { [IO.File]::WriteAllBytes("$HOME\Videos\$_", $b); Start-Sleep -Milliseconds 50 }
        Copy-Item "$PSScriptRoot\..\tests\samples\clip.mp4" "$HOME\Videos\Good moment.mp4"; (Get-Item "$HOME\Videos\Good moment.mp4").LastWriteTime = (Get-Date).AddMinutes(1)
        Set-Content "$p\instances\Sample\minecraft\logs\latest.log" "[12:00:00] [main/INFO]: Loading Minecraft 1.21.1`n[12:00:01] [main/ERROR]: java.lang.OutOfMemoryError: Java heap space"
    }
}

# For the pictures on the website: a Steam library of real games. Covers come from Steam, the way they do for everybody; hours and dates are made up.
if ($Part -eq 'photos') {
    if (-not $env:CI) { throw 'This part writes a sample Steam library and is only for a machine of the CI.' }
    $games = @(
        @(1145360, 'Hades', 4210, 1), @(367520, 'Hollow Knight', 2890, 2), @(413150, 'Stardew Valley', 9120, 4), @(1245620, 'ELDEN RING', 6480, 6), @(620, 'Portal 2', 1260, 9), @(105600, 'Terraria', 15300, 12),
        @(504230, 'Celeste', 1740, 20), @(264710, 'Subnautica', 2310, 31), @(548430, 'Deep Rock Galactic', 5530, 44), @(730, 'Counter-Strike 2', 31200, 60), @(1091500, 'Cyberpunk 2077', 5880, 75), @(292030, 'The Witcher 3: Wild Hunt', 7440, 90),
        @(252950, 'Rocket League', 8820, 120), @(753640, 'Outer Wilds', 1980, 150), @(427520, 'Factorio', 12840, 180), @(400, 'Portal', 540, 300), @(588650, 'Dead Cells', 3060, 210), @(268910, 'Cuphead', 1320, 250))
    # The sample videos are test pictures, which have no place on a photo.
    Remove-Item "$HOME\Videos\*" -Recurse -ErrorAction SilentlyContinue
    $now = [DateTimeOffset]::UtcNow; $apps = ''
    foreach ($g in $games) {
        New-Item -ItemType Directory -Force "$st\steamapps\common\$($g[0])" | Out-Null
        Set-Content "$st\steamapps\appmanifest_$($g[0]).acf" "`"AppState`"`n{`n`"appid`" `"$($g[0])`"`n`"name`" `"$($g[1])`"`n`"StateFlags`" `"4`"`n`"installdir`" `"$($g[0])`"`n`"SizeOnDisk`" `"$([long]$g[2] * 5000000)`"`n}"
        $apps += "`"$($g[0])`"`n{`n`"LastPlayed`" `"$($now.AddDays(-$g[3]).ToUnixTimeSeconds())`"`n`"Playtime`" `"$($g[2])`"`n}`n"
        New-Item -ItemType Directory -Force "$st\appcache\librarycache\$($g[0])\art" | Out-Null
        try { Invoke-WebRequest "https://cdn.cloudflare.steamstatic.com/steam/apps/$($g[0])/library_hero.jpg" -OutFile "$st\appcache\librarycache\$($g[0])\art\library_hero.jpg" } catch { "NO WIDE PICTURE $($g[1]) $_" }
    }
    Set-Content "$st\userdata\55\config\localconfig.vdf" "`"UserLocalConfigStore`"`n{`n`"Software`"`n{`n`"Valve`"`n{`n`"Steam`"`n{`n`"apps`"`n{`n$apps}`n}`n}`n}`n}"
    $c = "$p\instances\Sample\instance.cfg"; (Get-Content $c) -replace '^name=.*', 'name=Survival with friends' -replace '^lastLaunchTime=.*', "lastLaunchTime=$($now.AddDays(-100).ToUnixTimeMilliseconds())" | Set-Content $c
}

$data = Join-Path ([IO.Path]::GetTempPath()) ("sleekhub-ui-" + [guid]::NewGuid().ToString('N'))
$sw = [Diagnostics.Stopwatch]::StartNew(); $env:SLEEKHUB_SEE_OVERLAY = '1'
$proc = Start-Process (Resolve-Path $Exe) -ArgumentList '--data', $data, '--untranslated' -PassThru
$auto = [Windows.Automation.AutomationElement]; $scope = [Windows.Automation.TreeScope]
$win = $null
while (-not $win -and $sw.Elapsed.TotalSeconds -lt 60) {
    if ($proc.HasExited -and $name -eq 'update-loading') { 'The update was faster than the picture'; return }
    if ($proc.HasExited) { throw "SleekHub closed with code $($proc.ExitCode)" }
    $c = New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($auto::ProcessIdProperty, $proc.Id)), (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'SleekHub')))
    $win = $auto::RootElement.FindFirst($scope::Children, $c); if (-not $win) { Start-Sleep -Milliseconds 50 }
}
if (-not $win) { throw 'No window after 60 s' }
"FIRST START $([int]$sw.ElapsedMilliseconds) ms"
Start-Sleep 8
$proc.Refresh(); "FRESH MEMORY $([int]($proc.PrivateMemorySize64 / 1MB)) MB private, $([int]($proc.WorkingSet64 / 1MB)) MB working set"

$failed = @()
# -Last picks the front-most match, for a dialog button that shares its name with a window button. The window's own X is never meant: a dialog's Close can be greyed out for a moment.
function Click([string]$name, [int]$wait = 1500, [switch]$Last) {
    $e = $null
    # The pages about this PC are in a group of the sidebar that starts closed and stays open once it was used.
    if ($name -in 'PC Optimizer', 'Windows Debloater', 'Performance Monitor', 'Cleanup Center', 'Restore Center' -and -not ($win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, $name))) | Where-Object { -not $_.Current.IsOffscreen })) { Click 'This PC' 600 }
    for ($i = 0; $i -lt 20 -and -not $e; $i++) {
        $cond = if ($name.EndsWith('*')) { New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Button) } else { New-Object Windows.Automation.PropertyCondition($auto::NameProperty, $name) }
        $all = $win.FindAll($scope::Descendants, $cond) | Where-Object { $_.Current.Name -like $name }
        $e = $all | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled -and $_.Current.ControlType.ProgrammaticName -ne 'ControlType.Text' -and -not ($Last -and $_.Current.BoundingRectangle.Y -lt $win.Current.BoundingRectangle.Y + 34) } | Select-Object -First $(if ($Last) { 99 } else { 1 }) | Sort-Object { $_.Current.BoundingRectangle.Y } -Descending | Select-Object -First 1
        if (-not $e) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $e) { $script:failed += "click '$name'"; "NOT FOUND: $name"; return }
    $r = $e.Current.BoundingRectangle
    [void][Mouse]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)); Start-Sleep -Milliseconds 60
    [Mouse]::mouse_event(2, 0, 0, 0, 0); [Mouse]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds $wait
}
# Scrolls the page down.
function Down { $r = $win.Current.BoundingRectangle; [void][Mouse]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)); 1..3 | ForEach-Object { [Mouse]::mouse_event(0x800, 0, 0, 4294967176, 0); Start-Sleep -Milliseconds 80 }; Start-Sleep -Milliseconds 400 }
function Put([string]$box, [string]$text) { $e = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Edit))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -like $box } | Select-Object -Last 1; if (-not $e) { $script:failed += "box $box"; "NOT FOUND: box $box"; return }; $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 400 }
function Shot([string]$name) {
    if ($proc.HasExited) { "CLOSED with code $($proc.ExitCode)"; Get-Content "$data\logs\sleekhub.log" | Select-Object -Last 40 | Write-Host; throw "SleekHub closed before '$name'" }
    $r = $win.Current.BoundingRectangle; $w = [int]$r.Width; $h = [int]$r.Height
    if ($w -lt 1 -or $h -lt 1) { if ($name -eq 'update-loading') { 'The update was faster than the picture'; return }; throw "The window was gone before '$name'" }
    $b = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $b.Size); $g.Dispose()
    $b.Save((Join-Path (Resolve-Path $Out) "$name.png"))
    if ($Log) {
        $k = if ($name -in 'hunt', 'will-it-update', 'windows-debloater' -or $Part -eq 'photos') { 1 } else { [Math]::Min(1, 1000 / $w) }; $s = New-Object Drawing.Bitmap $b, ([int]($w * $k)), ([int]($h * $k)); $m = New-Object IO.MemoryStream
        $enc = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'; $q = New-Object Drawing.Imaging.EncoderParameters 1; $q.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality),  $(if ($Part -eq 'photos') { 95L } else { 72L })
        $s.Save($m, $enc, $q); $t = [Convert]::ToBase64String($m.ToArray())
        # The log sometimes swallows a line, so the good pictures are written twice, with a sum to tell which one is whole.
        foreach ($copy in $(if ($Part -eq 'photos') { "$name", "$name~2" } else { $name })) {
            "SUM $copy $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($m.ToArray())))"
            for ($i = 0; $i -lt $t.Length; $i += 4000) { "IMG $copy $($t.Substring($i, [Math]::Min(4000, $t.Length - $i)))" }
        }
    }
}

# Windows' own Open and Save windows take a moment longer on a busy machine, and text typed too early goes nowhere.
function WaitDialog {
    $t = [Diagnostics.Stopwatch]::StartNew(); $c = New-Object Windows.Automation.PropertyCondition($auto::ClassNameProperty, '#32770')
    while ($t.Elapsed.TotalSeconds -lt 30) {
        $d = $win.FindFirst($scope::Children, $c); if (-not $d) { $d = $auto::RootElement.FindFirst($scope::Children, $c) }
        if ($d) { "DIALOG '$($d.Current.Name)' after $($t.ElapsedMilliseconds) ms"; Start-Sleep 1; return }
        Start-Sleep -Milliseconds 100
    }
    $script:failed += 'no file window'; 'DIALOG missing'
}

# The whole screen, for what is not part of SleekHub's window.
function Full([string]$name) { $keep = $script:win; $script:win = $auto::RootElement; try { Shot $name } finally { $script:win = $keep } }

Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Db { [DllImport("winsqlite3.dll")] static extern int sqlite3_open(byte[] f, out IntPtr db); [DllImport("winsqlite3.dll")] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr a, IntPtr b, IntPtr c); [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
public static int Run(string file, string sql) { IntPtr db; int r = sqlite3_open(Encoding.UTF8.GetBytes(file + "\0"), out db); if (r == 0) r = sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); sqlite3_close(db); return r; } }
"@
if ($Part -eq 'photos') {
    function Use([string]$theme) {
        Click 'Settings' 1500; Click 'Make it yours' 2500; Click 'More themes' 9000
        $u = $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($auto::NameProperty, $theme)), (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Button)))))
        if ($u) { $u.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 12 } else { $script:failed += "theme $theme" }
    }
    # Off to the side, so nothing looks pointed at.
    function Away { $r = $win.Current.BoundingRectangle; [void][Mouse]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + 6)); Start-Sleep 1 }
    Start-Sleep 25; Away; Shot 'photo-home'; Click 'Choose the picture' 9000; Shot 'photo-pictures'; Click 'Cancel' 1000 -Last; Click 'Game Launcher' 2000; Click 'Big picture' 9000; Shot 'photo-big'; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 7; Shot 'photo-big-game'; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('e'); Start-Sleep 3; [Windows.Forms.SendKeys]::SendWait('{UP}'); Start-Sleep 5; Shot 'photo-big-library'; [Windows.Forms.SendKeys]::SendWait('{F11}'); Start-Sleep 2; Click 'Game Library' 6000; Away; Shot 'photo-library'; Click 'Hades' 5000; Away; Shot 'photo-game'
    Click 'Settings' 1500; Click 'Make it yours' 2500; Click 'More themes' 9000; Away; Shot 'photo-shop'
    foreach ($t in 'Northern lights', 'City at dusk', 'Deep water', 'Dunes', 'Paper hills', 'Morning mist', 'Cherry', 'Night ridge') {
        Use $t; $n = $t.ToLower().Replace(' ', '-'); Click 'Home' 3000; Away; Shot "photo-$n-home"; Click 'Game Library' 3000; Away; Shot "photo-$n-library"
    }
    Get-Content "$data\logs\sleekhub.log" | Select-String 'ERROR|WARN' | Select-Object -First 10
    Stop-Process -Id $proc.Id; if ($failed) { throw "Failed: $($failed -join ', ')" }; exit 0
}
Shot 'home'
if ($Part -eq 'update') {
    # The exe given here says it is an old version. The newer one comes from a release page on this machine: the real one would count every check as a download.
    if (-not $env:CI) { throw 'This part changes the hosts file and is only for a machine of the CI.' }
    $keys = "$env:RUNNER_TEMP\own-release"; New-Item -ItemType Directory -Force $keys | Out-Null
    & "$env:ProgramFiles\Git\usr\bin\openssl.exe" req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=SleekHub test' -addext 'subjectAltName=DNS:github.com,DNS:api.github.com' -keyout "$keys\key.pem" -out "$keys\cert.pem" 2>$null
    Import-Certificate "$keys\cert.pem" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
    Add-Content "$env:WINDIR\System32\drivers\etc\hosts" "`n127.0.0.1 github.com`n127.0.0.1 api.github.com`n127.0.0.1 release-assets.githubusercontent.com`n127.0.0.1 objects.githubusercontent.com"
    Clear-DnsClientCache
    $own = Start-Process python -ArgumentList "`"$PSScriptRoot\own-release.py`"", "`"$(Resolve-Path newer/SleekHub.exe)`"", '99.0.0', "`"$keys`"" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$keys\log.txt" -RedirectStandardError "$keys\error.txt"; for ($i = 0; $i -lt 60 -and -not (Get-NetTCPConnection -LocalPort 443 -State Listen -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }; Start-Sleep 1
    foreach ($h in 'github.com', 'api.github.com', 'release-assets.githubusercontent.com') { if ("$((Resolve-DnsName $h -Type A).IPAddress)" -ne '127.0.0.1') { throw "$h is still the real one, so nothing is tried." } }
    if ((Invoke-RestMethod 'https://api.github.com/releases/latest').tag_name -ne 'v99.0.0') { Get-Content "$keys\error.txt"; throw 'The release page of this machine does not answer.' }
    # Started again: the check at the start may have found the real release and still hold its connection open.
    $path = $proc.MainModule.FileName; Stop-Process -Id $proc.Id; $proc.WaitForExit(); $proc = Start-Process $path -ArgumentList '--data', $data, '--untranslated' -PassThru
    for ($i = 0; $i -lt 150 -and -not $proc.HasExited -and $proc.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 200; $proc.Refresh() }; Start-Sleep 6; $proc.Refresh(); $win = $auto::FromHandle($proc.MainWindowHandle)
    $was = (Get-Item $path).VersionInfo.ProductVersion
    Click 'Settings' 1500; Click 'Updates and data' 1000; Click 'Check now' 5000; Shot 'update-found'; Click 'Update' 1500; Shot 'update-ask'; 
    Click 'Update' 1500 -Last; if ($proc.HasExited) { 'The update was quicker than this picture' } else { Shot 'update-loading' }
    if (-not $proc.WaitForExit(120000)) { Shot 'update-stuck'; $failed += 'the old version did not close'; Stop-Process -Id $proc.Id } else { "OLD CLOSED with code $($proc.ExitCode)" }
    for ($i = 0; $i -lt 40 -and -not (Get-Process SleekHub -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }); $i++) { Start-Sleep 1 }
    Start-Sleep 6; "WAITED $i s"
    $now = Get-Process SleekHub -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }
    "UPDATED from $was to $((Get-Item $path).VersionInfo.ProductVersion), running: $($now.Count), files: $((Get-ChildItem (Split-Path $path) -Name) -join ' | ')"
    Stop-Process -Id $own.Id; Get-Content "$keys\log.txt"
    if (-not (Select-String -Path "$keys\log.txt" -Pattern 'SleekHub.zip' -Quiet)) { $failed += 'the update did not come from this machine' }
    if ((Get-Item $path).VersionInfo.ProductVersion -eq $was) { $failed += 'the program was not replaced' }
    if (-not $now) { $failed += 'the new version is not running' } else { $now | Stop-Process }
    Get-Content "$data\logs\sleekhub.log" | Select-Object -Last 30
    if ($failed) { throw "Failed: $($failed -join ', ')" }
    exit 0
}
if ($Part -in 'all', 'pages') {
foreach ($p in 'Game Library', 'Game Launcher', 'Tools', 'PC Optimizer', 'Windows Debloater', 'Performance Monitor', 'Cleanup Center', 'Restore Center', 'Settings') { Click $p $(if ($p -match 'Debloater|Monitor|Optimizer') { 9000 } else { 3000 }); Shot ($p -replace ' ', '-').ToLower() }
Click 'Tools' 1500; Put 'Search' 'mod'; Start-Sleep 1; Shot 'tools-search'; Put 'Search' ''
Click 'Collapse or expand*' 800; Shot 'sidebar-small'; Click 'Collapse or expand*' 800
Click 'Game Library' 1500; Click 'Team Fortress 2' 2500; Shot 'game-page'
Click 'Game Launcher'; Click 'Fabric Sample' 2500; Click 'Get mods' 6000; Shot 'get-mods'; Click 'Logs' 2000; Shot 'logs'
Click 'Screenshots' 2500; Shot 'screenshots'
Click 'Mods' 2000; if (-not $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Mod sets')))) { 'The click on Mods was lost'; Click 'Mods' 2500 }; Click 'Mod sets' 1000; [Windows.Forms.SendKeys]::SendWait('All on{ENTER}'); Start-Sleep 1; Shot 'mod-sets'; Click 'Close' 1000 -Last
Click 'Find problems' 2000; Shot 'mod-problems'; Click 'Find it' 5000; Shot 'find-missing'
Click 'Mods' 2000; Shot 'mods'; Click 'Add what is missing' 6000; Shot 'missing-ask'; Click 'Install*' 9000; Shot 'missing-done'
"MISSING $((Get-ChildItem "$env:APPDATA\PrismLauncher\instances\Sample\minecraft\mods" -File -Name) -join ' | ')"
$mods = "$env:APPDATA\PrismLauncher\instances\Sample\minecraft\mods"; $before = (Get-ChildItem $mods -File -Name | Sort-Object) -join ' | '
Click 'Find the bad mod' 1500; Shot 'hunt-ask'; Click 'Start' 3000 -Last; Shot 'hunt'; "HUNT 1 $((Get-ChildItem $mods -File -Name) -join ' | ')"
Click 'It works' 2500; Shot 'hunt-next'; "HUNT 2 $((Get-ChildItem $mods -File -Name) -join ' | ')"; Click $(if ($win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Turn it back on')))) { 'Turn it back on' } else { 'Stop and put all mods back' }) 2500
$after = (Get-ChildItem $mods -File -Name | Sort-Object) -join ' | '; if ($after -ne $before) { $failed += 'mods not put back'; "BEFORE $before AFTER $after" } else { 'HUNT all put back' }
Click 'Will it update?' 9000; Shot 'will-it-update'; Click 'Make a*' 1500; Shot 'make-copy-ask'; Click 'Make it' 12000 -Last; Shot 'copy-made'
"COPY $((Get-ChildItem "$env:APPDATA\PrismLauncher\instances\Fabric Sample *\minecraft\mods" -File -Name) -join ' | ')"
Click 'Game Launcher' 1500; Click 'Fabric Sample' 2500; Click 'Mods' 2500
$pack = Join-Path ([IO.Path]::GetTempPath()) "ui-$([guid]::NewGuid().ToString('N')).mrpack"
Click 'Share' 1500; Shot 'share'; Click 'Save the file' 3000; [Windows.Forms.SendKeys]::SendWait("$pack{ENTER}"); Start-Sleep 6; Shot 'shared'; Click 'Close' 1000 -Last
if (Test-Path $pack) { Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [IO.Compression.ZipFile]::OpenRead($pack); "SHARED $($z.Entries.FullName -join ' | ')"; $z.Dispose() } else { $failed += 'shared pack' }
Click 'About Mod Menu' 7000; Shot 'mod-page'; Click 'What changed' 2500; Shot 'mod-changes'; Click 'Back' 2500; Click 'Packs' 1500; Shot 'packs'
Click 'Worlds and servers' 6000; Shot 'servers'; Click 'Backups' 1000; Click 'Back up now' 3000; Click 'Restore as new world' 3000; Shot 'backups'; Click 'Close' 1000 -Last
"SAVES $((Get-ChildItem "$env:APPDATA\PrismLauncher\instances\Sample\minecraft\saves" -Name) -join ' | ')"
Click 'Game Launcher' 1500; Click 'Free games' 7000; Shot 'free-games'; Click 'Back' 1500; Click 'Big picture' 700; Shot 'big-opens'; Start-Sleep 4; Shot 'big'; [Windows.Forms.SendKeys]::SendWait('{RIGHT}'); Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 3; Shot 'big-game'; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('e'); Start-Sleep 3; Shot 'big-library'; [Windows.Forms.SendKeys]::SendWait('ee'); Start-Sleep 3; Shot 'big-clips'; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; Shot 'big-menu'; [Windows.Forms.SendKeys]::SendWait('{F11}'); Start-Sleep 2; Shot 'big-left'
Click 'Game Library' 1500; Click 'Playtime' 1500; Shot 'playtime'; Click 'Game Library' 1500; Click 'Pick for me' 1500; Shot 'pick'; Click 'Cancel' 1000 -Last
Click 'Game Launcher' 1500; Click 'Mod updates' 9000; Shot 'mod-updates'; Click 'Update everything' 1000; Shot 'mod-updates-ask'; Click 'Update' 9000 -Last; Shot 'mod-updates-done'
"MODS $((Get-ChildItem "$env:APPDATA\PrismLauncher\instances\Sample\minecraft\mods" -File -Name) -join ' | ')"
Click 'Game Launcher' 1500; Click 'New modpack' 6000; [Windows.Forms.SendKeys]::SendWait('CI pack'); Start-Sleep 1; Shot 'new-pack'; Click 'Create' 8000; Shot 'new-pack-made'
Click 'Search by name' 500; [Windows.Forms.SendKeys]::SendWait('mod menu'); Start-Sleep 5; Shot 'new-pack-search'; Click 'Install' 5000; Shot 'new-pack-needs'; Click 'Install*' 9000; Click 'Mods' 3000; Shot 'new-pack-mods'
"NEW PACK $((Get-ChildItem "$env:APPDATA\PrismLauncher\instances\CI pack\minecraft\mods" -File -Name) -join ' | ')"
foreach ($i in 'Sample', 'CI pack') { if (-not (Test-Path "$env:APPDATA\PrismLauncher\instances\$i\minecraft\mods\sleek-host-*.jar")) { $failed += "no Sleek Host in $i" } }
Click 'Copy to another instance' 3000; Shot 'copy-to'; Click 'Copy' 3000; Shot 'copied'; Click 'Close' 1000 -Last
Click 'Game Library' 1500; Click 'Team Fortress 2' 2000; Click 'News' 5000; Shot 'news'; Click 'Saves' 2000; Click 'Use' 1000; Click 'Back up now' 2500; Shot 'saves'; Click 'Restore' 1000; Click 'Restore' 3000; Shot 'saves-restored'
"SAVED GAME $((Get-ChildItem "$HOME\Saved Games" -Recurse -File -Name) -join ' | ')"
Click 'Cleanup Center' 1500; Click 'Games' 2500; Shot 'games-size'; Click 'Duplicates' 1000; Click 'Drive or folder' 500; [Windows.Forms.SendKeys]::SendWait('{END}{ENTER}'); Start-Sleep 1; Click 'Find duplicates' 9000; Click 'Tick all but the oldest' 1000; Shot 'duplicates'
Click 'Move 1 file to the Recycle Bin (2.9 MB)' 1000; Shot 'duplicates-ask'; Click 'Move to Recycle Bin' 3000 -Last; Shot 'duplicates-done'
"VIDEOS $((Get-ChildItem "$HOME\Videos" -Recurse -File -Name) -join ' | ')"
$bak = Join-Path ([IO.Path]::GetTempPath()) "ui-$([guid]::NewGuid().ToString('N')).sleekhub"
Click 'Settings' 1500; Click 'Updates and data' 1000; Click 'Save a backup' 100; WaitDialog; [Windows.Forms.SendKeys]::SendWait("$bak{ENTER}"); Start-Sleep 3; Shot 'backup-saved'
"BACKUP $(if (Test-Path $bak) { (Get-Item $bak).Length } else { $failed += 'backup file'; 'missing' })"
Click 'Restore' 100; WaitDialog; [Windows.Forms.SendKeys]::SendWait("$bak{ENTER}"); Start-Sleep 3; Shot 'restore-ask'; Click 'Replace' 3000 -Last; Shot 'restored'
Click 'General' 1000; Click 'Search shortcut' 500; [Windows.Forms.SendKeys]::SendWait('^%j'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('^%j'); Start-Sleep 1; Shot 'shortcut'; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
[Windows.Forms.SendKeys]::SendWait('^k'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('clean'); Start-Sleep 1; Shot 'search'; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2; Shot 'search-went'
Click 'Home' 2000; Click 'Choose the picture' 5000; Shot 'banner-pictures'; Click 'Cancel' 1000 -Last
Click 'Settings' 1500; Click 'Notifications' 1000; Shot 'quiet-hours'
Click 'Home' 2000; Click 'Quick Optimize' 12000; Shot 'quick-optimize'

}
# The Tools page
# A card can be below the edge of the window, where a mouse cannot reach it, so it is pressed the way a screen reader does.
function Tool([string]$name, [int]$wait = 2500) {
    Click 'Tools' 1200
    $e = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, $name))) | Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' } | Select-Object -First 1
    if (-not $e) { $script:failed += "tool '$name'"; "NOT FOUND: tool $name"; return }
    $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds $wait
}
if ($Part -in 'all', 'new') {
Tool 'Screenshots' 3000; Shot 'pictures'; Tool 'Play limits' 1500; Click 'Set a limit for all games' 1000; Shot 'play-limits'
Tool 'Series' 2000; Shot 'series'; Click 'Find' 800; Click 'Find a series' 500; [Windows.Forms.SendKeys]::SendWait('stranger things{ENTER}'); Start-Sleep 5; Shot 'series-find'
Click 'Stranger Things' 4000; Shot 'series-show'; Click 'Start watching' 2000; Shot 'series-started'; Tool 'Series' 1500; Shot 'series-continue'
Tool 'Drive health' 6000; Shot 'drive-health'
Tool 'What changed?' 4000; Shot 'changed'; Click 'Keep an eye on changes' 9000; Shot 'changed-on'
Tool 'Test your gear' 1500; Click 'Keyboard test' 500; [Windows.Forms.SendKeys]::SendWait('w'); Start-Sleep 1; Shot 'gear'; [Windows.Forms.SendKeys]::SendWait('{ESC}{ESC}'); Click 'Mouse' 800; Click 'Mouse test' 800; Shot 'gear-mouse'; Click 'Controller' 1000; Shot 'gear-controller'
Tool 'Screen check' 2500; Shot 'screens'
Tool 'Game news' 5000; Shot 'game-news'; Tool 'Key conflicts' 3000; Shot 'key-conflicts'; Tool 'What mod updates change' 7000; Shot 'mod-news'
Tool 'Play together' 2500; Shot 'play-together'; Tool 'Match a friend' 2500; Shot 'match'
Tool 'Counter-Strike' 2500; Shot 'cs'; Click 'Save this crosshair' 1500; Shot 'cs-saved'; Click 'Practice' 1000; Shot 'cs-practice'; Click 'Demos' 1000; Shot 'cs-demos'; Click 'Launch options' 1000; Shot 'cs-launch'
# The Anime page is only there for someone who wants it.
if ($win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Anime')))) { $failed += 'Anime shown without being asked for' }
Click 'Settings' 1500; Click 'General' 800; Down; Click 'Anime page' 1200; Shot 'anime-turned-on'
Click 'Anime' 2500; Click 'Discover' 9000; Shot 'anime-discover'; Click 'Netflix' 2500; Shot 'anime-netflix'; Click 'All' 1500
Click 'Find an anime' 500; [Windows.Forms.SendKeys]::SendWait('frieren{ENTER}'); Start-Sleep 6; Shot 'anime-search'; Click 'Frieren*' 3000; Shot 'anime-show'; Click 'Start watching' 2000; Shot 'anime-started'
Click 'Anime' 2000; Click 'Continue' 1500; Shot 'anime-continue'; Click 'Airing' 1500; Shot 'anime-airing'
Tool 'Turn off later' 2000; Shot 'turn-off'; Click 'Start' 1500; Shot 'turn-off-on'; Click 'Do not turn off' 1500
Tool 'Mouse sensitivity' 1500; Shot 'sensitivity'
Tool 'Minecraft calculator' 1500; Click 'Nether to Overworld' 500; Click 'X' 300; [Windows.Forms.SendKeys]::SendWait('^a-125'); Start-Sleep 1; Shot 'calculator'
Tool 'Teams and tournaments' 1500; Click 'Players' 400; [Windows.Forms.SendKeys]::SendWait('Ana{ENTER}Ben{ENTER}Cem{ENTER}Dee{ENTER}Eva'); Start-Sleep 1; Click 'Make teams' 800; Shot 'teams'; Click 'Make a tournament' 800; Shot 'bracket'
Tool 'Reaction test' 1200; Click 'Reaction field' 300; Shot 'reaction-wait'; Click 'Reaction field' 300; Shot 'reaction-early'
Click 'Settings' 1500; Down; Click 'Anime page' 1500; Shot 'anime-turned-off'
if ($win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Discover')))) { $failed += 'Anime still there' }
}
function File([string]$path) { Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait("$path{ENTER}"); Start-Sleep 3 }
if ($Part -in 'all', 'more') {
$inst = "$env:APPDATA\PrismLauncher\instances"; New-Item -ItemType Directory -Force C:\check | Out-Null # typed into dialogs, and a ~ in a path would count as Enter
# Two months of play, written the way SleekHub writes it.
$sql = 0..45 | Where-Object { $_ % 3 } | ForEach-Object { "INSERT INTO sessions(game_id, start_utc, seconds) SELECT id, '$([DateTime]::UtcNow.AddDays(-$_).AddHours(-3).ToString('o'))', $(1500 + 700 * ($_ % 7)) FROM games ORDER BY id LIMIT 1 OFFSET $($_ % 2);" }
"SESSIONS $([Db]::Run("$data\sleekhub.db", ($sql -join "`n")))"
# What Windows writes when a program crashes.
try {
    $hl = "$env:LOCALAPPDATA\SampleSteam\steamapps\common\Team Fortress 2\hl2.exe"; Copy-Item "$env:WINDIR\System32\PING.EXE" $hl
    [Diagnostics.EventLog]::WriteEvent('Application Error', (New-Object Diagnostics.EventInstance 1000, 100, 'Error'), @('hl2.exe', '1.0.0.0', '65f00000', 'nvwgf2umx.dll', '31.0.15.0', '65f00001', 'c0000005', '000000000001', '1a2b', '01db000000000000', $hl, 'C:\Windows\System32\nvwgf2umx.dll', 'id', '', ''))
} catch { "No crash event: $_" }
New-Item -ItemType Directory -Force "$inst\Sample\minecraft\crash-reports" | Out-Null
Set-Content "$inst\Sample\minecraft\crash-reports\crash-2026-12-30_20.00.00-client.txt" "---- Minecraft Crash Report ----`n// Oops.`n`nTime: 2026-12-30 20:00:00`nDescription: Initializing game`n`njava.lang.OutOfMemoryError: Java heap space`n`tat net.minecraft.client.main.Main.main(Main.java:1)"

Tool 'What to play tonight' 2000; Shot 'tonight'; Click 'Not today' 1000; Click 'Two hours' 1000; Shot 'tonight-other'
Tool 'Your month' 2500; Shot 'month'; $pic = "C:\check\month.png"; Click 'Save as a picture' 500; File $pic; if (Test-Path $pic) { "MONTH PICTURE $((Get-Item $pic).Length)" } else { $failed += 'month picture' }
Tool 'Why did it crash?' 5000; Shot 'crashes'
Tool 'Achievements' 3000; Shot 'achievements'; Click 'Team Fortress 2' 2000; Shot 'achievements-game'; Click 'Reached' 1000; Shot 'achievements-reached'
Tool 'Soundboard' 2000; Shot 'soundboard-empty'; Click 'Add sounds' 500; File "$env:WINDIR\Media\tada.wav"; Shot 'soundboard'; Click 'tada' 700; Shot 'soundboard-plays'
Click 'Keys' 400; [Windows.Forms.SendKeys]::SendWait('^%k'); Start-Sleep 1; Shot 'soundboard-keys'
# Clips by game
$v = "$HOME\Videos"; Copy-Item "$PSScriptRoot\..\tests\samples\clip.mp4" "$v\Team Fortress 2 2026-12-01 20-15-00.mp4"
Tool 'Clips' 4000; Click 'Biggest' 1000; Shot 'clips-biggest'; Click 'Sort into folders' 1500; Shot 'clips-sort-ask'; Click 'Move them' 2000 -Last; Shot 'clips-sorted'
if (-not (Test-Path "$v\Team Fortress 2\Team Fortress 2 2026-12-01 20-15-00.mp4")) { $failed += 'clip was not sorted' }
Click 'Undo' 2500; if (-not (Test-Path "$v\Team Fortress 2 2026-12-01 20-15-00.mp4")) { $failed += 'sorting was not undone' } else { 'CLIPS sorted and undone' }
# Mod list as a picture, and updates tried on a copy
Click 'Game Launcher' 1500; Click 'Fabric Sample' 3000; Shot 'pack-crashed'; Click 'Mods' 2500; $pic = "C:\check\mods.png"; Click 'List as a picture' 500; File $pic; if (Test-Path $pic) { "MOD PICTURE $((Get-Item $pic).Length)" } else { $failed += 'mod picture' }
Click 'Check for updates' 8000; Click 'Try them first' 1500; Shot 'try-ask'; $mine = (Get-ChildItem "$inst\Sample\minecraft\mods" -File -Name) -join ' | '
Click 'Try the updates' 9000 -Last; Get-Process prismlauncher, cmd -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*PrismLauncher*' } | Stop-Process; Start-Sleep 1; Shot 'try-starting'
$copy = Get-ChildItem $inst -Directory | Where-Object { Test-Path "$($_.FullName)\sleekhub-test-copy.txt" } | Select-Object -First 1
if (-not $copy) { $failed += 'no test copy' } else {
    "TEST COPY $($copy.Name): $((Get-ChildItem "$($copy.FullName)\minecraft\mods" -File -Name) -join ' | ')"
    if ((Get-ChildItem "$inst\Sample\minecraft\mods" -File -Name) -join ' | ' -ne $mine) { $failed += 'the trial changed the real pack' }
    New-Item -ItemType Directory -Force "$($copy.FullName)\minecraft\logs" | Out-Null; Set-Content "$($copy.FullName)\minecraft\logs\latest.log" "[12:00:00] [Render thread/INFO]: Sound engine started"; Start-Sleep 4; Shot 'try-works'
    Click 'Update my modpack' 9000 -Last; Shot 'try-done'; Click 'Done' 1500 -Last
    if (Test-Path $copy.FullName) { $failed += 'test copy left behind' }
    "UPDATED PACK $((Get-ChildItem "$inst\Sample\minecraft\mods" -File -Name) -join ' | ')"
    if ((Get-ChildItem "$inst\Sample\minecraft\mods" -File -Name) -join ' | ' -eq $mine) { $failed += 'the pack was not updated' }
}
# Moving a game that has no launcher
New-Item -ItemType Directory -Force 'C:\Rally\data' | Out-Null; Copy-Item "$env:WINDIR\System32\PING.EXE" 'C:\Rally\rally.exe'; Set-Content 'C:\Rally\data\track.txt' 'one'
Click 'Game Library' 1500; Click 'Add game' 1500; $boxes = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Edit))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled }
$boxes[-5].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Rally\rally.exe'); $boxes[-3].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Rally'); Start-Sleep 1; Shot 'add-game'; Click 'Add game' 2000 -Last
Click 'Rally' 2500; Shot 'rally'; Click 'Move' 1500; Shot 'move-ask'
if ((Get-PSDrive D -ErrorAction SilentlyContinue)) {
    Click 'Move it' 5000 -Last; Shot 'move-test'; "MOVED $((Get-ChildItem 'D:\Games\Rally' -Recurse -File -Name -ErrorAction SilentlyContinue) -join ' | ')"
    if (-not (Test-Path 'C:\Rally\rally.exe')) { $failed += 'the old folder went too early' }
    Click 'It works' 4000 -Last; Shot 'move-done'; if ((Test-Path 'C:\Rally') -or -not (Test-Path 'D:\Games\Rally\data\track.txt')) { $failed += 'moving the game' }
} else { Click 'Close' 1000 -Last }
# Themes. The picture is as hard as it gets: white, bright and busy.
$photo = "C:\check\photo.jpg"; $b = New-Object Drawing.Bitmap 1920, 1080; $g = [Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::White)
$rnd = New-Object Random 3; 1..90 | ForEach-Object { $c = [Drawing.Color]::FromArgb(150 + $rnd.Next(100), $rnd.Next(120), 200 + $rnd.Next(55)); $s = 60 + $rnd.Next(320); $g.FillEllipse((New-Object Drawing.SolidBrush $c), $rnd.Next(1920) - 100, $rnd.Next(1080) - 100, $s, $s) }; $g.Dispose(); $b.Save($photo, [Drawing.Imaging.ImageFormat]::Jpeg)
Click 'Settings' 1500; Click 'Make it yours' 2500; Shot 'themes'; Click 'Violet' 1200; Shot 'themes-violet'; Click 'My own picture' 500; File $photo; Start-Sleep 1; Shot 'themes-picture'
Click 'Take its colours' 2000; Down; Shot 'themes-below'; Click 'Home' 2500; Shot 'home-picture'; Click 'Game Library' 2000; Shot 'library-picture'; Click 'Performance Monitor' 5000; Shot 'monitor-picture'
[Windows.Forms.SendKeys]::SendWait('^k'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('theme'); Start-Sleep 1; Shot 'search-picture'; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2
$theme = "C:\check\mine.sleektheme"; Click 'Save this theme' 500; File $theme; if (Test-Path $theme) { "THEME $((Get-Item $theme).Length)" } else { $failed += 'theme file' }
Click 'Light' 2500; Shot 'themes-light'; Click 'Home' 2000; Shot 'home-light-picture'
Click 'Settings' 1500; Click 'Make it yours' 2000; Click 'Plain look' 1000; Click 'Go back' 1500 -Last; Shot 'themes-plain'; Click 'Open a theme' 500; File $theme; Shot 'themes-opened'
}
if ($Part -in 'all', 'plans') {
$inst = "$env:APPDATA\PrismLauncher\instances"; $mc = "$inst\Sample\minecraft"; New-Item -ItemType Directory -Force C:\check | Out-Null
$sql = 0..45 | Where-Object { $_ % 3 } | ForEach-Object { "INSERT INTO sessions(game_id, start_utc, seconds) SELECT id, '$([DateTime]::UtcNow.AddDays(-$_).AddHours(-3).ToString('o'))', $(1500 + 700 * ($_ % 7)) FROM games ORDER BY id LIMIT 1 OFFSET $($_ % 2);" }
"SESSIONS $([Db]::Run("$data\sleekhub.db", ($sql -join "`n")))"
# A game whose program needs a file that is not there.
New-Item -ItemType Directory -Force 'C:\Broken' | Out-Null
$b = [IO.File]::ReadAllBytes("$env:WINDIR\System32\PING.EXE"); $t = [Text.Encoding]::GetEncoding(28591).GetString($b); $k = $t.IndexOf('IPHLPAPI.DLL', [StringComparison]::OrdinalIgnoreCase); "IMPORT AT $k"; [Text.Encoding]::ASCII.GetBytes('physx_99.dll').CopyTo($b, $k); [IO.File]::WriteAllBytes('C:\Broken\broken.exe', $b)
Click 'Game Library' 1500; Click 'Add game' 1500; $boxes = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Edit))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled }
$boxes[-5].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Broken\broken.exe'); $boxes[-3].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Broken Game'); Start-Sleep 1; Click 'Add game' 2000 -Last
Click 'Broken Game' 2500; Click "Why won't it start?" 5000; Shot 'start-check'
# Notes
Click 'Game Library' 1500; Click 'Fabric Sample' 2500; Click 'Notes' 1500; Click 'What do you still want to do?' 400; [Windows.Forms.SendKeys]::SendWait('Find an elytra{ENTER}Finish the storage room{ENTER}'); Start-Sleep 1
Click 'Name of the place' 400; [Windows.Forms.SendKeys]::SendWait('Village with the good trades'); Click 'Where it is, such as 120 64 -300' 400; [Windows.Forms.SendKeys]::SendWait('1240 71 -880{ENTER}'); Start-Sleep 1
Click 'Add a note' 1000; Click 'Note' 400; [Windows.Forms.SendKeys]::SendWait('Iron farm: three villagers, one zombie, beds in reach.'); Shot 'notes'; Click 'Overview' 1500; Shot 'notes-left'
# Sessions
Tool 'Game sessions' 1500; Shot 'sessions-empty'; Click 'Make a session' 1500; Click 'Name' 400; [Windows.Forms.SendKeys]::SendWait('Friday night'); Click 'Add a program' 500; File "$env:WINDIR\System32\charmap.exe"; Click 'Close it afterwards' 500; Click 'A web address' 400; [Windows.Forms.SendKeys]::SendWait('discord.com/app{ENTER}'); Start-Sleep 1; Shot 'session-edit'; Click 'Take it out' 500 -Last; Click 'Save' 1500; Shot 'sessions'
Click 'Start' 3500; Shot 'session-on'; if (-not (Get-Process charmap -ErrorAction SilentlyContinue)) { $failed += 'the session opened nothing' }
Click 'End it now' 4000; Shot 'session-off'; if (Get-Process charmap -ErrorAction SilentlyContinue) { $failed += 'the session did not close its program' } else { 'SESSION opened and closed' }
Tool 'App volume' 3000; Shot 'volumes'
# Plans
Tool 'Backlog planner' 1500; Shot 'planner-empty'; Click 'Add a game to the plan' 500; [Windows.Forms.SendKeys]::SendWait('{DOWN}{ENTER}'); Start-Sleep 2; Shot 'planner'; Click 'Hours to finish' 400; [Windows.Forms.SendKeys]::SendWait('^a40{TAB}'); Start-Sleep 1; Shot 'planner-hours'
Tool 'Storage advisor' 5000; Shot 'space'
# A friend's month
Tool 'Friend challenge' 2500; Click 'Your name' 400; [Windows.Forms.SendKeys]::SendWait('Ana{TAB}'); Start-Sleep 1; Shot 'challenge-alone'; Click 'Save my month' 500; File 'C:\check\ana.sleekmonth'
if (Test-Path 'C:\check\ana.sleekmonth') { "MONTH $(Get-Content 'C:\check\ana.sleekmonth')"; (Get-Content 'C:\check\ana.sleekmonth' -Raw) -replace 'Ana', 'Ben' -replace '"Minutes": ?\d+', '"Minutes":2140' | Set-Content 'C:\check\ben.sleekmonth'; Click "Open a friend's month" 500; File 'C:\check\ben.sleekmonth'; Shot 'challenge' } else { $failed += 'month file' }
# Minecraft
Tool 'Modpack health' 9000; Shot 'pack-health'; Down; Shot 'pack-health-below'
Tool 'Mod safety' 9000; Shot 'mod-safety'; Down; Shot 'mod-safety-below'
# The same settings in two modpacks, and back
$dir = "$inst\Second\minecraft"; New-Item -ItemType Directory -Force $dir | Out-Null
"[General]`nInstanceType=OneSix`nname=Second Sample" | Set-Content "$inst\Second\instance.cfg"; Copy-Item "$inst\Sample\mmc-pack.json" "$inst\Second\"
Click 'Game Library' 1500; Click 'Scan now' 5000
"version:3955`nfov:0.5`nsoundCategory_master:0.4`nkey_key.jump:key.keyboard.space" | Set-Content "$mc\options.txt"; "version:3955`nfov:0.0`nsoundCategory_master:1.0`nkey_key.jump:key.keyboard.j" | Set-Content "$dir\options.txt"
Tool 'Same settings everywhere' 2500; Shot 'same-settings'; Down; Shot 'same-settings-below'; Click 'Use them here' 1500; Shot 'same-settings-ask'; Click 'Change them' 3000 -Last; Shot 'same-settings-done'
$a = Get-Content "$mc\options.txt" -Raw; $b = Get-Content "$dir\options.txt" -Raw; if (($a -match 'fov:0.5') -ne ($b -match 'fov:0.5')) { $failed += 'the settings are not the same' } else { "SAME SETTINGS Second" }
Click 'Put back' 2000; if (-not ((Get-Content "$mc\options.txt" -Raw) -match 'fov:0.5' -and (Get-Content "$dir\options.txt" -Raw) -match 'fov:0.0')) { $failed += 'the old settings did not come back' }
# Only the list: nothing is installed here
Tool 'Update your apps' 45000; Shot 'app-updates'; Down; Shot 'app-updates-below'
# Saves in a folder that another program keeps online
New-Item -ItemType Directory -Force C:\check\cloud | Out-Null; Tool 'Saves in the cloud' 2500; Shot 'cloud'; Click 'Choose a folder' 500; File 'C:\check\cloud'; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2; Shot 'cloud-on'; if (-not $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Stop copying')))) { $failed += 'the cloud folder was not taken' }
Tool 'World time machine' 2500; Shot 'world-time-empty'; Click 'Back up now' 5000; Shot 'world-time'; Click 'Bring this one back' 1500; Shot 'world-time-ask'; Click 'Bring it back' 4000 -Last; Shot 'world-time-back'
"SAVES $((Get-ChildItem "$mc\saves" -Name) -join ' | ')"; if (@(Get-ChildItem "$mc\saves" -Directory).Count -lt 2) { $failed += 'the old world did not come back' }
Tool 'Shared modpack' 2000; Shot 'shared-pack'; Click 'Choose where to keep the list' 500; File 'C:\check\pack.json'; Shot 'shared-pack-on'; if (-not (Test-Path 'C:\check\pack.json*')) { $failed += 'shared list' } else { "SHARED LIST $((Get-Item 'C:\check\pack.json*').Length)" }
# Themes from the website
Click 'Settings' 1500; Click 'General' 800; Click 'Make it yours' 2500; Click 'By time of day' 1500; Shot 'theme-clock'; Click 'Dark' 1000; Click 'More themes' 6000; Shot 'theme-shop'
$use = $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'Northern lights')), (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Button)))))
if ($use) { $use.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 6; Shot 'theme-shop-used'; Click 'Home' 2000; Shot 'home-lights' } else { $failed += 'themes from the website' }
# A new PC: everything into one file, and back again here
Tool 'Move to a new PC' 5000; Shot 'new-pc'; Click 'Make the file' 500; File 'C:\check\move.sleekmove'; Start-Sleep 6; Shot 'new-pc-made'
if (Test-Path 'C:\check\move.sleekmove') {
    "MOVE FILE $((Get-Item 'C:\check\move.sleekmove').Length)"; Click 'This is the new PC' 800; Click 'Open the file' 500; File 'C:\check\move.sleekmove'; Shot 'new-pc-open'
    Click 'Take it over' 1500; Shot 'new-pc-ask'; Click 'Take it over' 9000 -Last; Shot 'new-pc-library'
    Click 'Add the ticked ones' 6000; Shot 'new-pc-packs'; "INSTANCES $((Get-ChildItem $inst -Directory -Name) -join ' | ')"
} else { $failed += 'the file for the new PC' }
}
if ($Part -in 'all', 'languages') {
# Buttons are found by where they stand in English, since their names change with the language.
function Middle([string]$name) { $e = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, $name))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.ControlType.ProgrammaticName -ne 'ControlType.Text' } | Select-Object -First 1; if (-not $e) { throw "No $name" }; $r = $e.Current.BoundingRectangle; , @([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) }
function At($p, [int]$wait = 1500) { [void][Mouse]::SetCursorPos($p[0], $p[1]); Start-Sleep -Milliseconds 60; [Mouse]::mouse_event(2, 0, 0, 0, 0); [Mouse]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds $wait }
Click 'Settings' 2000
Click 'This PC' 800
$at = @{}; foreach ($n in 'Home', 'Game Library', 'Tools', 'PC Optimizer', 'Settings', 'Language') { $at[$n] = Middle $n }
$codes = 'windows', 'en', 'pt', 'es', 'ru', 'fr', 'de', 'it', 'pl', 'tr', 'uk', 'nl', 'id', 'zh', 'ja', 'ko'
foreach ($c in $codes[2..15]) {
    At $at['Settings'] 1200; At $at['Language'] 500; [Windows.Forms.SendKeys]::SendWait("{HOME}{DOWN $($codes.IndexOf($c))}{ENTER}"); Start-Sleep 1; Shot "$c-settings"
    At $at['Tools'] 1200; Shot "$c-tools"
    if ($c -in 'pt', 'es', 'ru', 'de', 'ja') { At $at['Home'] 1500; Shot "$c-home"; At $at['Game Library'] 1500; Shot "$c-library"; At $at['PC Optimizer'] 6000; Shot "$c-optimizer" }
}
At $at['Settings'] 1200; At $at['Language'] 500; [Windows.Forms.SendKeys]::SendWait('{HOME}{DOWN}{ENTER}'); Start-Sleep 1; Shot 'en-again'
}
if ($Part -in 'all', 'tools') {
Tool 'Why is it slow?' 9000; Shot 'slow'
Tool 'Connection test' 16000; Shot 'connection'
Tool 'Before and after' 1000; Click 'Measure now' 13000; Click 'Measure now' 13000; Shot 'measure'; Down; Shot 'measure-fps'
Tool 'Wishlist' 1000; Click 'Find a game on Steam' 500; [Windows.Forms.SendKeys]::SendWait('portal{ENTER}'); Start-Sleep 4; Click 'Add' 1500; Shot 'wishlist'
Tool 'Clips' 4000; Shot 'clips'; Click 'Edit' 4000; Shot 'clip'; Down; Shot 'clip-shape'; Click 'Save a copy' 12000; Shot 'clip-saved'
Tool 'Your year' 1500; Shot 'year'
Tool 'Update night' 2500; Shot 'update-night'
Tool 'Game night' 1500; Shot 'game-night'
Tool 'Pack memory' 2500; Shot 'pack-memory'
Tool 'Skins' 1500; Click "Player's name" 500; [Windows.Forms.SendKeys]::SendWait('jeb_{ENTER}'); Start-Sleep 5; Shot 'skins'
Tool 'Server maker' 1500; Click 'New server' 6000; Shot 'server-new'; Click "I accept Minecraft's licence (EULA), which every server needs" 500; Click 'Make the server' 45000; Shot 'server-made'; Click 'Start' 50000; Shot 'server-runs'; Click 'Stop' 15000; Shot 'server-stopped'; Down; Shot 'server-backups'
Tool 'World map' 6000; Shot 'world-map'
}
if ($Part -in 'all', 'pages') {
Click 'Home' 1500; Click 'Pin a website or app' 1000; Click 'App on this PC' 5000; Shot 'pin-app'; Click 'Cancel' 1000
Click 'Game Launcher' 1000; Click 'Browse modpacks' 6000; Shot 'modpacks'
}
if ($Part -in 'all', 'plans') {
# A mod update that made the game crash, written the way SleekHub writes one.
$mc = "$env:APPDATA\PrismLauncher\instances\Sample\minecraft"; $id = [DateTime]::UtcNow.AddHours(-2).ToString('yyyyMMdd-HHmmss-fff'); $bk = "$data\mod-backups\$id"; New-Item -ItemType Directory -Force $bk, "$mc\crash-reports" | Out-Null
'old' | Set-Content "$bk\000-lamps-1.0.jar"; 'old' | Set-Content "$bk\001-ropes-2.0.jar"; 'new' | Set-Content "$mc\mods\lamps-1.1.jar"; 'new' | Set-Content "$mc\mods\ropes-2.1.jar"
@{ Id = $id; AtUtc = [DateTime]::UtcNow.AddHours(-2).ToString('o'); GameDir = $mc; Files = @(@{ OriginalPath = "$mc\mods\lamps-1.0.jar"; BackupPath = "$bk\000-lamps-1.0.jar"; InstalledPath = "$mc\mods\lamps-1.1.jar"; Title = 'Lamps'; Old = '1.0'; New = '1.1' }, @{ OriginalPath = "$mc\mods\ropes-2.0.jar"; BackupPath = "$bk\001-ropes-2.0.jar"; InstalledPath = "$mc\mods\ropes-2.1.jar"; Title = 'Ropes'; Old = '2.0'; New = '2.1' }) } | ConvertTo-Json -Depth 5 | Set-Content "$bk\batch.json"
"---- Minecraft Crash Report ----`nDescription: Ticking entity`njava.lang.NullPointerException: x`n`tat a.b(C.java:2) ~[lamps-1.1.jar%231!/:?]`n-- System Details --" | Set-Content "$mc\crash-reports\crash-update.txt"
Tool 'Why does a game run worse?' 6000; Shot 'worse'; Down; Shot 'worse-below'
Tool 'Undo mod updates' 3000; Shot 'undo-updates'; Click 'Put 1 old version back' 1500; Shot 'undo-updates-ask'; Click 'Put back' 3000 -Last; Shot 'undo-updates-done'
if ((Test-Path "$mc\mods\lamps-1.0.jar") -and -not (Test-Path "$mc\mods\lamps-1.1.jar") -and (Test-Path "$mc\mods\ropes-2.1.jar")) { 'UNDO only the mod that the crash named' } else { $failed += "undo: $((Get-ChildItem "$mc\mods" -Name) -join ' ')" }
}
if ($Part -in 'all', 'tuner') {
# A stand-in for Minecraft that draws slowly with all effects and quickly with fewer, and a stand-in for Prism Launcher that opens it.
$mc = "$env:APPDATA\PrismLauncher\instances\Sample\minecraft"; $app = "$env:LOCALAPPDATA\Programs\PrismLauncher"; New-Item -ItemType Directory -Force 'C:\Java' | Out-Null
"version:3955`nrenderDistance:20`nsimulationDistance:12`nentityShadows:true`nrenderClouds:`"true`"`nparticles:0`ngraphicsMode:1`nenableVsync:true`nmaxFps:120" | Set-Content "$mc\options.txt"; $before = Get-Content "$mc\options.txt" -Raw
$csc = (Get-Item "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "$env:WINDIR\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe" -ErrorAction SilentlyContinue)[0].FullName
Set-Content C:\Java\game.cs 'using System; using System.IO; using System.Drawing; using System.Windows.Forms; public class G : Form { int x; DateTime at = DateTime.Now; G(string dir) { string o = File.ReadAllText(Path.Combine(dir, "options.txt")); Text = "Minecraft"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(40, 30); ClientSize = new Size(900, 560); DoubleBuffered = true; var t = new Timer(); t.Interval = o.Contains("entityShadows:true") ? 100 : 15; t.Tick += delegate { x = (x + 9) % 900; Invalidate(); if ((DateTime.Now - at).TotalSeconds > 125) Close(); }; t.Start(); Shown += delegate { Activate(); Directory.CreateDirectory(Path.Combine(dir, "logs")); File.WriteAllText(Path.Combine(dir, "logs", "latest.log"), "[12:00:00] [Server thread/INFO]: Alex joined the game\n"); File.AppendAllText(Path.Combine(dir, "logs", "tried.txt"), o.Replace("\r", "").Replace("\n", " ") + "\n"); }; } protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.FromArgb(96, 150, 210)); e.Graphics.FillRectangle(Brushes.SeaGreen, 0, 400, 900, 160); e.Graphics.FillRectangle(Brushes.SaddleBrown, x, 320, 80, 80); } [STAThread] static void Main(string[] a) { Application.Run(new G(a[1])); } }'
Set-Content C:\Java\prism.cs 'using System; using System.IO; using System.Diagnostics; class P { static void Main(string[] a) { string id = "Sample"; for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "--launch" || a[i] == "-l") id = a[i + 1]; Process.Start(new ProcessStartInfo("C:\\Java\\javaw.exe", "-Dx=1 \"" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrismLauncher", "instances", id, "minecraft") + "\"") { UseShellExecute = false }); } }'
& $csc /nologo /target:winexe /out:C:\Java\javaw.exe C:\Java\game.cs; & $csc /nologo /target:winexe "/out:$app\prismlauncher.exe" C:\Java\prism.cs
Tool 'Modpack tuner' 4000; Shot 'tuner'; Click 'FPS you want' 500; [Windows.Forms.SendKeys]::SendWait('{HOME}{ENTER}'); Start-Sleep 1
Click 'Start' 1500; Shot 'tuner-ask'; Click 'Start' 1000 -Last
$t = [Diagnostics.Stopwatch]::StartNew(); $shot = 0; $quiet = 0
while ($t.Elapsed.TotalSeconds -lt 420 -and $quiet -lt 12) {
    $j = Get-Process javaw -ErrorAction SilentlyContinue | Select-Object -First 1; if ($j) { $quiet = 0; (New-Object -ComObject WScript.Shell).AppActivate($j.Id) | Out-Null } elseif ($t.Elapsed.TotalSeconds -gt 30) { $quiet++ }
    if ($shot -lt 1 -and $t.Elapsed.TotalSeconds -gt 25) { Full 'tuner-wait'; $shot = 1 }; if ($shot -lt 2 -and $t.Elapsed.TotalSeconds -gt 60) { Full 'tuner-count'; $shot = 2 }
    Start-Sleep 2
}
"TUNER took $([int]$t.Elapsed.TotalSeconds) s"; "TRIED"; Get-Content "$mc\logs\tried.txt"
Start-Sleep 2; "AFTER THE TUNER $($win.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState)"; Shot 'tuner-result'; Down; Shot 'tuner-result-below'
if (@(Get-Content "$mc\logs\tried.txt").Count -ne 2) { $failed += 'the tuner did not stop at the second try' }
if ((Get-Content "$mc\options.txt" -Raw).Trim() -ne $before.Trim()) { $failed += 'the tuner left settings behind'; Get-Content "$mc\options.txt" } else { 'TUNER old settings are back' }
Click 'Use these' 3000; Shot 'tuner-used'; $now = Get-Content "$mc\options.txt" -Raw; if ($now -match 'entityShadows:false' -and $now -match 'enableVsync:true' -and $now -match 'maxFps:120') { 'TUNER the best settings are used' } else { $failed += 'use these'; $now }
Click 'Put back' 3000; if ((Get-Content "$mc\options.txt" -Raw).Trim() -ne $before.Trim()) { $failed += 'put back after the tuner' } else { 'TUNER put back' }
}
if ($Part -in 'all', 'wish') {
# Mods from a wish in plain words, and the world is copied before the first one goes in.
$mc = "$env:APPDATA\PrismLauncher\instances\Sample\minecraft"; $wb = "$data\world-backups"
function Copies { @(Get-ChildItem $wb -Recurse -Filter '*-before.zip' -ErrorAction SilentlyContinue).Count }
Tool 'Find mods by feeling' 4000; Shot 'wish'; Click 'scarier caves' 9000; Shot 'wish-found'; Down; Shot 'wish-found-below'
$box = $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'What do you want?')))
foreach ($w in 'cozier villages', 'gruseligere Höhlen', 'no creepers', 'prettier water without sharks', 'backrooms', 'less lag') { Tool 'Find mods by feeling' 2500; $box = $win.FindFirst($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::NameProperty, 'What do you want?'))); $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($w); Click 'Find mods' 7000 -Last; Shot "wish-$($w -replace '[^a-z]', '-')" }
$was = @(Get-ChildItem "$mc\mods").Count
Click 'Install' 9000; Shot 'wish-install'; $b = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Button))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -match '^Install( \d+ files)?$' } | Select-Object -Last 1
if ($b) { $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 12 }; Shot 'wish-installed'
"WISH mods $was, now $(@(Get-ChildItem "$mc\mods").Count), copies $(Copies)"; if (@(Get-ChildItem "$mc\mods").Count -le $was) { $failed += 'the mod from the wish was not added' }; if ((Copies) -ne 1) { $failed += 'the world was not copied before the mod' }
# The same world again: nothing changed in it, so there is no second copy. Then another Minecraft version is about to open it.
Tool 'World time machine' 3000; Shot 'world-time-before'
Set-Content "$env:APPDATA\PrismLauncher\instances\Sample\mmc-pack.json" '{"components":[{"uid":"net.minecraft","version":"1.21.4"},{"uid":"net.fabricmc.fabric-loader","version":"0.16.9"}],"formatVersion":1}'
# A launcher without a window, as a console would stay on top of SleekHub and take its clicks.
Set-Content C:\check-quiet.cs 'class Q { static void Main() { System.Threading.Thread.Sleep(3000); } }'; & (Get-Item "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "$env:WINDIR\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe" -ErrorAction SilentlyContinue)[0].FullName /nologo /target:winexe "/out:$env:LOCALAPPDATA\Programs\PrismLauncher\prismlauncher.exe" C:\check-quiet.cs
Click 'Game Library' 1500; Click 'Fabric Sample' 2500; Click 'Play' 6000; "COPIES after playing an unchanged world $(Copies)"; if ((Copies) -ne 1) { $failed += 'an unchanged world was copied again' }
# SleekHub gets out of the way when a game starts.
$win.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); Start-Sleep 3
(Get-Item "$mc\saves\Hilltop\level.dat").LastWriteTime = (Get-Date).AddSeconds(5); Click 'Play' 700; Shot 'world-newer'; Start-Sleep 6; "COPIES before a newer version $(Copies)"; if ((Copies) -ne 2) { $failed += 'the world was not copied before a newer version' }
}
if ($Part -in 'all', 'clips') {
# A small game of our own: a window that moves. Then the whole way: it is started, held, saved with the key, and its sounds are chosen in the clip.
New-Item -ItemType Directory -Force 'C:\Dash' | Out-Null
$code = 'using System; using System.Drawing; using System.Windows.Forms; public class G : Form { int x; public G() { Text = "Dash"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(60, 40); ClientSize = new Size(1280, 720); DoubleBuffered = true; var t = new Timer(); t.Interval = 16; t.Tick += delegate { x = (x + 9) % 1280; Invalidate(); }; t.Start(); } protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.FromArgb(28, 60, 74)); e.Graphics.FillRectangle(Brushes.DarkSlateGray, 0, 520, 1280, 200); e.Graphics.FillEllipse(Brushes.Orange, x, 420, 100, 100); } [STAThread] static void Main() { Application.Run(new G()); } }'
Set-Content C:\check-dash.cs $code; & (Get-Item "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "$env:WINDIR\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe" -ErrorAction SilentlyContinue)[0].FullName /nologo /target:winexe /out:C:\Dash\dash.exe C:\check-dash.cs
Click 'Game Library' 1500; Click 'Add game' 1500; $boxes = $win.FindAll($scope::Descendants, (New-Object Windows.Automation.PropertyCondition($auto::ControlTypeProperty, [Windows.Automation.ControlType]::Edit))) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled }
$boxes[-5].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Dash\dash.exe'); $boxes[-3].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Dash'); Start-Sleep 1; Click 'Add game' 2000 -Last
# Started from big picture mode, the way somebody on a sofa does it. SleekHub has to stay alive under it and be there again afterwards.
Click 'Game Library' 1500; Click 'Dash' 2000; Click 'Home' 1000; [Windows.Forms.SendKeys]::SendWait('{F11}'); Start-Sleep 5; [Windows.Forms.SendKeys]::SendWait('e'); Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait('{LEFT}'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2; Shot 'big-dash'; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep -Milliseconds 900; Shot 'big-launch'; Start-Sleep 9
$proc.Refresh(); $dash = Get-Process dash -ErrorAction SilentlyContinue; "FROM BIG PICTURE: running $($dash.Count), SleekHub answers $($proc.Responding)"
if (-not $dash) { $failed += 'the game did not start from big picture' } else { Full 'big-in-game'; $dash | Stop-Process }
if (-not $proc.Responding) { $failed += 'SleekHub hangs under a game' }
Start-Sleep 16; (New-Object -ComObject WScript.Shell).AppActivate($proc.Id) | Out-Null; Start-Sleep 1; Shot 'big-after'; [Windows.Forms.SendKeys]::SendWait('{F11}'); Start-Sleep 2; Shot 'big-closed'
Tool 'Overlay' 2500; Click 'Show the overlay in games' 800; Click 'Memory' 500; Shot 'overlay'
Tool 'Clip recorder' 2000; Shot 'recorder-off'; Click 'Hold the last moments of my games' 1000; Click 'Length' 600; [Windows.Forms.SendKeys]::SendWait('{HOME}{ENTER}'); Start-Sleep 1; Shot 'recorder'
$game = Start-Process C:\Dash\dash.exe -PassThru; Start-Sleep 22; Shot 'recorder-on'
$proc.Refresh(); $c0 = $proc.TotalProcessorTime.TotalSeconds; Start-Sleep 10; $proc.Refresh(); "RECORDING CPU $([Math]::Round(($proc.TotalProcessorTime.TotalSeconds - $c0) * 10 / [Environment]::ProcessorCount, 1)) %, $([int]($proc.PrivateMemorySize64 / 1MB)) MB private (encoded by the processor here)"
[void][Mouse]::SetCursorPos(700, 300); [Mouse]::mouse_event(2, 0, 0, 0, 0); [Mouse]::mouse_event(4, 0, 0, 0, 0); (New-Object -ComObject WScript.Shell).AppActivate($game.Id) | Out-Null; Start-Sleep 4; Full 'overlay-in-game'
[Windows.Forms.SendKeys]::SendWait('%{F8}'); Start-Sleep -Milliseconds 1200; Full 'clip-saved'; Start-Sleep 4
$clip = Get-ChildItem "$HOME\Videos\Dash" -Filter *.mp4 -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $clip) { $failed += 'no clip was saved' } else { "CLIP $($clip.Name) $([int]($clip.Length / 1KB)) KB" }
[Windows.Forms.SendKeys]::SendWait('%{F7}'); Start-Sleep 2; Full 'overlay-hidden'
Stop-Process -Id $game.Id; Start-Sleep 5; if (Test-Path "$data\clip-parts\*.part") { $failed += 'parts left behind' }
[void][Mouse]::SetCursorPos(500, 12); (New-Object -ComObject WScript.Shell).AppActivate($proc.Id) | Out-Null; Start-Sleep 1
New-Item -ItemType Directory -Force "$HOME\Videos\Rally" | Out-Null; $two = "$HOME\Videos\Rally\Rally 2026-12-31 20-15-00.mp4"; Copy-Item "$PSScriptRoot\..\tests\samples\sounds.mp4" $two; (Get-Item $two).LastWriteTime = (Get-Date).AddMinutes(3); $was = (Get-FileHash $two).Hash
Tool 'Clips' 4000; Shot 'clips-with-new'; Click 'Edit' 4000; Shot 'clip-sounds'; Click 'Rally' 5000; Shot 'clip-sound-off'; if ((Get-FileHash $two).Hash -eq $was) { $failed += 'the sounds were not changed' }
Click 'Same quality' 700; Click 'Save a copy' 5000; Shot 'clip-copy'; if (-not (Test-Path "$HOME\Videos\Rally\*(cut)*")) { $failed += 'no copy with the chosen sounds' }
}
Click 'Home' 1000
function Usage([string]$what, [int]$seconds = 15) {
    $proc.Refresh(); $cpu = $proc.TotalProcessorTime.TotalMilliseconds; Start-Sleep $seconds; $proc.Refresh()
    "$what CPU $([Math]::Round(($proc.TotalProcessorTime.TotalMilliseconds - $cpu) / ($seconds * 1000) / [Environment]::ProcessorCount * 100, 3))% of the PC, MEMORY $([int]($proc.PrivateMemorySize64 / 1MB)) MB private, $([int]($proc.WorkingSet64 / 1MB)) MB working set"
}
if ($Part -in 'all', 'pages') {
$size = $win.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern); $was = $win.Current.BoundingRectangle
foreach ($w in 560, 900) { for ($i = 0; $i -lt 5; $i++) { try { $size.Resize($w, 780); break } catch { "RESIZE again: $_"; Start-Sleep 1 } }; Start-Sleep 2; Shot "home-$w"; Click 'Game Library' 2000; Shot "library-$w"; Click 'Game Launcher' 2000; Shot "launcher-$w"; Click 'Tools' 2000; Shot "tools-$w"; Click 'Home' 1500 }
$size.Resize($was.Width, $was.Height); Start-Sleep 1
}
Usage 'IDLE'
Click 'Minimise' 26000
Usage 'RESTING'
$win.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); Start-Sleep 2; Shot 'after-rest'
Click 'Close' 4000
if (-not $proc.HasExited) { $failed += 'closing'; Stop-Process -Id $proc.Id }
"--- not translated ---"; Get-Content "$data\logs\sleekhub.log" | Select-String 'UNTRANSLATED pt (.*)$' | ForEach-Object { "UNTR $($_.Matches[0].Groups[1].Value)" } | Sort-Object -Unique
"--- app log ---"; Get-Content "$data\logs\sleekhub.log" | Where-Object { $_ -notmatch 'UNTRANSLATED' } | Select-Object -Last 80
$sw.Restart(); $again = Start-Process (Resolve-Path $Exe) -ArgumentList '--data', $data -PassThru; while (-not $again.HasExited -and $again.MainWindowHandle -eq 0 -and $sw.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 40; $again.Refresh() }
if ($again.HasExited) { $failed += "second start, code $($again.ExitCode)"; Get-Content "$data\logs\sleekhub.log" | Select-Object -Last 30 }
"SECOND START $([int]$sw.ElapsedMilliseconds) ms"; Start-Sleep 5; $proc = $again; $win = $auto::FromHandle($again.MainWindowHandle); Shot 'second-start'; Stop-Process -Id $again.Id
# After an update: the new copy waits until the old one is gone, then opens.
$old = Start-Process ping.exe -ArgumentList '-n', '7', '127.0.0.1' -PassThru -WindowStyle Hidden
$new = Start-Process (Resolve-Path $Exe) -ArgumentList '--updated', $old.Id, '--data', $data -PassThru; Start-Sleep 3; $new.Refresh()
$early = $new.MainWindowHandle -ne 0; Start-Sleep 9; $new.Refresh()
if ($early -or $new.MainWindowHandle -eq 0) { $failed += 'opening after an update' } else { 'WAITED for the old copy' }
Stop-Process -Id $new.Id
$head = [IO.File]::OpenRead((Resolve-Path $Exe)); $bytes = New-Object byte[] 4096; [void]$head.Read($bytes, 0, 4096); $head.Close()
if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 60) + 4) -eq 0x14c) {
    # The 32-bit SleekHub says that it is the wrong one on 64-bit Windows, and touches nothing.
    $one = Start-Process (Resolve-Path $Exe) -PassThru; Start-Sleep 8; $one.Refresh()
    $box = [Windows.Automation.AutomationElement]::FromHandle($one.MainWindowHandle).FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }
    if ($box -match '32-bit Windows' -and -not (Test-Path "$env:LOCALAPPDATA\SleekHub\sleekhub.db")) { '32-BIT says no ok' } else { $failed += '32-bit on 64-bit Windows' }
    Stop-Process -Id $one.Id
}
elseif ($env:CI) {
    # Without --data: the real single-instance path, and a game started from the taskbar list.
    $one = Start-Process (Resolve-Path $Exe) -PassThru; Start-Sleep 12
    $two = Start-Process (Resolve-Path $Exe) -ArgumentList '--play', '999999' -PassThru
    if (-not $two.WaitForExit(10000)) { $failed += 'second copy did not hand over'; Stop-Process -Id $two.Id }
    Start-Sleep 2; Stop-Process -Id $one.Id
    $appLog = Get-Content "$env:LOCALAPPDATA\SleekHub\logs\sleekhub.log"
    if (-not ($appLog -match 'Asked to play game 999999')) { $failed += 'play request did not arrive' } else { 'HAND-OVER ok' }
    # From a USB stick: the data stays beside the program, and it does not open next to another SleekHub.
    $stick = New-Item -ItemType Directory -Force "$env:TEMP\stick"; $before = (Get-ChildItem "$env:LOCALAPPDATA\SleekHub" -Recurse -File | Measure-Object LastWriteTimeUtc -Maximum).Maximum
    Copy-Item (Resolve-Path $Exe) "$stick\SleekHub.exe"; 'x' | Set-Content "$stick\portable.txt"
    $p1 = Start-Process "$stick\SleekHub.exe" -PassThru; Start-Sleep 12
    $p2 = Start-Process "$stick\SleekHub.exe" -PassThru
    if (-not $p2.WaitForExit(10000)) { $failed += 'second copy on the stick'; Stop-Process -Id $p2.Id }
    if ($p1.HasExited) { $failed += 'stick closed' } else { Stop-Process -Id $p1.Id; $p1.WaitForExit() }
    if (-not (Test-Path "$stick\SleekHub data\sleekhub.db")) { $failed += 'data on the stick' }
    elseif ((Get-ChildItem "$env:LOCALAPPDATA\SleekHub" -Recurse -File | Measure-Object LastWriteTimeUtc -Maximum).Maximum -ne $before) { $failed += 'the stick wrote to this PC' } else { "STICK ok $((Get-ChildItem "$stick\SleekHub data" -Name) -join ' ')" }
    $appLog | Select-String 'Taskbar list' | ForEach-Object { $failed += 'taskbar list'; "$_" }
}
if ($failed) { throw "Failed: $($failed -join ', ')" }
