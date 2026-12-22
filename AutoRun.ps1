# Builds AutoRunW.exe from the src folder (only when needed) and starts it.
# -BuildOnly builds without starting; -Rebuild builds even when the exe looks up to date.
param([switch]$BuildOnly, [switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$exe  = Join-Path $root 'AutoRunW.exe'
$icon = Join-Path $root 'AutoRunW.ico'

function Build-Exe {
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs')
    if ($sources.Count -eq 0) { throw "No source files in $root\src." }
    if (-not $Rebuild -and (Test-Path -LiteralPath $exe)) {
        $built = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
        if (-not ($sources | Where-Object { $_.LastWriteTimeUtc -gt $built })) { return }
    }
    $csc = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
    # Build aside and move into place, so a failed build keeps the exe that works.
    $tmp = Join-Path $root 'build.tmp'
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    try {
        $new = Join-Path $tmp 'AutoRunW.exe'
        $options = @('/nologo', '/optimize+', '/target:exe', "/out:$new")
        if (Test-Path -LiteralPath $icon) { $options += "/win32icon:$icon" }
        $files = @($sources | ForEach-Object { $_.FullName })
        $ErrorActionPreference = 'Continue'
        $output = & $csc $options $files 2>&1
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($code -ne 0) { throw ("The compiler failed:`r`n" + ($output -join "`r`n")) }
        Move-Item -LiteralPath $new -Destination $exe -Force
    } finally {
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($BuildOnly) { Build-Exe; return }

try {
    Build-Exe
    Start-Process -FilePath $exe -WorkingDirectory $root
    return
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Yellow
    Write-Host 'Could not use AutoRunW.exe, so AutoRun W will run inside PowerShell instead.' -ForegroundColor Yellow
}

try {
    $files = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
    Add-Type -Path $files -ReferencedAssemblies 'System', 'System.Core' -IgnoreWarnings
    $null = [AutoRunW.Program]::Run($root + '\')
} catch {
    Write-Host ''
    Write-Host "AutoRun W could not start: $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}
