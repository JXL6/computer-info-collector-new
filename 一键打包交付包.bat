@echo off
chcp 65001 >nul
REM ============================================================
REM 镜像构建完成后运行本脚本，把离线部署所需文件打包成 zip
REM 产物：交付包.zip（拷到内网飞牛OS 即可复现）
REM ============================================================
setlocal
cd /d "%~dp0"

echo [1/5] 检查镜像 tar 是否已构建...
if not exist "computer-info-collector.tar" (
  echo [错误] 找不到 computer-info-collector.tar。
  echo        请先运行 build-offline.bat 构建镜像，再运行本脚本。
  pause
  exit /b 1
)

echo [2/5] 创建交付包目录...
if exist "交付包" rmdir /s /q "交付包"
mkdir "交付包"

echo [3/5] 收集文件...
copy /y "computer-info-collector.tar"       "交付包\" >nul
copy /y "内网部署说明.md"                    "交付包\" >nul
copy /y "飞牛OS-首次安装与离线部署完全指南.md" "交付包\" >nul
if exist "public\collect.exe" copy /y "public\collect.exe" "交付包\collect.exe（备用独立副本）" >nul

echo [4/5] 压缩为 交付包.zip...
if exist "交付包.zip" del /q "交付包.zip"
powershell -NoProfile -Command "Compress-Archive -Path '交付包\*' -DestinationPath '交付包.zip' -Force"
if errorlevel 1 (
  echo [错误] 压缩失败。请确认系统自带 PowerShell 5.0 以上。
  pause
  exit /b 1
)

echo [5/5] 完成！
for %%F in (交付包.zip) do echo 产物：交付包.zip（%%~zF 字节）
echo 里面有：
echo   - computer-info-collector.tar（镜像，核心）
echo   - 内网部署说明.md
echo   - 飞牛OS-首次安装与离线部署完全指南.md
echo   - collect.exe（备用独立副本）
echo.
echo 把 交付包.zip 拷到内网，解压后按指南 §7~§9 操作即可。
pause
endlocal
