# 计算机信息收集系统（内网离线增强版）

> 员工电脑**双击一个 exe**即可自动采集硬件/系统/软件信息并上报；管理员在网页后台查看**全部 13 项字段**、按条件筛选、导出**固定 14 列顺序**的 Excel。
> 服务端为 Node.js + SQLite + 原生 HTML/JS，可单机 Docker 部署，也可完全离线部署在内网 NAS / Server 上。

本项目基于 [tg2651/computer-info-collector](https://github.com/tg2651/computer-info-collector)（Apache-2.0）二次开发，主要增强了采集字段、硬盘物理序列号、单文件免输入运行和导出格式。

---

## 一、它解决什么问题

企业 IT 资产盘点时，需要收集每台电脑的：**计算机名、负责人、部门、硬盘序列号、IP、MAC、操作系统及安装日期、主板、CPU、内存、硬盘、显卡、显示器型号**。

纯网页（浏览器 JS）无法读取本地硬件，所以采用「本地采集器 → HTTP 上报 → 网页登记/后台查看」的架构：

- **员工侧**：从内网网页下载 `collect.exe`，双击运行 → 自动采集并上报 → 自动弹出浏览器填「姓名 + 部门」→ 提交完成。
- **IT 侧**：登录 `/admin` 后台，列表页直接看到全部字段（无需逐条点「详情」），一键导出 Excel。

---

## 二、核心特性（相对上游的增强）

| 特性 | 说明 |
|---|---|
| 13 项字段齐全 | 新增系统安装日期、主板厂商/型号、显卡、显示器型号、硬盘物理 SN（见下表） |
| 前台登记页全展示 | 员工登记页 `?id=<guid>` 直接显示所有采集信息，硬盘来源有「物理 / WMI」标注 |
| 后台列表全展示 | `/admin` 列表页直接显示 14 列，不必点开详情 |
| 硬盘物理 SN | 内嵌 smartctl，运行时释放到临时目录读取真实物理序列号；失败时回退清洗后的 WMI SN 并标注来源 |
| 单 exe 开箱即用 | 服务器地址无需编译进 exe：网页下载自动推断 / 同目录 `server.txt` / 首次交互输入三选一 |
| MOTW 自动推断 | 从浏览器下载的 exe 带 Zone.Identifier，自动推断下载来源作为服务器地址，员工双击即用 |
| 固定 14 列导出 | Excel 表头顺序：计算机名、负责人、部门、硬盘序列号、IP地址、MAC地址、操作系统、系统安装日期、主板型号、CPU、内存、硬盘、显卡、显示器型号 |
| 强容错 WMI 读取 | 所有属性读取统一走安全函数，某机型缺少字段（如 `ConfiguredClockSpeed`、`ProductCodeID`）时不再崩溃 |

### 字段对照表

| # | 需求字段 | 采集来源 / 上报字段 |
|---|---|---|
| 1 | 计算机名 | `Environment.MachineName` → `hostname` |
| 2 | 负责人 | 员工在登记页填写 → `user_name` |
| 3 | 部门 | 员工在登记页填写 → `department` |
| 4 | 硬盘序列号 | smartctl 物理 SN → `disks[].serial`，来源见 `serial_source` |
| 5 | IP 地址 | `Win32_NetworkAdapterConfiguration` → `network[].ip` |
| 6 | MAC 地址 | 同上 → `network[].mac` |
| 7 | 操作系统 | `Win32_OperatingSystem.Caption` → `os_version` |
| 8 | 系统安装日期 | `InstallDate` / 注册表 → `os_install_date` |
| 9 | 主板型号 | `Win32_BaseBoard` → `motherboard`（另含 `motherboard_serial`） |
| 10 | CPU | `Win32_Processor.Name` → `cpu` |
| 11 | 内存 | `Win32_PhysicalMemory` → `memory_total_gb` + `memory[]` 明细 |
| 12 | 硬盘 | `Win32_DiskDrive` → `disks[]`（型号/接口/容量/SN） |
| 13 | 显卡 | `Win32_VideoController` → `gpu` |
| 14 | 显示器型号 | `root\wmi` 的 `WmiMonitorID` → `monitor_model` |

> 负责人、部门由员工在网页表单填写，采集器自动部分为空是**设计如此**，不是缺失。

---

## 三、部署

### 方案 A：离线 Docker（内网无外网，推荐）

准备机（能上网）先构建镜像并导出：

```bat
:: 1. 确保 public\collect.exe 已编译（见「编译采集器」）
:: 2. 构建并导出
build-offline.bat
```

产物 `computer-info-collector.tar` 拷到内网服务器后：

```bash
docker load -i computer-info-collector.tar
mkdir -p ./data
docker run -d --name collector \
  -p 3000:3000 \
  -v $(pwd)/data:/app/data \
  -e TZ=Asia/Shanghai \
  --restart unless-stopped \
  computer-info-collector:offline
```

Windows PowerShell 下把卷路径换成宿主路径即可，例如：

```powershell
docker run -d --name collector `
  -p 3000:3000 `
  -v "${PWD}\data:/app/data" `
  -e TZ=Asia/Shanghai `
  --restart unless-stopped `
  computer-info-collector:offline
```

> 数据卷 `/app/data` 内部存 SQLite 数据库，务必挂载出来以便持久化与备份。

### 方案 B：在线 Docker Compose

```bash
docker compose up -d --build   # 从本仓库源码构建增强版镜像
```

compose 内容（仓库已附带，从本仓库源码构建，不依赖上游镜像）：

```yaml
services:
  collector:
    build: .
    image: computer-info-collector:local
    container_name: computer-info-collector
    ports:
      - "3000:3000"
    volumes:
      - ./data:/app/data
    environment:
      - TZ=Asia/Shanghai
    restart: unless-stopped
```

### 方案 C：裸机 Node.js（需 Node 20+）

```bash
npm install --omit=dev
node server.js
```

访问 `http://<IP>:3000/admin/login`，默认账号 **admin / admin123**，**登录后立即修改密码**。

---

## 四、员工如何使用

1. 浏览器打开 `http://<服务器IP>:3000/`，下载 `collect.exe`。
2. **双击运行**（无需输入地址，无需管理员权限）。
3. 程序自动采集 → 上报 → 打开浏览器登记页。
4. 在登记页填写「姓名」「部门」提交即可。

> **人员变更 / 硬件变更怎么办**：
> - **硬件变更**（换 CPU/内存/硬盘/显卡等）：员工重新双击 `collect.exe`，服务端自动更新同一条记录（差异记入"变更记录"），无需重新登记。
> - **使用人变更**：员工重新双击 `collect.exe` 打开登记页，会看到"已完成登记"提示，点其中的**「变更使用人 / 部门」**按钮，表单预填旧值，改成新姓名/部门提交即可覆盖（姓名/部门不会被硬件上报清空）。
> - 设备按**序列号 / 物理网卡 MAC** 识别（详见「核心特性」）；若换主板或网卡且机器无有效序列号，可能产生新记录，需在后台手动删旧。

> **服务器地址怎么定**（三选一，不用改代码）：
> 1. **推荐**：员工从 `http://<你的服务器IP>:3000/` 网页下载 `collect.exe` 再运行——浏览器会给 exe 打上 Mark-of-the-Web 标记，程序自动推断出下载地址作为服务器，双击即用。
> 2. **单发**：用 U 盘/IM 单独发 exe 时，在 exe 同目录放一个 `server.txt`，内容一行写 `http://<你的服务器IP>:3000`。
> 3. **交互**：以上都没有时，首次双击会提示输入一次地址，程序自动存为 `server.txt`，下次不再询问。
>
> 如需把地址彻底写死做成"真正零输入"，可改 `collector-src/collect.cs` 的 `DefaultServerUrl` 常量后重新编译（见「编译采集器」）。

批量静默分发（不改员工浏览器）：

```bat
collect.exe -NoOpen -NoPause
```

---

## 五、编译采集器（改服务器地址 / 重新构建时用）

本机需 .NET Framework 4（Win7+ 自带，`csc.exe` 位于 `C:\Windows\Microsoft.NET\Framework\v4.0.30319\`）：

```bat
:: 仓库已附带编译好的 public\collect.exe（内置 smartctl，通用无写死地址），通常直接用即可。
:: 只有需要改源码/写死地址时才重新编译。先准备 smartctl.exe 放在任意目录：
csc /nologo /platform:x86 /r:System.Management.dll ^
  /resource:"smartctl.exe,smartctlbin" ^
  /out:public\collect.exe ^
  collector-src\collect.cs
```

- `/resource:"smartctl.exe,smartctlbin"` 把 smartctl 内嵌进 exe，员工仍只拿到一个文件。
- 运行时程序把它释放到 `%TEMP%\cci-smartctl\smartctl.exe` 再调用。
- 仓库内的 `public\collect.exe` 是**通用版**：未写死任何服务器地址，按「四、员工如何使用」的三种方式定位服务器。如需写死，改 `collector-src/collect.cs` 的 `DefaultServerUrl` 常量后重编。

如果只改了 `server.js` / `admin.html` / `index.html`，可直接运行 `apply-patch.js` 把增强补丁打到上游源码上（仅适用于上游原版文件）。

---

## 六、后台与导出

| 路径 | 说明 |
|---|---|
| `/` | 员工下载引导页 / 登记页（`?id=<guid>`） |
| `/admin` | 后台列表，直接显示 14 列，免点详情 |
| `/admin/login` | 管理员登录 |
| `/admin/export` | 导出固定 14 列顺序的 `.xlsx` |
| `/api/info?id=<guid>` | 单条记录详情（无需登录，供登记页用） |
| `/api/records` | 记录列表（需登录） |

Excel 导出列顺序：

```
计算机名 | 负责人 | 部门 | 硬盘序列号 | IP地址 | MAC地址 | 操作系统 | 系统安装日期 | 主板型号 | CPU | 内存 | 硬盘 | 显卡 | 显示器型号
```

---

## 七、项目结构

```
.
├── server.js                 # 服务端：API + 鉴权 + SQLite + Excel 导出（已打补丁）
├── apply-patch.js            # 把服务端/后台补丁应用到上游原版源码
├── package.json / package-lock.json
├── public/
│   ├── index.html            # 员工登记页（全字段展示 + SN 来源标注）
│   ├── admin.html            # 后台列表（14 列直显）
│   ├── login.html
│   └── collect.exe           # 通用版单 exe（内置 smartctl，未写死地址）
├── collector-src/
│   ├── collect.cs            # 采集器源码（13 项字段 + 安全 WMI 读取 + MOTW + 内嵌资源）
│   └── collect-ui.cs         # 上游图形界面版源码（本增强版未使用）
├── collect.ps1 / collect.py  # 上游 PowerShell / Python 采集器（跨平台）
├── Dockerfile                # 两阶段构建 node:20-alpine
├── docker-compose.yml
└── build-offline.bat         # 准备机一键构建并导出 tar
```

---

## 八、安全与隐私说明

- 采集内容包含**主机名、MAC、硬盘序列号、软件清单**等识别信息，属于个人/组织敏感数据。部署前请按当地法规与公司制度履行告知与授权流程。
- 默认密码 `admin123` 仅用于首次登录，**上线前必须修改**。
- 默认走 HTTP，内网建议配合 HTTPS / 访问控制；不要把服务直接暴露到公网。
- `data/`（SQLite 数据库）含真实上报数据，**已加入 `.gitignore`，不要提交**。
- 提交到公开仓库前请检查：内网 IP、域名、账号、令牌、`server.txt`、`data.db`、镜像 tar、交付 zip 均已排除或已脱敏。

## 九、许可证与致谢

- 本项目主体基于上游 [computer-info-collector](https://github.com/tg2651/computer-info-collector)（Apache License 2.0），保留其许可证与署名。
- 增强版中的 `smartctl.exe` 来自 [smartmontools](https://www.smartmontools.org/)（GPL-2.0-or-later），作为独立工具资源内嵌调用。**若要把本仓库用于对外分发的商业/开源发布，请先自行评估 GPL 兼容性与合规要求**；本说明不构成法律意见。
- 内置 EXE 仅供合法资产盘点使用，使用者须自行承担合规责任。
