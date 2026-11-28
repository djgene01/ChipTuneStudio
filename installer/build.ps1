# Builds the ChipTune Studio MSI:
#   1. fetches the bundled embeddable CPython runtime (python\runtime) if it is not there yet,
#   2. publishes a self-contained x64 build (the app's csproj copies <repo>\python next to the exe as "python\"),
#   3. packages the whole publish folder with WiX (Package.wxs harvests it recursively, python\ included).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $PSScriptRoot 'publish'

& powershell -NoProfile -ExecutionPolicy Bypass -File "$root\tools\fetch-python.ps1"
if ($LASTEXITCODE -ne 0) { throw 'fetching the Python runtime failed' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish "$root\src\ChipTuneStudio.App\ChipTuneStudio.App.csproj" -c Release -r win-x64 --self-contained true -o $publish -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
Get-ChildItem $publish -Filter *.pdb | Remove-Item
Get-ChildItem $publish -Recurse -Directory -Filter __pycache__ | Remove-Item -Recurse -Force

# sanity: everything the app needs at run time must be in the payload
$required = 'ChipTuneStudio.exe', 'NAudio.Wasapi.dll', 'NAudio.Core.dll', 'NAudio.Midi.dll',
            'python\chiptune_runner.py', 'python\runtime\python.exe', 'python\runtime\python313.zip', 'python\runtime\python313._pth',
            'python\chiptune\__init__.py', 'python\chiptune\API.md', 'python\chiptune\consoles.json'
$missing = $required | Where-Object { -not (Test-Path (Join-Path $publish $_)) }
if ($missing) { throw "publish output is incomplete, missing: $($missing -join ', ')" }

dotnet build "$PSScriptRoot\ChipTuneStudio.Installer.wixproj" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'MSI build failed' }

Get-ChildItem "$PSScriptRoot\bin" -Recurse -Filter *.msi | ForEach-Object { '{0}  ({1:0.0} MB)' -f $_.FullName, ($_.Length / 1MB) }
