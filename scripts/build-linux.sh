#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet publish src/SflLauncher.App -c Release -r linux-x64 --self-contained true -o dist
echo "已输出到 ./dist/"
