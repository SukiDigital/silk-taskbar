# Removes Silk Taskbar: SilkBar, the show-desktop corner, the 4 Windhawk mods and the taskbar settings it changed.
# Windhawk itself stays installed (remove it in Settings > Apps if you don't use it for anything else).
$ErrorActionPreference = 'Stop'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}
try {
    $dest = Join-Path $env:USERPROFILE 'SilkBar'
    Get-Process SilkBar, SilkCorner -ErrorAction SilentlyContinue | Stop-Process -Force
    $startup = [Environment]::GetFolderPath('Startup')
    Remove-Item "$startup\SilkBar.lnk", "$startup\SilkCorner.lnk" -ErrorAction SilentlyContinue

    $data = Join-Path $env:ProgramData 'Windhawk'
    foreach ($id in 'windows-11-taskbar-styler', 'taskbar-dock-animation', 'taskbar-tray-system-icon-tweaks', 'taskbar-icon-size') {
        try { [Microsoft.Win32.Registry]::LocalMachine.DeleteSubKeyTree("SOFTWARE\Windhawk\Engine\Mods\$id") } catch { }
        try { [Microsoft.Win32.Registry]::LocalMachine.DeleteSubKeyTree("SOFTWARE\Windhawk\Engine\ModsWritable\$id") } catch { }
        Get-ChildItem "$data\Engine\Mods" -Recurse -Filter "${id}_*.dll" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Remove-Item "$data\ModsSource\$id.wh.cpp" -ErrorAction SilentlyContinue
    }

    # put back the taskbar settings saved by install.ps1 (or Windows defaults if there is no saved file)
    $prevFile = Join-Path $dest 'previous-settings.json'
    if (Test-Path $prevFile) {
        $prev = Get-Content $prevFile -Raw | ConvertFrom-Json
        foreach ($p in $prev.PSObject.Properties) {
            $path, $name = $p.Name.Split('|')
            try { if ($null -eq $p.Value) { Remove-ItemProperty $path -Name $name -ErrorAction SilentlyContinue } else { Set-ItemProperty $path -Name $name -Value ([int]$p.Value) -Type DWord } } catch { }
        }
    } else {
        Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search' -Name SearchboxTaskbarMode -Value 2 -Type DWord
        $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
        Remove-ItemProperty $adv -Name ShowTaskViewButton -ErrorAction SilentlyContinue
        try { Remove-ItemProperty $adv -Name TaskbarDa -ErrorAction SilentlyContinue } catch { }
    }

    Stop-Process -Name explorer -Force
    Start-Sleep -Seconds 4
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
    Start-Sleep -Seconds 2
    Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "`nSilk Taskbar je uklonjen.`n" -ForegroundColor Green
} catch {
    Write-Host "`nGRESKA: $($_.Exception.Message)`n" -ForegroundColor Red
}
Read-Host 'Pritisni Enter za zatvaranje'
