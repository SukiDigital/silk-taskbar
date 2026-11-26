# Silk Taskbar installer. Right-click this file -> "Run with PowerShell". It asks for admin rights once.
# What it does: Windhawk (if missing) + 4 Windhawk mods with these settings, SilkBar widgets, the show-desktop corner,
# Windows taskbar settings (search as icon, no Task View, no Widgets), autostart. uninstall.ps1 undoes it.
$ErrorActionPreference = 'Stop'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}
try {
    $here = Split-Path -Parent $MyInvocation.MyCommand.Path
    $dest = Join-Path $env:USERPROFILE 'SilkBar'
    Write-Host "`n=== Silk Taskbar ===`n"
    if ([Environment]::OSVersion.Version.Build -lt 22621) { throw 'Treba Windows 11 (22H2 ili noviji).' }

    Write-Host '1/7 Windhawk'
    $wh = Join-Path $env:ProgramFiles 'Windhawk\windhawk.exe'
    if (-not (Test-Path $wh)) {
        winget install --id RamenSoftware.Windhawk --exact --silent --accept-package-agreements --accept-source-agreements
        if (-not (Test-Path $wh)) { throw 'Windhawk se nije instalirao (winget). Instaliraj ga s https://windhawk.net pa pokreni ponovno.' }
    }
    if (-not (Get-Process windhawk -ErrorAction SilentlyContinue)) { Start-Process $wh -ArgumentList '-tray-only'; Start-Sleep -Seconds 3 }

    Write-Host '2/7 SilkBar files'
    Get-Process SilkBar, SilkCorner -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item "$here\silkbar\*" $dest -Recurse -Force

    Write-Host '3/7 Build'
    & "$dest\build.ps1"

    Write-Host '4/7 Windhawk mods'
    $data = Join-Path $env:ProgramData 'Windhawk'
    New-Item -ItemType Directory -Force "$data\Engine\Mods\64", "$data\ModsSource" | Out-Null
    $mods = Get-Content "$here\windhawk\mods.json" -Raw | ConvertFrom-Json
    $destUrl = $dest.Replace('\', '/')
    $tmp = Join-Path $env:TEMP 'silk-taskbar-mods'; New-Item -ItemType Directory -Force $tmp | Out-Null
    $now = [int]([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() -band 0x7fffffff)
    foreach ($m in $mods.PSObject.Properties) {
        $id = $m.Name; $ver = $m.Value.version
        Write-Host "    $id $ver"
        Invoke-WebRequest -UseBasicParsing "https://mods.windhawk.net/mods/$id/${ver}_64.dll" -OutFile "$tmp\$id.dll"
        Invoke-WebRequest -UseBasicParsing "https://mods.windhawk.net/mods/$id/$ver.wh.cpp" -OutFile "$tmp\$id.wh.cpp"
        $dll = '{0}_{1}_{2}.dll' -f $id, $ver, (Get-Random -Minimum 100000 -Maximum 999999)
        Copy-Item "$tmp\$id.dll" "$data\Engine\Mods\64\$dll" -Force
        Copy-Item "$tmp\$id.wh.cpp" "$data\ModsSource\$id.wh.cpp" -Force
        # registry through .NET: PowerShell's -Name would treat the [ ] in setting names as wildcards
        $root = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey("SOFTWARE\Windhawk\Engine\Mods\$id")
        try { $root.DeleteSubKeyTree('Settings') } catch { }
        $set = $root.CreateSubKey('Settings')
        foreach ($s in $m.Value.settings.PSObject.Properties) {
            $v = $s.Value
            if ($v -is [string]) { $set.SetValue($s.Name, $v.Replace('{INSTALL_DIR}', $destUrl), [Microsoft.Win32.RegistryValueKind]::String) }
            else { $set.SetValue($s.Name, [int]$v, [Microsoft.Win32.RegistryValueKind]::DWord) }
        }
        $set.Close()
        $root.SetValue('SettingsChangeTime', $now, [Microsoft.Win32.RegistryValueKind]::DWord)
        $root.SetValue('Version', $ver, [Microsoft.Win32.RegistryValueKind]::String)
        $root.SetValue('Include', 'explorer.exe', [Microsoft.Win32.RegistryValueKind]::String)
        $root.SetValue('Exclude', '', [Microsoft.Win32.RegistryValueKind]::String)
        $root.SetValue('Architecture', 'x86-64', [Microsoft.Win32.RegistryValueKind]::String)
        $root.SetValue('Disabled', 0, [Microsoft.Win32.RegistryValueKind]::DWord)
        $root.SetValue('LibraryFileName', $dll, [Microsoft.Win32.RegistryValueKind]::String)   # last: the mod loads once this is set
        $root.Close()
    }

    Write-Host '5/7 Windows taskbar settings'
    $srch = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search'
    $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    $pers = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    # remember the old values once, so uninstall.ps1 can put them back
    $prevFile = Join-Path $dest 'previous-settings.json'
    if (-not (Test-Path $prevFile)) {
        $prev = [ordered]@{}
        foreach ($p in @(@($srch, 'SearchboxTaskbarMode'), @($srch, 'SearchboxTaskbarModeCache'), @($adv, 'ShowTaskViewButton'), @($adv, 'TaskbarDa'), @($pers, 'SystemUsesLightTheme'))) {
            $v = (Get-ItemProperty $p[0] -Name $p[1] -ErrorAction SilentlyContinue).($p[1]); $prev["$($p[0])|$($p[1])"] = $v
        }
        $prev | ConvertTo-Json | Set-Content $prevFile -Encoding UTF8
    }
    # search as an icon (newer builds also read the Cache value)
    Set-ItemProperty $srch -Name SearchboxTaskbarMode -Value 1 -Type DWord
    Set-ItemProperty $srch -Name SearchboxTaskbarModeCache -Value 1 -Type DWord
    # the glass look is made for a dark taskbar (apps keep their own light/dark choice)
    Set-ItemProperty $pers -Name SystemUsesLightTheme -Value 0 -Type DWord
    Set-ItemProperty $adv -Name ShowTaskViewButton -Value 0 -Type DWord
    try { Set-ItemProperty $adv -Name TaskbarDa -Value 0 -Type DWord } catch { Write-Host '    (Widgets: ugasi ih rucno u Postavke > Personalizacija > Taskbar)' }
    if (Get-AppxPackage *TranslucentTB* -ErrorAction SilentlyContinue) {
        Write-Host '    UPOZORENJE: TranslucentTB je instaliran. Sudara se s Windhawkom i moze srusiti traku - deinstaliraj ga.' -ForegroundColor Yellow
    }

    Write-Host '6/7 Autostart'
    $startup = [Environment]::GetFolderPath('Startup')
    $ws = New-Object -ComObject WScript.Shell
    foreach ($n in 'SilkBar', 'SilkCorner') { $l = $ws.CreateShortcut("$startup\$n.lnk"); $l.TargetPath = "$dest\$n.exe"; $l.WorkingDirectory = $dest; $l.Save() }

    Write-Host '7/7 Restart taskbar'
    Stop-Process -Name explorer -Force
    Start-Sleep -Seconds 4
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe; Start-Sleep -Seconds 3 }
    Start-Sleep -Seconds 3
    # start through Explorer so SilkBar runs as a normal (not admin) app
    Start-Process explorer.exe "`"$dest\SilkCorner.exe`""
    Start-Process explorer.exe "`"$dest\SilkBar.exe`""
    Write-Host "`nGotovo! Za Gmail: klikni Gmail widget -> Prijavi se.`n" -ForegroundColor Green
} catch {
    Write-Host "`nGRESKA: $($_.Exception.Message)`n" -ForegroundColor Red
}
Read-Host 'Pritisni Enter za zatvaranje'
