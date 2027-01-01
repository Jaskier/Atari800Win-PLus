#!/usr/bin/env bash
# Build the Ubuntu (linux-x64) version of Atari800.NET. Run inside Ubuntu/WSL:
#   wsl ./build-ubuntu.sh
# Output: dist/ubuntu-x64/ (framework-dependent folder) and dist/ubuntu-x64.tar.gz
set -euo pipefail
cd "$(dirname "$0")"

# 1. Native emulator shim -> src/native/Build-linux/liba800net.so
#    (separate dir: src/native/Build holds the Windows CMake cache).
cmake -S src/native -B src/native/Build-linux -DCMAKE_BUILD_TYPE=Release
cmake --build src/native/Build-linux -j

# 2. Self-contained publish: runs on stock Ubuntu without installing the .NET runtime.
rm -rf dist/ubuntu-x64
dotnet publish src/Atari800.NET -c Release -r linux-x64 --self-contained true -o dist/ubuntu-x64

tar -czf dist/ubuntu-x64.tar.gz -C dist ubuntu-x64
echo "OK: dist/ubuntu-x64/ and dist/ubuntu-x64.tar.gz (linux-x64 natives + Trainer/Rom/Palette/Keyboard, no native pdb)"
echo "Run: dist/ubuntu-x64/Atari800.NET"
