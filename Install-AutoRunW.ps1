# Installs AutoRun W: copies the script and icon to your user folder and puts a shortcut on your desktop.
$ErrorActionPreference = 'Stop'
$src  = $PSScriptRoot
$dest = Join-Path $env:USERPROFILE 'AutoRunW'

foreach ($f in 'AutoRun.ps1', 'AutoRunW.ico') {
    if (-not (Test-Path (Join-Path $src $f))) {
        Write-Host "Missing $f. Right-click the zip, choose Extract All, then run Install-AutoRunW.bat from the extracted folder." -ForegroundColor Red
        Read-Host 'Press Enter to close'
        exit 1
    }
}

New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item (Join-Path $src 'AutoRun.ps1'), (Join-Path $src 'AutoRunW.ico') -Destination $dest -Force
Get-ChildItem $dest | Unblock-File
$file = Join-Path $dest 'AutoRun.ps1'
$icon = Join-Path $dest 'AutoRunW.ico'

$desk = [Environment]::GetFolderPath('Desktop')
$lnk  = Join-Path $desk 'AutoRun W.lnk'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$s.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$file`""
$s.WorkingDirectory = $dest
$s.IconLocation = "$icon,0"
$s.Save()

Write-Host ''
Write-Host 'Installed.' -ForegroundColor Green
Write-Host "  Script:   $file"
Write-Host "  Shortcut: $lnk"
Write-Host 'Double-click "AutoRun W" on your desktop to start. To change the play key or sound, open the script in Notepad.'
Write-Host ''
Read-Host 'Press Enter to close'
