# Builds the Windows (win-x64) release of Atari800.NET. Run from anywhere:
#   powershell -ExecutionPolicy Bypass -File .\build-windows.ps1
# Output: dist\windows-x64\ (self-contained folder) and dist\windows-x64.zip
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# 1. Native emulator shim -> src\native\Build\Release\a800net.dll
#    (CopyNativeLib target in Atari800.NET.csproj picks it up from there.)
# cmake is often only on PATH inside a Developer prompt — fall back to the VS-bundled one.
$cmake = (Get-Command cmake -ErrorAction SilentlyContinue).Source
if (-not $cmake) {
  $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
  if (Test-Path $vswhere) {
    $vs = & $vswhere -latest -property installationPath
    $cand = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
    if (Test-Path $cand) { $cmake = $cand }
  }
}
if (-not $cmake) { throw 'cmake not found — install CMake or Visual Studio (or run from a Developer prompt)' }
& $cmake -S src/native -B src/native/Build
if ($LASTEXITCODE) { throw "cmake configure failed" }
& $cmake --build src/native/Build --config Release
if ($LASTEXITCODE) { throw "cmake build failed" }

# 2. Self-contained publish: runs on any Windows without installing the .NET runtime.
if (Test-Path dist\windows-x64) { Remove-Item dist\windows-x64 -Recurse -Force }
dotnet publish src/Atari800.NET -c Release -r win-x64 --self-contained true -o dist\windows-x64
if ($LASTEXITCODE) { throw "dotnet publish failed" }

Compress-Archive -Path dist\windows-x64 -DestinationPath dist\windows-x64.zip -Force
Write-Host "OK: dist\windows-x64\ and dist\windows-x64.zip (win-x64 natives + Trainer/Rom/Palette/Keyboard, no native pdb)"
Write-Host "Run: dist\windows-x64\Atari800.NET.exe"
