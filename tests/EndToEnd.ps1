# Compiles tests\EndToEndDriver.cs and lets it drive the real AutoRunW.exe (needs an interactive Windows desktop).
# Run it with AutoRun W closed. It works on a copy of the exe, so your settings are not touched.
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\AutoRunW.exe'),
    [string]$Shots = (Join-Path $PSScriptRoot '..\shots'),
    [string]$V1Commit = '22c5996'
)
$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetTempPath()) ('autorunw-e2e-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $work, "$work\v1", $Shots | Out-Null
$Shots = (Resolve-Path -LiteralPath $Shots).Path
Copy-Item -LiteralPath $Exe -Destination "$work\AutoRunW.exe"

$csc = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
& $csc /nologo /target:exe /r:System.Drawing.dll "/out:$work\driver.exe" (Join-Path $PSScriptRoot 'EndToEndDriver.cs')
if ($LASTEXITCODE -ne 0) { throw 'The test driver did not compile.' }

$v1 = "$work\v1\AutoRun.ps1"
$ErrorActionPreference = 'Continue'
# cmd keeps the file byte for byte; PowerShell 5.1 redirection would rewrite it as UTF-16.
cmd /c "git -C `"$PSScriptRoot`" show ${V1Commit}:AutoRun.ps1 > `"$v1`" 2>nul"
if ($LASTEXITCODE -ne 0) { Write-Host 'v1 script not available; skipping the comparison.'; $v1 = '' }

# The pipe keeps the driver's output working while it switches consoles.
& "$work\driver.exe" $work $Shots $v1 | ForEach-Object { Write-Host $_ }
$code = $LASTEXITCODE
Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
exit $code
