# 飞牛OS（fnOS）VM 首次安装 + 本项目离线部署完全指南

> 面向第一次使用的你。从「在 Windows Server 2016 的 Hyper-V 里建虚拟机」开始，一路到「内网员工机打开网页上报数据」。
> 全程不需要你在命令行里凭空猜路径——每一步都写了怎么确认。

---

## 0. 先看清全景：谁负责什么

```
准备机（这台 Windows，明天装 Docker）
  └─ 构建镜像 → computer-info-collector.tar（约几十~一两百 MB）
                        │  U盘/共享文件夹拷贝
                        ▼
飞牛OS VM（Hyper-V 里的 Linux 虚拟机，专跑 Docker 服务）
  ├─ docker load -i computer-info-collector.tar
  ├─ docker run ...（映射 data 目录存数据库）
  └─ 提供 http://<飞牛IP>:3000/
                        │
        ┌───────────────┴───────────────┐
        ▼                               ▼
   员工机 Windows                   管理员你
   下载 collect.exe 跑一下          浏览器进 /admin 查数据、导 Excel
   填姓名+部门提交
```

**一句话分工**：Windows 准备机负责「造镜像」，飞牛OS VM 负责「跑服务」。飞牛 VM 不需要联网（离线也能跑）。

---

## 1. 开工前要准备的东西（清单）

| # | 东西 | 从哪来 | 状态 |
|---|------|--------|------|
| 1 | 飞牛OS ISO 镜像 | 官网 https://www.fnnas.com/ → 下载 → 产品/系统镜像 | 你要下载 |
| 2 | Windows Server 2016 上已启用 Hyper-V 角色 | 服务器管理器 → 添加角色 | 可能要启用+重启 |
| 3 | BIOS 里已开 **Intel VT-x / 虚拟化技术** | 开机进 BIOS 设置 | 你要确认 |
| 4 | 外部虚拟交换机（External vSwitch） | Hyper-V 管理器里建，桥接物理网卡 | 你要建 |
| 5 | `computer-info-collector.tar` | 准备机跑 `build-offline.bat` 产出 | 明天装好 Docker 后 |
| 6 | `collect.exe`（备用独立副本） | 本目录 `public\collect.exe` | ✅ 已备好 |
| 7 | 本目录的 `内网部署说明.md`、本文档 | 本目录 | ✅ 已备好 |

> **关于第 5 项**：如果飞牛 VM 本身能联网，可以跳过 tar，直接 SSH 上去 `docker build`（见 §5.2 可选路径）。但你的场景是内网离线，所以按「准备机制作 tar → 拷过去」走。

---

## 2. 第一步：开启虚拟化与 Hyper-V（在 Windows Server 2016 宿主机上）

### 2.1 确认 BIOS 虚拟化已开
重启服务器，进 BIOS（一般 `Del` / `F2`），找到类似 **Intel Virtualization Technology / VT-x / virtualization** 的选项，设为 **Enabled**，保存重启。

> 昨天在你另一台机器上查到 `VirtualizationFirmwareEnabled=False`（BIOS 没开）。Hyper-V 必须开这个，否则建 VM 时会报「处理器不支持虚拟化」。服务器若已开可跳过。

进系统后可用管理员 PowerShell 验证：

```powershell
(Get-CimProcessor).VirtualizationFirmwareEnabled
# 或
systeminfo | findstr /i "Hyper-V"
```

### 2.2 启用 Hyper-V 角色
1. 打开 **服务器管理器** → **添加角色和功能**。
2. 一路下一步，到「服务器角色」页勾选 **Hyper-V**。
3. 弹窗点「添加功能」，继续下一步。
4. 在「虚拟交换机」页**先不要选任何网卡**（我们后面手动建外部交换机更清楚）。
5. 安装完成后**重启服务器**。

或用管理员 PowerShell 一键装（装完仍要重启）：

```powershell
Install-WindowsFeature -Name Hyper-V -IncludeManagementTools -Restart
```

### 2.3 建「外部虚拟交换机」（关键！否则局域网访问不到）
1. 打开 **Hyper-V 管理器** → 右侧 **虚拟交换机管理器**。
2. 新建虚拟网络交换机 → 类型选 **外部** → 确定。
3. 名称填 `ExternalSwitch`（随意），**连接类型选「外部网络」**，勾选服务器那块**连着局域网的物理网卡**。
4. 确定，会短暂断网几秒，正常。

> 这一步的意义：VM 会像一台真实电脑一样从你的路由器拿 IP，员工机才能访问 `http://<VM的IP>:3000`。千万别用默认的 `Default Switch`（那是 NAT，外面访问不到）。

---

