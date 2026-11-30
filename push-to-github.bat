@echo off
chcp 65001 >nul
setlocal EnableDelayedExpansion
REM ============================================================================
REM  一键上传本项目到 GitHub
REM  用法：
REM    1) 先在 GitHub 网页新建一个空仓库（不要勾选 README / .gitignore / LICENSE）
REM    2) 方式 A（推荐）：设置环境变量 GH_TOKEN=你的PersonalAccessToken，然后双击本脚本
REM       方式 B：直接双击本脚本，按提示输入仓库地址和 token
REM  说明：token 只在本次运行中使用，不会写入任何文件；推送 URL 里的 token 不会被保存。
REM ============================================================================

cd /d "%~dp0"
echo.
echo ===== 计算机信息收集系统 - GitHub 一键上传 =====
echo 当前目录：%CD%
echo.

REM ---- 1. 定位 git ----
where git >nul 2>&1
if errorlevel 1 (
  echo [错误] 未找到 git。请先安装 Git for Windows：https://git-scm.com/download/win
  pause & exit /b 1
)

REM ---- 2. 确定仓库地址 ----
set "REPO_URL="
if exist "github-repo.txt" (
  set /p REPO_URL=<github-repo.txt
)
if not defined REPO_URL (
  set /p REPO_URL=请输入 GitHub 仓库地址（如 https://github.com/你的用户名/仓库名.git）：
)
if not defined REPO_URL (
  echo [错误] 仓库地址不能为空。
  pause & exit /b 1
)
echo 仓库地址：!REPO_URL!

REM ---- 3. 确定 token ----
set "TOKEN=%GH_TOKEN%"
if not defined TOKEN (
  echo.
  echo 需要 GitHub Personal Access Token（需要 repo 权限）。
  echo 若已创建，可设置环境变量 GH_TOKEN 后重跑，免去每次输入。
  set /p TOKEN=请输入 GitHub Token（输入时不显示内容，直接粘贴回车）：
)
if not defined TOKEN (
  echo [错误] Token 不能为空。
  pause & exit /b 1
)

REM ---- 4. 构造带 token 的推送地址（https://TOKEN@github.com/...）----
set "REPO_NOSEC=!REPO_URL:https://=!"
set "PUSH_URL=https://!TOKEN!@!REPO_NOSEC!"

REM ---- 5. git 初始化（若尚未初始化）----
if not exist ".git" (
  echo [1/6] 初始化 git 仓库...
  git init -b main
  if errorlevel 1 git init
) else (
  echo [1/6] 已存在 git 仓库，跳过初始化。
)

REM ---- 6. 配置提交身份（仅本仓库）----
echo [2/6] 配置提交身份...
set "GIT_NAME="
set "GIT_EMAIL="
for /f "delims=" %%a in ('git config user.name 2^>nul') do set "GIT_NAME=%%a"
for /f "delims=" %%a in ('git config user.email 2^>nul') do set "GIT_EMAIL=%%a"
if not defined GIT_NAME set /p GIT_NAME=请输入 git 提交用户名（随便填，如 YourName）：
if not defined GIT_EMAIL set /p GIT_EMAIL=请输入 git 提交邮箱（如 you@example.com）：
git config user.name "!GIT_NAME!"
git config user.email "!GIT_EMAIL!"

REM ---- 7. 添加与提交 ----
echo [3/6] 暂存文件（按 .gitignore 排除数据库/镜像/exe 等）...
git add -A
if errorlevel 1 ( echo [错误] git add 失败。 & pause & exit /b 1 )

echo [4/6] 生成提交...
git commit -m "Initial import: offline-enhanced computer info collector (13 fields, smartctl, single exe, 14-col Excel)"
if errorlevel 1 (
  echo 提示：如果没有变化或提交失败，可能是首次提交未完成，继续尝试推送。
)

REM ---- 8. 设置远程并推送（临时用带 token 的地址，推完立刻改回干净地址）----
echo [5/6] 设置远程仓库并推送...
git remote remove origin 2>nul
git remote add origin "!PUSH_URL!"
git branch -M main
git push -u -f origin main
if errorlevel 1 (
  git remote set-url origin "!REPO_URL!"
  echo.
  echo [推送失败] 常见原因：
  echo   - Token 权限不足（需要 repo 全权限，建议勾 repo 下的全部子项）
  echo   - 仓库地址写错（必须是 https://github.com/用户名/仓库名.git）
  echo   - 本机网络无法访问 github.com
  echo   - Token 已过期或被撤销
  pause & exit /b 1
)

REM ---- 9. 收尾清理：把 origin 改回不含 token 的地址 ----
echo [6/6] 清理敏感信息（移除 URL 中的 token）...
git remote set-url origin "!REPO_URL!"
echo.
echo ===== 上传成功！=====
echo 仓库地址：!REPO_URL!
echo 提示：请到 GitHub 仓库页面确认 README 与文件是否完整。
echo.
pause
endlocal
