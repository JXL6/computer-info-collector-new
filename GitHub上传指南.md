# GitHub 上传指南（一键脚本 + 手动 + 插件方案）

本指南讲三件事：**如何把项目传到 GitHub**、**一键脚本怎么用**、**有哪些插件/工具可以替代**。

---

## 一键方案（推荐，脚本已备好）

项目根目录已放置 [`push-to-github.bat`](push-to-github.bat)，它会自动完成：`git init` → `git add` → `git commit` → `git push`，并在推送后清除 URL 里的 token。

### 前置准备（只需做一次）

**第 1 步：在 GitHub 网页新建空仓库**

1. 打开 <https://github.com/new>
2. Repository name 填例如 `computer-info-collector-offline`
3. **不要**勾选 "Add a README file" / ".gitignore" / "license"（保持空仓库，否则首次推送会冲突）
4. 点 Create repository
5. 复制仓库地址，形如 `https://github.com/你的用户名/computer-info-collector-offline.git`

**第 2 步：创建 Personal Access Token（PAT）**

1. 打开 <https://github.com/settings/tokens>
2. Generate new token → **Generate new token (classic)**
3. Note 填个名字如 `upload-collector`
4. Expiration 选 90 days 或 No expiration
5. 权限勾选 **`repo`**（把下面所有子项都勾上），其余不用管
6. 点 Generate token，**立即复制**那串 `ghp_...` 字符串（只显示一次）

> 这就是"一键上传"必需的凭证。GitHub 从 2021 年起已禁止用账号密码推送，只能用 token。

### 上传

**方式 A — 设置环境变量（推荐，token 不用每次输入）**

在当前目录打开 PowerShell 或 CMD：

```powershell
$env:GH_TOKEN = "ghp_你的token"
.\push-to-github.bat
```

**方式 B — 直接双击 `push-to-github.bat`**

脚本会依次提示：
1. 仓库地址（也可提前把它写进同目录的 `github-repo.txt`，一行一个地址，脚本会自动读取）
2. git 提交用户名（随便填，如 `YourName`）
3. git 提交邮箱（如 `you@example.com`）
4. GitHub Token（粘贴刚才的 `ghp_...`）

看到 `===== 上传成功！=====` 即完成，去 GitHub 仓库页面确认文件。

---

## 手动方案（不想用脚本时）

在**项目目录**（`.`）打开 Git Bash 或 PowerShell，逐条执行：

```bash
git init -b main
git config user.name "YourName"
git config user.email "you@example.com"
git add -A
git commit -m "Initial import: offline-enhanced computer info collector"

# 推送（把下面地址换成你自己的，ghp_xxx 换成 token）
git remote add origin https://github.com/你的用户名/仓库名.git
git push -u -f origin main
```

> 推送时若弹登录框，用户名填 GitHub 用户名，密码栏**粘贴 token**（不是账号密码）。

**以后再更新代码**，只需：

```bash
git add -A
git commit -m "说明这次改了什么"
git push
```

---

## 插件 / 图形化工具方案

如果你不想碰命令行，这些工具可以点点鼠标就上传（本质仍是 git + token）：

| 工具 | 平台 | 适合 | 说明 |
|---|---|---|---|
| **GitHub Desktop** | Win/Mac | 新手最推荐 | 官网 desktop.github.com 下载安装 → 登录 GitHub → File → Add local repository 选项目目录 → 填 Commit message → Publish repository，全程图形界面，token 由登录流程自动处理 |
| **VS Code 内置 Git** | Win/Mac/Linux | 已在用 VS Code | 打开项目文件夹 → 左侧源代码管理图标 → 填提交信息 → 点 ✓ → 点「发布到 GitHub」，首次会引导登录 |
| ** TortoiseGit** | Windows | 习惯右键菜单 | 安装后右键项目目录 → Git Sync… 推送；需先配 token |
| **GitKraken** | Win/Mac/Linux | 界面漂亮 | 免费个人版够用，登录 GitHub 后可图形化推送 |

**最省事的路径**：装 **GitHub Desktop**，登录你的 GitHub 账号，Add 这个目录，点 Publish。它会自动处理 token，不用手动创建 PAT，也不用记命令。

---

## 上传前必读：隐私与安全检查

本项目采集的是**员工电脑的硬件和软件信息**，且当前采集器里写死了内网地址。上传公开仓库前请逐项确认：

- [ ] `data.db` / `data.db-wal` / `data.db-shm`（真实上报数据）—— 已在 `.gitignore` 排除，确认 `git status` 里没有它们
- [ ] `computer-info-collector.tar`（65MB 镜像）、`交付包.zip`（65MB）—— 已排除
- [ ] `公共\collect.exe`、任何 `*.exe` —— 已排除（源码 `collect.cs` 会上传，exe 需使用者自行编译）
- [ ] `collector-src/collect.cs` 第 45 行 `DefaultServerUrl = "http://<服务器IP>:3000"` —— **建议改成占位地址**如 `http://<你的服务器IP>:3000` 或留空，避免暴露内网拓扑
- [ ] 文档里的内网 IP、机器名（<服务器主机名>）、端口（<飞牛管理端口>）—— 已在公开文档中保留为示例，如介意可脱敏
- [ ] 任何 token、密码、SSH 私钥 —— 不要提交；`deploy/key/` 已排除

可以用以下命令预览将要上传的文件，确认无敏感内容：

```bash
git add -A
git status            # 查看将提交的文件清单
git diff --cached --stat   # 查看文件数量与大小
```

> 若仓库设为 **Public**，任何人都能看到源码并下载采集器。若只给公司内部用，建议建 **Private** 仓库。