## 3. 第二步：创建飞牛OS 虚拟机（Hyper-V 向导逐页）

在 **Hyper-V 管理器** → 右侧 **新建 → 虚拟机**，按下面走：

| 向导页 | 怎么选 |
|--------|--------|
| 开始之前 | 直接下一步 |
| 指定名称和位置 | 名称 `fnOS`，勾选「将虚拟机文件存储在其他位置」可放 D 盘大容量目录 |
| 指定代次 | **选「第一代」**（兼容性最好，避免 UEFI/安全启动的麻烦） |
| 分配内存 | **2048 MB 起步，建议 4096 MB**；**去掉「对此虚拟机使用动态内存」勾选**（固定内存更稳） |
| 配置网络 | 连接到刚建的 **ExternalSwitch** |
| 连接虚拟硬盘 | 新建，名称 `fnOS-system.vhdx`，大小 **至少 40 GB**，存在单独目录 |
| 安装选项 | 选「从可启动的 ISO 镜像安装操作系统」→ 浏览选中下载的飞牛OS ISO |
| 完成 | 点完成 |

**可选但推荐**：再挂一块**独立数据盘** VHDX（比如 `fnOS-data.vhdx`，100GB+），后面 Docker 数据库和上传文件都放这块盘，系统盘坏了数据还在。建法：VM 设置 → SCSI 控制器 → 硬盘 → 添加。

**启动 VM**：在 Hyper-V 管理器里右键 `fnOS` → 启动 → 双击打开「虚拟机连接」窗口。

---

## 4. 第三步：飞牛OS 首次开机与初始化（Web 界面）

### 4.1 找到 VM 的 IP
飞牛OS 启动后，虚拟机连接窗口的**控制台会直接显示 IP 地址**（类似 `192.168.1.50`），记下来。

如果控制台看不到，去路由器后台的 DHCP 客户端列表里找名为 `fnOS` 的设备；或在你 Windows 上：

```powershell
arp -a | findstr /i "192.168"
# 对照 MAC 地址找（Hyper-V 的 MAC 以 00-15-5D 开头）
```

> 建议现在就去路由器给这台 VM 做 **DHCP 静态分配（IP 保留）**，或在飞牛OS 后台设静态 IP。IP 一变，`collect.exe` 记住的服务器地址就失效了。

### 4.2 Web 初始化
在你 Windows 浏览器打开：

```
http://<刚才记下的IP>:8000
```

（飞牛OS 管理界面默认端口 **8000**）

按向导走：
1. 创建管理员账号和密码（记住，后面 SSH 要用）。
2. 选择/创建存储池：把挂载的数据盘初始化为存储池（向导会引导）。
3. 完成后进入飞牛OS 桌面。

---

## 5. 第四步：在飞牛OS 上开启 SSH 并安装 Docker

### 5.1 开启 SSH
飞牛OS 桌面 → **设置（右上角/系统设置）** → 找到 **「SSH」或「终端」** 开关 → 打开。
- SSH 端口默认 **22**。
- 记下你的管理员账号密码。

### 5.2 安装 Docker
飞牛OS 桌面 → **应用中心（App Center）** → 搜索 **Docker** → 安装。
装完后，SSH 里就能用 `docker` 命令了。

### 5.3 从 Windows SSH 连上去验证
Windows 10/Server 2016 自带 OpenSSH 客户端。管理员 PowerShell：

```powershell
ssh 你的用户名@<飞牛IP>
# 例：ssh admin@192.168.1.50
# 首次连接输入 yes，再输密码
```

连上后执行：

```bash
docker --version
docker info | head -20
```

能输出版本号和服务信息就成功。

> 如果 `docker` 提示 `permission denied`，在命令前加 `sudo`（飞牛OS 管理员一般可直接用）。
>
> **如果飞牛 VM 能联网（可选捷径）**：把本目录整个拷到飞牛OS 上（见 §7 传输方式），SSH 进目录直接 `docker build -t computer-info-collector:offline .`，连 tar 都不用做。离线场景请跳过这条，按 §6 走 tar 路线。

---

## 6. 第五步：准备机制作镜像 tar（明天装好 Docker 后做）

这部分详细步骤见同目录的 **[明天部署速查.md](明天部署速查.md)**，核心三步：

```bat
cd /d .
build-offline.bat
```

产出 **`computer-info-collector.tar`**（就在本目录）。

构建时会联网拉 `node:20-alpine` 和 npm 依赖，第一次慢一点属正常。

> 还没装 Docker 的话，就先装 Docker Desktop 最新版，装完跑 `wsl --update` 再重启（这是昨天卡住的根因），`docker info` 能输出 Server 段就 OK。

---

