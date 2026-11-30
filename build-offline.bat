@echo off
chcp 65001 >nul
REM ============================================================
REM 准备机一键构建脚本（需已安装 Docker Desktop 较新版本且能联网）
REM 用法：双击本文件或在命令行运行 build-offline.bat
REM 产物：computer-info-collector.tar （拷到内网服务器 docker load 用）
REM ============================================================
setlocal
cd /d "%~dp0"

echo [1/5] 检查 Docker 是否可用...
docker --version >nul 2>&1
if errorlevel 1 (
  echo [错误] 找不到 docker 命令。请确认 Docker Desktop 已安装并启动，
  echo        且安装目录已加入 PATH（默认 C:\Program Files\Docker\Docker\resources\bin）。
  pause
  exit /b 1
)

echo [2/5] 确认构建产物就位...
if not exist "public\collect.exe" (
  echo [错误] public\collect.exe 不存在。请先编译采集器：
  echo   csc /nologo /platform:x86 /r:System.Management.dll /out:public\collect.exe collector-src\collect.cs
  pause
  exit /b 1
)

echo [3/5] 构建镜像（请在 Docker Desktop 设置里确认使用 BuildKit 或经典构建器均可）...
docker build -t computer-info-collector:offline .
if errorlevel 1 (
  echo [错误] 构建失败。常见原因：无法拉取 node:20-alpine 基础镜像，
  echo        或 npm install 下载依赖失败。请检查准备机网络。
  pause
  exit /b 1
)

echo [4/5] 导出镜像为 tar...
docker save -o computer-info-collector.tar computer-info-collector:offline
if errorlevel 1 (
  echo [错误] 导出失败。
  pause
  exit /b 1
)

echo [5/5] 完成！
for %%F in (computer-info-collector.tar) do echo 产物大小：%%~zF 字节
echo 请把 computer-info-collector.tar 拷到内网服务器，按下面步骤操作：
echo   docker load -i computer-info-collector.tar
echo   docker run -d --name collector -p 3000:3000 -v ./data:/app/data -e TZ=Asia/Shanghai --restart unless-stopped computer-info-collector:offline
echo   （注意镜像名与 save 时一致：computer-info-collector:offline）
pause
endlocal
