<#
.SYNOPSIS
  Fetches the official embeddable CPython (Windows x64) from python.org into python\runtime\.

.DESCRIPTION
  ChipTune Studio bundles this runtime next to the exe (folder "python\runtime") so that
  song scripts can run without a system Python. The version and the SHA256 of the zip are
  pinned below; the download is verified before anything is extracted.

  Idempotent: does nothing when python\runtime\python.exe already is the pinned version.
  Use -Force to fetch again. An existing runtime folder is only replaced after the new download
  has been verified, so a failed or offline refetch leaves it as it was.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\fetch-python.ps1
#>
[CmdletBinding()]
param(
    [switch]$Force,
    # Target folder. Default: <repo>\python\runtime
    [string]$Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # the progress bar makes Invoke-WebRequest very slow on PS 5.1

# ---- pinned release -------------------------------------------------------------------------
# Latest 3.13.x that ships Windows binaries. SHA256 as published on
# https://www.python.org/downloads/release/python-31317/ ("Windows embeddable package (64-bit)").
$PythonVersion = '3.13.17'
$ZipSha256     = '9e35319bffedab8b36ad44d8f377cb4f1733bcec257a0b6d04d94f01486ddb38'
$ZipSize       = 11441267
# ---------------------------------------------------------------------------------------------

$zipName = "python-$PythonVersion-embed-amd64.zip"
$url     = "https://www.python.org/ftp/python/$PythonVersion/$zipName"

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $Destination) { $Destination = Join-Path $repoRoot 'python\runtime' }
# A relative -Destination (even a bare folder name) is taken relative to the current PowerShell location.
$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$pythonExe = Join-Path $Destination 'python.exe'

function Get-RuntimeVersion([string]$exe) {
    if (-not (Test-Path -LiteralPath $exe)) { return $null }
    try { return (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion } catch { return $null }
}

function Get-FolderSize([string]$dir) {
    $sum = (Get-ChildItem -LiteralPath $dir -Recurse -File | Measure-Object -Property Length -Sum).Sum
    if ($null -eq $sum) { return 0 }
    return [long]$sum
}

$have = Get-RuntimeVersion $pythonExe
if (-not $Force -and $have -eq $PythonVersion) {
    $mb = [math]::Round((Get-FolderSize $Destination) / 1MB, 1)
    Write-Host "Python $PythonVersion already present in $Destination ($mb MB). Use -Force to refetch."
    exit 0
}

# This script deletes the destination folder, so it must be a runtime folder (or empty / not there yet).
if ((Test-Path -LiteralPath $Destination) -and -not (Test-Path -LiteralPath $pythonExe) -and
    @(Get-ChildItem -LiteralPath $Destination -Force | Select-Object -First 1).Count -gt 0 -and -not $Force) {
    throw "'$Destination' is not empty and holds no python.exe: refusing to replace it. Pick another -Destination, or pass -Force if it really is a damaged runtime folder."
}

# The zip is downloaded to the temp folder and verified BEFORE the existing runtime is touched.
$zipPath = Join-Path ([IO.Path]::GetTempPath()) ("chiptune-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + "-" + $zipName)
$extracting = $false
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Write-Host "Downloading $url"
    Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing

    $size = (Get-Item -LiteralPath $zipPath).Length
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host "Downloaded $size bytes, SHA256 $hash"
    if ($size -ne $ZipSize) { throw "Size mismatch for ${zipName}: expected $ZipSize bytes, got $size." }
    if ($hash -ne $ZipSha256) { throw "SHA256 mismatch for ${zipName}: expected $ZipSha256, got $hash." }

    $extracting = $true
    if (Test-Path -LiteralPath $Destination) {
        if ($have) { Write-Host "Replacing Python $have in $Destination" }
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Expand-Archive -LiteralPath $zipPath -DestinationPath $Destination -Force
}
catch {
    # Never leave a half-extracted runtime behind (a failed download has not touched the folder at all).
    if ($extracting -and (Test-Path -LiteralPath $Destination)) { Remove-Item -LiteralPath $Destination -Recurse -Force }
    throw
}
finally {
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
}

# Sanity checks: interpreter, stdlib archive and the stock ._pth (isolated mode) must be there.
$major, $minor = $PythonVersion.Split('.')[0..1]
foreach ($needed in @('python.exe', "python$major$minor.dll", "python$major$minor.zip", "python$major$minor._pth")) {
    if (-not (Test-Path -LiteralPath (Join-Path $Destination $needed))) { throw "Runtime is incomplete: $needed is missing." }
}
$reported = (& $pythonExe -c "import sys; print('.'.join(map(str, sys.version_info[:3])))" | Out-String).Trim()
if ($reported -ne $PythonVersion) { throw "python.exe reports version '$reported', expected $PythonVersion." }

$mb = [math]::Round((Get-FolderSize $Destination) / 1MB, 1)
$count = (Get-ChildItem -LiteralPath $Destination -Recurse -File).Count
Write-Host "Python $PythonVersion ready in $Destination ($count files, $mb MB)."