## 7. 第六步：把 tar 文件送到飞牛OS（离线拷贝，三种方式选一）

假设 tar 在准备机 `D:\...\computer-info-collector-main\computer-info-collector.tar`。

### 方式 A：U 盘 / 移动硬盘（最直观，离线首选）
1. 把 `computer-info-collector.tar` 拷到 U 盘。
2. U 盘插到服务器（宿主机），在 Hyper-V 管理器 → VM 设置 → SCSI 控制器 → 添加硬盘 → 选「物理硬盘」指向 U 盘（或更简单：把 U 盘文件先拷到 Windows 共享文件夹，用方式 B）。
3. 更简单可靠的做法其实是方式 B ↓

### 方式 B：Windows 共享文件夹（SMB，推荐）
1. 在准备机建个文件夹 `D:\share`，把 `computer-info-collector.tar` 放进去，右键 → 属性 → 共享 → Everyone 读取。
2. 飞牛OS SSH 里挂载（把 IP 换成准备机 IP）：

```bash
sudo mkdir -p /mnt/prepare
sudo mount -t cifs //<准备机IP>/share /mnt/prepare -o username=你的Windows用户名,password=你的Windows密码
ls -lh /mnt/prepare/computer-info-collector.tar
```

3. 拷到飞牛OS 的数据目录（路径以 §8.1 查到的为准，下面示例 `/vol1/1000/docker-data/`）：

```bash
mkdir -p /vol1/1000/docker-data
cp /mnt/prepare/computer-info-collector.tar /vol1/1000/docker-data/
```

### 方式 C：飞牛OS 网页文件管理器上传
飞牛OS 桌面 → **文件管理** → 进入数据目录（如 `/vol1/1000/docker-data`）→ 上传按钮 → 选本地的 tar 文件上传。这个方式最省事，前提文件不算太大。

---

## 8. 第七步：在飞牛OS 上部署（核心命令，逐行解释）

### 8.1 先确认数据目录的真实路径
飞牛OS 的数据一般挂在 `/vol1/<数字>/<用户名>` 下。SSH 里查：

```bash
ls /vol1                 # 看有哪些卷
df -h                    # 看挂载点，找你那块数据盘对应的 /vol1/xxx
```

假设查到是 `/vol1/1000`，后面示例用 `/vol1/1000/docker-data/collector`。**请把示例里的路径替换成你实际查到的路径**。

### 8.2 导入镜像

```bash
cd /vol1/1000/docker-data
docker load -i computer-info-collector.tar
```

看到一列 `Loaded image: computer-info-collector:offline` 就成功。确认：

```bash
docker images | grep computer-info-collector
```

### 8.3 启动容器（一行命令，复制时把 IP/路径换成你的）

```bash
mkdir -p /vol1/1000/docker-data/collector

docker run -d --name collector \
  -p 3000:3000 \
  -v /vol1/1000/docker-data/collector:/app/data \
  -e TZ=Asia/Shanghai \
  --restart unless-stopped \
  computer-info-collector:offline
```

**每行是什么意思**（第一次用，建议看懂）：
- `-d`：后台运行。
- `--name collector`：容器起名叫 collector，以后 `docker stop collector` 好操作。
- `-p 3000:3000`：把容器的 3000 端口映射到飞牛OS 的 3000 端口，员工访问 `http://<飞牛IP>:3000`。
- `-v /vol1/1000/docker-data/collector:/app/data`：把容器内的数据目录映射到飞牛OS 硬盘，**数据库就存在宿主机这个目录里**，容器删了数据不丢。
- `-e TZ=Asia/Shanghai`：时区设上海，时间显示对。
- `--restart unless-stopped`：飞牛OS 重启后容器自动拉起。

> 若 3000 端口被飞牛OS 其他服务占了，把 `-p 3000:3000` 改成 `-p 3001:3000`（容器里的 3000 不要动），然后员工访问 `http://<飞牛IP>:3001`。

### 8.4 验证服务

```bash
docker ps              # 看 collector 状态是 Up
docker logs collector  # 看启动日志，无报错
```

浏览器打开：
- 管理后台：`http://<飞牛IP>:3000/admin` → 默认账号 `admin` / `admin123`，**登录后立刻改密码**
- 采集器下载：`http://<飞牛IP>:3000/collect.exe` → 能下载说明文件已进镜像
- 员工登记页：`http://<飞牛IP>:3000/`

> 如果打不开：检查飞牛OS 防火墙是否拦了 3000 端口——SSH 里执行 `sudo ufw status`，若启用则 `sudo ufw allow 3000/tcp`；再确认 Hyper-V 外部交换机选对了网卡、VM IP 和浏览器访问的 IP 一致。

---

