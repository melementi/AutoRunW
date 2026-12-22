# Installs AutoRun W: copies the program to your user folder, builds it and puts a shortcut on your desktop.
# -Quiet asks nothing; -Destination installs somewhere else; -NoShortcut leaves the desktop alone.
param([switch]$Quiet, [string]$Destination, [switch]$NoShortcut)
$ErrorActionPreference = 'Stop'

function Wait-Enter([string]$text) {
    if (-not $Quiet) { $null = Read-Host $text }
}

function Test-Running {
    if (Get-Process -Name 'AutoRunW' -ErrorAction SilentlyContinue) { return $true }
    # The old script version runs inside PowerShell and is only visible by this mutex.
    try {
        [Threading.Mutex]::OpenExisting('Local\AutoRunW').Dispose()
        return $true
    } catch [Threading.WaitHandleCannotBeOpenedException] {
        return $false
    } catch {
        return $true   # it exists but belongs to an elevated copy
    }
}

# The old script kept the play key and sound inside itself; carry them over once.
function Copy-OldSettings([string]$folder) {
    $old = Join-Path $folder 'AutoRun.ps1'
    $ini = Join-Path $folder 'settings.ini'
    if ((Test-Path -LiteralPath $ini) -or -not (Test-Path -LiteralPath $old)) { return }
    $text = [IO.File]::ReadAllText($old)
    $lines = @()
    if ($text -match "(?m)^\`$StartKey\s*=\s*['`"]([^'`"]+)['`"]") { $lines += 'PlayKey=' + $Matches[1] }
    if ($text -match '(?m)^\$Sound\s*=\s*\$(true|false)') {
        if ($Matches[1] -eq 'true') { $lines += 'Sound=on' } else { $lines += 'Sound=off' }
    }
    if ($lines.Count -gt 0) {
        [IO.File]::WriteAllLines($ini, [string[]]$lines)
        Write-Host 'Kept your play key and sound setting.'
    }
}

try {
    $src = $PSScriptRoot
    if ($Destination) { $dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination) }
    else { $dest = Join-Path $env:USERPROFILE 'AutoRunW' }

    foreach ($f in 'AutoRun.ps1', 'AutoRunW.ico', 'src\Program.cs') {
        if (-not (Test-Path -LiteralPath (Join-Path $src $f))) {
            throw "Missing $f. Right-click the zip, choose Extract All, then run Install-AutoRunW.bat from the extracted folder."
        }
    }

    while (Test-Running) {
        if ($Quiet) { throw 'AutoRun W is running. Close it and run the installer again.' }
        Write-Host 'AutoRun W is running. Close its window, then press Enter here.' -ForegroundColor Yellow
        Wait-Enter 'Press Enter when it is closed'
    }

    $destSrc = Join-Path $dest 'src'
    New-Item -ItemType Directory -Force -Path $destSrc | Out-Null
    Copy-OldSettings $dest   # must happen before the old script is overwritten

    if ($src.TrimEnd('\') -ne $dest.TrimEnd('\')) {
        $sources = @(Get-ChildItem -LiteralPath (Join-Path $src 'src') -Filter '*.cs')
        $names = @($sources | ForEach-Object { $_.Name })
        Get-ChildItem -LiteralPath $destSrc -Filter '*.cs' |
            Where-Object { $names -notcontains $_.Name } |
            Remove-Item -Force
        foreach ($f in $sources) { Copy-Item -LiteralPath $f.FullName -Destination $destSrc -Force }
        foreach ($f in 'AutoRun.ps1', 'AutoRunW.ico') { Copy-Item -LiteralPath (Join-Path $src $f) -Destination $dest -Force }
    }
    Get-ChildItem -LiteralPath $dest -Filter 'AutoW-*.dll' | Remove-Item -Force -ErrorAction SilentlyContinue
    Get-ChildItem -LiteralPath $dest -Recurse | Where-Object { -not $_.PSIsContainer } | Unblock-File

    $script = Join-Path $dest 'AutoRun.ps1'
    $icon   = Join-Path $dest 'AutoRunW.ico'
    $exe    = Join-Path $dest 'AutoRunW.exe'
    $built  = $false
    try {
        # -Rebuild: files from a zip can be dated before an exe from an earlier install.
        & $script -BuildOnly -Rebuild
        & $exe --check   # a policy may allow building it but not running it
        if ($LASTEXITCODE -ne 0) { throw 'Windows does not allow AutoRunW.exe to run.' }
        $built = $true
    } catch {
        Write-Host $_.Exception.Message -ForegroundColor Yellow
        Write-Host 'The program could not be built. The shortcut will start it through PowerShell instead.' -ForegroundColor Yellow
        # An exe left from an earlier install no longer matches the new files.
        Remove-Item -LiteralPath $exe -Force -ErrorAction SilentlyContinue
    }

    $lnk = $null
    if (-not $NoShortcut) {
        $lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'AutoRun W.lnk'
        $s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
        if ($built) {
            $s.TargetPath = $exe
            $s.Arguments = ''
        } else {
            $s.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
            $s.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$script`""
        }
        $s.WorkingDirectory = $dest
        $s.IconLocation = "$icon,0"
        $s.Save()
    }

    Write-Host ''
    Write-Host 'Installed.' -ForegroundColor Green
    Write-Host "  Folder:   $dest"
    if ($lnk) {
        Write-Host "  Shortcut: $lnk"
        Write-Host 'Double-click "AutoRun W" on your desktop to start. Keys and sound can be changed in its window.'
    }
    Write-Host ''
    Wait-Enter 'Press Enter to close'
} catch {
    Write-Host ''
    Write-Host 'AutoRun W was not installed.' -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host ''
    Wait-Enter 'Press Enter to close'
    exit 3
}
exit 0
