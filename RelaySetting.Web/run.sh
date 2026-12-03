#!/usr/bin/env bash
# 继电保护整定计算平台启动脚本（C# ASP.NET Core + 原生 JS 前端）
set -euo pipefail
cd "$(dirname "$0")"
echo "==> 构建并启动 RelaySetting.Web，访问 http://127.0.0.1:5180"
exec dotnet run --project RelaySetting.Web.csproj