## 9. 第八步：员工机上报流程（验证整条链路）

1. 在任意一台局域网 Windows 机上，浏览器打开 `http://<飞牛IP>:3000/`，点页面上的 **「Windows 采集器」** 下载 `collect.exe`。
2. **直接双击运行**即可（可能需要「以管理员身份运行」才能读全硬件信息）——采集器会自动从下载来源推断服务器地址，**不用填 IP、不用 server.txt**。
3. 采集器自动上报硬件信息，然后弹出登记页，填 **姓名 + 部门** 提交；登记页会完整显示全部采集信息供核对。
4. 你回到 `/admin` 后台，应能看到这条记录：**计算机名、负责人、部门、硬盘序列号、IP、MAC、操作系统及安装日期、主板、CPU、内存、硬盘、显卡、显示器型号** 13 项都在；可导出 Excel。

> 地址推断原理：从网页下载的 exe 带有「下载来源」标记（Mark-of-the-Web），采集器读取来源网址自动得到服务器地址。所以**必须从网页下载**，不要只把 exe 单独拷来拷去。离线单发时可把 `server.txt`（第一行写 `http://<飞牛IP>`）与 exe 放同一目录。
> 硬盘物理 SN：`collect.exe` 已内置 smartctl（内嵌资源），运行时自动释放到临时目录并使用，
> 员工仍只需双击一个 exe 即可取到真实物理序列号（页面标注"物理"）；个别机器取不到（如 RAID 卡）时回退到清洗后的 WMI 序列号并标注"WMI"，程序照常运行。
> Excel 导出表头固定顺序：计算机名、负责人、部门、硬盘序列号、IP地址、MAC地址、操作系统、系统安装日期、主板型号、CPU、内存、硬盘、显卡、显示器型号。

---

## 10. 备份与日常运维

```bash
docker stop collector          # 停
docker start collector         # 起
docker restart collector       # 重启
docker rm -f collector         # 删容器（数据在宿主机目录，不丢）
```

**备份数据库**：停容器后复制 `/vol1/1000/docker-data/collector/` 整个目录（里面有 `data.db`，WAL 模式下还有 `data.db-wal`、`data.db-shm`），拷到别处即可：

```bash
docker stop collector
cp -a /vol1/1000/docker-data/collector /vol1/1000/backup/collector-$(date +%F)
docker start collector
```

**升级镜像**：以后重新构建出新 tar 后，`docker load -i 新tar` → `docker stop collector` → `docker rm collector` → 按 §8.3 重新 `docker run`（数据卷指向同一目录，数据不丢）。

---

## 11. 打包交付脚本（等 tar 生成后跑）

同目录的 **[一键打包交付包.bat](一键打包交付包.bat)** 会把以下文件收进一个 `交付包` 文件夹并压成 zip：

- `computer-info-collector.tar`（镜像，核心）
- `内网部署说明.md`
- `飞牛OS-首次安装与离线部署完全指南.md`
- `collect.exe`（备用独立副本）

把 zip 拷到内网就能按本文档复现。**注意：脚本会检查 tar 是否存在，没构建前跑会提示你先构建。**

---

## 12. 第一次使用常见坑速查

| 现象 | 原因 | 解决 |
|------|------|------|
| Hyper-V 建 VM 报"处理器不支持虚拟化" | BIOS 没开 VT-x | 进 BIOS 开虚拟化（§2.1） |
| 局域网其他机器访问不到 `http://VMIP:3000` | 用了 Default Switch / NAT | 换外部虚拟交换机（§2.3） |
| 飞牛控制台看不到 IP | 没从路由器拿到地址 | 路由器 DHCP 列表找 fnOS；或设静态 IP |
| `docker info` 报连不上 | Docker 应用没装好 | 应用中心重装 Docker；重启飞牛 |
| `docker` 提示 permission denied | 用户不在 docker 组 | 命令前加 `sudo` |
| 浏览器打不开 3000 | 端口占用 / 防火墙 | 改 `-p 3001:3000`；`sudo ufw allow 3000/tcp` |
| `collect.exe` 上报失败 | 服务器地址填错或 IP 变了 | 删除同目录 `server.txt` 重跑 |
| 硬盘 SN 显示占位符(0000...) | 该机 smartctl 也读不到（罕见，多见于 RAID/特殊盘） | 程序自动回退 WMI 并标注"WMI"，属已知限制；正常盘均显示真实物理 SN |
| 容器起不来 `docker logs` 报错 | 数据卷路径写错 | 核对 §8.1 的实际路径 |

---

**最后**：部署过程中任何一步卡住，把报错原文复制回来发我，我按你的实际输出给你下一步命令——不用自己猜。
