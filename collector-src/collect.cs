// ==============================================================
//  Computer Info Collector (.NET edition)  —— 定制补丁版
//  Single-file collector for Windows where PowerShell is blocked.
//  Requires: .NET Framework 4.0+ (preinstalled on Win7+)
//
//  本版新增字段：
//    os_install_date   系统安装日期（WMI InstallDate，注册表兜底）
//    motherboard       主板厂商 + 型号
//    motherboard_serial 主板序列号
//    gpu               显卡型号（多显卡用 "; " 连接）
//    monitor_model     显示器型号（root\wmi WmiMonitorID，byte[] ASCII 解码）
//    disks[].serial    硬盘物理序列号（smartctl 优先，WMI 兜底）
//    disks[].serial_source   sn 来源：smartctl / wmi
//    disks[].serial_wmi      保留原始 WMI 序列号便于核对
//
//  Server URL configuration (priority order):
//    1) Command-line argument:  collect.exe http://192.168.1.100
//    2) server.txt next to collect.exe (first non-empty, non-# line)
//    3) Download source auto-detect (Mark-of-the-Web Zone.Identifier) —— 双击即用
//    4) Built-in DefaultServerUrl constant
//    5) First run prompts interactively and saves to server.txt
//
//  Other flags:
//    -NoOpen    Do not open the browser after reporting
//    -NoPause   Do not wait for Enter at the end
//
//  Build:
//    csc /nologo /platform:anycpu /r:System.Management.dll /out:collect.exe collect.cs
// ==============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

internal class Collector
{
    // 内置默认服务器地址：如果你的内网服务器 IP 固定，把下面改成实际地址即可真正"双击即用"。
    // 留空时，采集器会依次尝试：命令行参数 → server.txt → 下载来源(Mark-of-the-Web) → 交互输入。
    // 通用版默认不写死服务器地址（留空）。部署时任选其一：
    //   1) 把 exe 放到你的网页服务器供员工下载，双击时自动从下载来源推断地址；
    //   2) 在 exe 同目录放 server.txt，一行写你的服务器地址，如 http://192.168.1.10:3000；
    //   3) 双击后首次交互输入一次，程序自动存到 server.txt。
    // 如需"真正零输入"，可把这里改成你的固定地址后重新编译（见 README）。
    private const string DefaultServerUrl = "";

    private static string ServerUrl = "";
    private static bool NoPause = false;
    private static bool NoOpen = false;
    // null 表示尚未探测，"" 表示未找到
    private static string SmartctlPath = null;

    // .NET Framework 4.0 的 FileStream 无法直接打开 ADS，用 Win32 API 读取
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead, IntPtr lpOverlapped);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    private static int Main(string[] args)
    {
        foreach (string a in args)
        {
            string x = a.Trim();
            string low = x.ToLowerInvariant();
            if (low == "-nopause" || low == "--nopause") NoPause = true;
            else if (low == "-noopen" || low == "--noopen") NoOpen = true;
        }

        ServerUrl = ResolveServerUrl(args);
        if (ServerUrl.Length == 0)
        {
            Console.WriteLine("FAILED: No server address provided.");
            Console.WriteLine("Usage:");
            Console.WriteLine("  collect.exe http://your-server");
            Console.WriteLine("  collect.exe http://192.168.1.100:3000");
            Console.WriteLine("Or place the URL in a server.txt file next to collect.exe.");
            if (!NoPause) { Console.WriteLine("Press Enter to exit..."); try { Console.ReadLine(); } catch { } }
            return 1;
        }

        Console.WriteLine("==============================================");
        Console.WriteLine(" Computer Info Collector (patched)");
        Console.WriteLine(" Server: " + ServerUrl);
        Console.WriteLine("==============================================");
        try
        {
            Console.WriteLine("[1/4] Collecting system information...");

            ManagementObject cs = FirstWmi("SELECT * FROM Win32_ComputerSystem");
            ManagementObject os = FirstWmi("SELECT * FROM Win32_OperatingSystem");
            ManagementObject bios = FirstWmi("SELECT * FROM Win32_BIOS");
            // 组装机 BIOS 序列号常为空，主板（BaseBoard）的序列号更可靠
            ManagementObject board = FirstWmi("SELECT * FROM Win32_BaseBoard");
            ManagementObject cpu = FirstWmi("SELECT * FROM Win32_Processor");

            string hostname = Environment.MachineName;
            string brand = Str(cs, "Manufacturer");
            string model = Str(cs, "Model");
            string serial = PickSerial(Str(board, "SerialNumber"), Str(bios, "SerialNumber"));
            string loggedUser = Str(cs, "UserName");
            if (loggedUser.Length == 0) loggedUser = Environment.UserDomainName + "\\" + Environment.UserName;

            string deviceType = DetectDeviceType(cs);

            // ---- 主板厂商/型号/序列号 ----
            string motherboard = (Str(board, "Manufacturer") + " " + Str(board, "Product")).Trim();
            string motherboardSerial = Str(board, "SerialNumber").Trim();

            // ---- 系统安装日期 ----
            string installDate = "";
            try
            {
                object idv = Obj(os, "InstallDate");
                if (idv != null && idv.ToString().Length >= 8)
                    installDate = ManagementDateTimeConverter.ToDateTime(idv.ToString()).ToString("yyyy-MM-dd");
            }
            catch { }
            if (installDate.Length == 0) installDate = RegistryInstallDate();

            // ---- 显卡 ----
            List<string> gpus = new List<string>();
            try
            {
                foreach (ManagementObject g in new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController").Get())
                {
                    string n = Str(g, "Name");
                    if (n.Length > 0 && !gpus.Contains(n)) gpus.Add(n);
                }
            }
            catch { }
            string gpu = string.Join("; ", gpus.ToArray());

            // ---- 显示器型号 ----
            List<string> monitors = GetMonitorModels();
            string monitorModel = string.Join("; ", monitors.ToArray());

            string smartExe = FindSmartctl();
            Console.WriteLine("  smartctl: " + (smartExe.Length > 0 ? smartExe : "未找到（硬盘 SN 退回 WMI）"));

            // ---- Memory ----
            long memTotalBytes = 0;
            List<string> sticks = new List<string>();
            // 注意：部分系统 Win32_PhysicalMemory 没有 ConfiguredClockSpeed 字段，
            // 指定字段列表会抛 Invalid query 导致整个采集失败。用 SELECT * 再按需取值最稳。
            ManagementObjectCollection memColl = new ManagementObjectSearcher(
                "SELECT * FROM Win32_PhysicalMemory").Get();
            foreach (ManagementObject m in memColl)
            {
                long cap = ToLong(Obj(m, "Capacity"));
                memTotalBytes += cap;
                uint speed = ToUInt(Obj(m, "ConfiguredClockSpeed"));
                if (speed == 0) speed = ToUInt(Obj(m, "Speed"));
                sticks.Add("{"
                    + "\"slot\":" + J(Str(m, "DeviceLocator")) + ","
                    + "\"manufacturer\":" + J(Str(m, "Manufacturer")) + ","
                    + "\"partno\":" + J(Str(m, "PartNumber")) + ","
                    + "\"capacity_gb\":" + Math.Round(cap / 1073741824.0, 0).ToString(CultureInfo.InvariantCulture) + ","
                    + "\"speed\":" + J(speed.ToString())
                    + "}");
            }
            double memTotalGb = Math.Round(memTotalBytes / 1073741824.0, 2);

            // ---- Disks（物理 SN 优先走 smartctl）----
            List<string> disks = new List<string>();
            int diskCount = 0;
            ManagementObjectCollection diskColl = new ManagementObjectSearcher(
                "SELECT * FROM Win32_DiskDrive").Get();
            foreach (ManagementObject d in diskColl)
            {
                long size = ToLong(Obj(d, "Size"));
                diskCount++;
                string rawSn = Str(d, "SerialNumber").Trim();
                string wmiSn = CleanSerial(rawSn);
                string physicalSn = "";
                string snSource = "";

                int driveIndex = -1;
                string devId = Str(d, "DeviceID");
                int pos = devId.LastIndexOf("PHYSICALDRIVE", StringComparison.OrdinalIgnoreCase);
                if (pos >= 0)
                {
                    int.TryParse(devId.Substring(pos + "PHYSICALDRIVE".Length).Trim(), out driveIndex);
                }

                // 1) smartctl 优先：能拿到真实物理 SN
                if (driveIndex >= 0 && smartExe.Length > 0)
                {
                    string smartSn = CleanSerial(GetSmartSerial(smartExe, driveIndex));
                    if (smartSn.Length > 0)
                    {
                        physicalSn = smartSn;
                        snSource = "smartctl";
                    }
                }
                // 2) WMI Win32_DiskDrive（清洗后）
                if (physicalSn.Length == 0 && wmiSn.Length > 0)
                {
                    physicalSn = wmiSn;
                    snSource = "wmi";
                }
                // 3) Win32_PhysicalMedia 兜底
                if (driveIndex >= 0 && physicalSn.Length == 0)
                {
                    string pmSn = CleanSerial(GetPhysicalMediaSerial(driveIndex));
                    if (pmSn.Length > 0)
                    {
                        physicalSn = pmSn;
                        snSource = "wmi";
                    }
                }

                disks.Add("{"
                    + "\"model\":" + J(Str(d, "Model")) + ","
                    + "\"interface\":" + J(Str(d, "InterfaceType")) + ","
                    + "\"size_gb\":" + (size > 0 ? Math.Round(size / 1073741824.0, 0).ToString(CultureInfo.InvariantCulture) : "null") + ","
                    + "\"serial\":" + J(physicalSn) + ","
                    + "\"serial_source\":" + J(snSource) + ","
                    + "\"serial_wmi\":" + J(rawSn)
                    + "}");
            }

            // ---- Network ----
            List<string> nets = new List<string>();
            int netCount = 0;
            ManagementObjectCollection netColl = new ManagementObjectSearcher(
                "SELECT * FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE").Get();
            foreach (ManagementObject n in netColl)
            {
                string ipv4 = "";
                string[] ips = Obj(n, "IPAddress") as string[];
                if (ips != null)
                {
                    List<string> v4 = new List<string>();
                    foreach (string ip in ips)
                    {
                        if (IsIPv4(ip)) v4.Add(ip);
                    }
                    ipv4 = string.Join(", ", v4.ToArray());
                }
                netCount++;
                nets.Add("{"
                    + "\"name\":" + J(Str(n, "Description")) + ","
                    + "\"mac\":" + J(Str(n, "MACAddress")) + ","
                    + "\"ip\":" + J(ipv4)
                    + "}");
            }

            // ---- Software ----
            Console.WriteLine("[2/4] Collecting installed software list...");
            List<string[]> software = ReadSoftware();

            Console.WriteLine("[3/4] Found: " + sticks.Count + " memory stick(s), " + diskCount
                + " disk(s), " + netCount + " network adapter(s), " + software.Count + " software item(s).");

            // ---- Build JSON ----
            StringBuilder sb = new StringBuilder();
            sb.Append("{");
            sb.Append("\"hostname\":").Append(J(hostname)).Append(",");
            sb.Append("\"brand\":").Append(J(brand)).Append(",");
            sb.Append("\"model\":").Append(J(model)).Append(",");
            sb.Append("\"device_type\":").Append(J(deviceType)).Append(",");
            sb.Append("\"serial\":").Append(J(serial)).Append(",");
            sb.Append("\"os_version\":").Append(J(Str(os, "Caption"))).Append(",");
            sb.Append("\"os_build\":").Append(J(Str(os, "Version") + " (Build " + Str(os, "BuildNumber") + ")")).Append(",");
            sb.Append("\"os_install_date\":").Append(J(installDate)).Append(",");
            sb.Append("\"motherboard\":").Append(J(motherboard)).Append(",");
            sb.Append("\"motherboard_serial\":").Append(J(motherboardSerial)).Append(",");
            sb.Append("\"gpu\":").Append(J(gpu)).Append(",");
            sb.Append("\"monitor_model\":").Append(J(monitorModel)).Append(",");
            sb.Append("\"cpu\":").Append(J(Str(cpu, "Name"))).Append(",");
            sb.Append("\"logged_user\":").Append(J(loggedUser)).Append(",");
            sb.Append("\"memory_total_gb\":").Append(J(memTotalGb.ToString(CultureInfo.InvariantCulture))).Append(",");
            sb.Append("\"memory\":[").Append(string.Join(",", sticks.ToArray())).Append("],");
            sb.Append("\"disks\":[").Append(string.Join(",", disks.ToArray())).Append("],");
            sb.Append("\"network\":[").Append(string.Join(",", nets.ToArray())).Append("],");
            StringBuilder swJson = new StringBuilder();
            for (int i = 0; i < software.Count; i++)
            {
                if (i > 0) swJson.Append(",");
                swJson.Append("{\"name\":").Append(J(software[i][0]))
                      .Append(",\"version\":").Append(J(software[i][1]))
                      .Append(",\"publisher\":").Append(J(software[i][2])).Append("}");
            }
            sb.Append("\"software\":[").Append(swJson.ToString()).Append("]");
            sb.Append("}");

            Console.WriteLine("[4/4] Reporting to " + ServerUrl + " ...");
            string resp = HttpPost(ServerUrl + "/api/report", sb.ToString());

            string id = ExtractJsonString(resp, "id");
            if (resp.IndexOf("\"ok\":true") >= 0 && id.Length > 0)
            {
                string url = ServerUrl + "/?id=" + Uri.EscapeDataString(id);
                Console.WriteLine("");
                Console.WriteLine("SUCCESS! Record id: " + id);
                if (!NoOpen)
                {
                    Console.WriteLine("Opening registration page: " + url);
                    OpenRegistrationPage(url);
                }
                else
                {
                    Console.WriteLine("Silent mode (-NoOpen): browser not opened.");
                    Console.WriteLine("Registration page: " + url);
                }
            }
            else
            {
                throw new Exception("Unexpected server response: " + resp);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("");
            Console.WriteLine("FAILED: " + ex.Message);
            Console.WriteLine("Please check: 1) server address is correct  2) server is running  3) network/firewall allows this connection.");
            if (!NoPause) { Console.WriteLine("Press Enter to exit..."); try { Console.ReadLine(); } catch { } }
            return 1;
        }

        if (!NoPause) { Console.WriteLine("Press Enter to exit..."); try { Console.ReadLine(); } catch { } }
        return 0;
    }

    // ---------------- Server URL resolution ----------------
    // Priority: 1) command-line arg  2) built-in DefaultServerUrl (hardcoded for this deployment)
    //          3) server.txt next to exe  4) download source (Zone.Identifier)  5) interactive prompt
    private static string ResolveServerUrl(string[] args)
    {
        // 1) Command-line argument
        foreach (string a in args)
        {
            string x = a == null ? "" : a.Trim();
            if (x.Length == 0 || x.StartsWith("-")) continue;
            if (x.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                x.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return x.TrimEnd('/');
            }
        }

        // 2) Built-in default (filled for this deployment) — top priority so double-click just works
        if (DefaultServerUrl.Trim().Length > 0)
        {
            return DefaultServerUrl.Trim().TrimEnd('/');
        }

        // 3) server.txt next to the exe
        try
        {
            string cfg = Path.Combine(AppDir(), "server.txt");
            if (File.Exists(cfg))
            {
                foreach (string raw in File.ReadAllLines(cfg, Encoding.UTF8))
                {
                    string t = raw == null ? "" : raw.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        return t.TrimEnd('/');
                    }
                }
            }
        }
        catch { }

        // 4) Infer from download source (Mark-of-the-Web Zone.Identifier ADS)
        string motw = GetServerFromZoneIdentifier();
        if (motw.Length > 0)
        {
            Console.WriteLine("Server inferred from download source: " + motw);
            return motw;
        }

        // 5) Interactive prompt
        Console.WriteLine("Server address is not configured.");
        Console.WriteLine("Enter the server URL (e.g. http://192.168.1.100  or  http://your-server:3000).");
        Console.WriteLine("This will be saved to server.txt so you do not need to type it again.");
        Console.Write("> ");
        string input;
        try { input = Console.ReadLine(); } catch { input = null; }
        if (input == null) return "";
        input = input.Trim().TrimEnd('/');
        if (input.Length == 0) return "";
        if (!input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            input = "http://" + input;
        }

        // Save for next time
        try
        {
            string cfg = Path.Combine(AppDir(), "server.txt");
            File.WriteAllText(cfg, input + "\r\n# You can edit this line to change the server address.\r\n", Encoding.UTF8);
            Console.WriteLine("Saved to " + cfg);
            Console.WriteLine();
        }
        catch { }

        return input;
    }

    // 打开登记页：多重兜底，确保在各种浏览器关联状态下都能弹出。
    // 1) Process.Start(url) 走系统默认浏览器；2) 失败则用 rundll32 打开默认浏览器；
    // 3) 再失败直接用 cmd /c start。任何一步成功即停止。
    private static void OpenRegistrationPage(string url)
    {
        // 1) 默认关联
        try
        {
            Process p = Process.Start(new ProcessStartInfo(url));
            if (p != null) { Console.WriteLine("Browser opened (default association)."); return; }
        }
        catch (Exception e) { Console.WriteLine("  default browser failed: " + e.Message); }

        // 2) ShellExecute via explorer（脱离控制台，成功率更高）
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + url + "\"");
            psi.UseShellExecute = false;
            Process p = Process.Start(psi);
            if (p != null) { Console.WriteLine("Browser opened (explorer)."); return; }
        }
        catch (Exception e) { Console.WriteLine("  explorer failed: " + e.Message); }

        // 3) cmd /c start
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c start \"\" \"" + url + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process p = Process.Start(psi);
            if (p != null) { Console.WriteLine("Browser opened (cmd start)."); return; }
        }
        catch (Exception e) { Console.WriteLine("  cmd start failed: " + e.Message); }

        Console.WriteLine("Could not open browser automatically. Please copy this URL:");
        Console.WriteLine("  " + url);
    }

    private static string AppDir()
    {
        try
        {
            string p = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrEmpty(p)) return Path.GetDirectoryName(p);
        }
        catch { }
        return Environment.CurrentDirectory;
    }

    // ---------------- WMI helpers ----------------
    private static ManagementObject FirstWmi(string query)
    {
        try
        {
            foreach (ManagementObject o in new ManagementObjectSearcher(query).Get()) return o;
        }
        catch { }
        return null;
    }

    // 安全读取 WMI 属性：SELECT * 之后，某些机型根本没有某些字段，
    // 直接 mo[prop] 会抛 ManagementException "Not found"，必须在这里兜住。
    private static object Obj(ManagementObject mo, string prop)
    {
        if (mo == null) return null;
        try { return mo[prop]; }
        catch { return null; }
    }

    private static string Str(ManagementObject mo, string prop)
    {
        return StrObj(Obj(mo, prop));
    }

    private static string StrObj(object v)
    {
        if (v == null) return "";
        try { return v.ToString().Trim(); }
        catch { return ""; }
    }

    // 主板序列号优先，其次 BIOS 序列号；过滤常见的厂商占位值
    private static string PickSerial(string boardSerial, string biosSerial)
    {
        string[] bad = { "", "default string", "to be filled by o.e.m.", "none", "unknown",
            "not specified", "system serial number", "0", "n/a", "null", "invalid",
            "base board serial number", "123456789", "0123456789", "0000000000" };
        foreach (string raw in new string[] { boardSerial, biosSerial })
        {
            string t = (raw ?? "").Trim();
            if (t.Length == 0) continue;
            if (Array.IndexOf(bad, t.ToLowerInvariant()) >= 0) continue;
            return t;
        }
        return "";
    }

    private static long ToLong(object v)
    {
        if (v == null) return 0;
        try { return Convert.ToInt64(v); } catch { return 0; }
    }

    private static uint ToUInt(object v)
    {
        if (v == null) return 0;
        try { return Convert.ToUInt32(v); } catch { return 0; }
    }

    private static bool IsIPv4(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        string[] p = s.Split('.');
        if (p.Length != 4) return false;
        int n;
        foreach (string part in p)
        {
            if (part.Length == 0 || part.Length > 3) return false;
            if (!int.TryParse(part, out n) || n < 0 || n > 255) return false;
        }
        return true;
    }

    private static string DetectDeviceType(ManagementObject cs)
    {
        try
        {
            int[] laptopTypes = { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
            int pst = -1;
            object pv = Obj(cs, "PCSystemType");
            if (pv != null) pst = Convert.ToInt32(pv);

            List<int> chassis = new List<int>();
            foreach (ManagementObject enc in new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure").Get())
            {
                ushort[] cts = Obj(enc, "ChassisTypes") as ushort[];
                if (cts != null) foreach (ushort c in cts) chassis.Add((int)c);
            }

            if (pst == 2) return "Laptop";
            bool chassisLaptop = false;
            foreach (int c in chassis) foreach (int t in laptopTypes) if (c == t) chassisLaptop = true;
            if (pst == 1 && chassisLaptop) return "Laptop";
            if (pst == -1 && chassisLaptop) return "Laptop";
            return "Desktop";
        }
        catch { return "Desktop"; }
    }

    // ---------------- 新增：系统安装日期注册表兜底 ----------------
    private static string RegistryInstallDate()
    {
        try
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (k == null) return "";
                object v = k.GetValue("InstallDate");
                if (v == null) return "";
                long t;
                if (long.TryParse(v.ToString(), out t) && t > 0)
                {
                    return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                        .AddSeconds(t).ToLocalTime().ToString("yyyy-MM-dd");
                }
            }
        }
        catch { }
        return "";
    }

    // ---------------- 新增：显示器型号（root\wmi WmiMonitorID） ----------------
    private static List<string> GetMonitorModels()
    {
        List<string> result = new List<string>();
        try
        {
            // 注意：部分系统的 WmiMonitorID 类没有 ProductCodeID 字段，
            // 指定字段列表会报 Invalid query 导致整条查询失败。用 SELECT * 再按需取值最稳。
            ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                "root\\wmi", "SELECT * FROM WmiMonitorID");
            foreach (ManagementObject mo in searcher.Get())
            {
                string name = DecodeWmiByteArray(Obj(mo, "UserFriendlyName"));
                if (name.Length == 0) name = DecodeWmiByteArray(Obj(mo, "Manufacturer"));
                if (name.Length == 0) name = DecodeWmiByteArray(Obj(mo, "ProductCodeID"));
                if (name.Length > 0 && !result.Contains(name)) result.Add(name);
            }
        }
        catch { }
        return result;
    }

    // WMI 的 uint8 数组在 .NET 里通常是 ushort[]，也可能是 byte[]，两种都兼容
    private static string DecodeWmiByteArray(object v)
    {
        if (v == null) return "";
        StringBuilder sb = new StringBuilder();
        ushort[] ua = v as ushort[];
        if (ua != null)
        {
            foreach (ushort u in ua)
            {
                if (u == 0) break;
                if (u < 128) sb.Append((char)u);
            }
            return sb.ToString().Trim();
        }
        byte[] ba = v as byte[];
        if (ba != null)
        {
            foreach (byte b in ba)
            {
                if (b == 0) break;
                if (b < 128) sb.Append((char)b);
            }
            return sb.ToString().Trim();
        }
        return "";
    }

    // ---------------- 新增：smartctl 物理序列号 ----------------
    private static string FindSmartctl()
    {
        if (SmartctlPath != null) return SmartctlPath;

        // 优先：从内嵌资源释放 smartctl.exe 到临时目录（保持"单 exe"分发，员工无需额外文件）
        try
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "cci-smartctl");
            string tmpExe = Path.Combine(tmpDir, "smartctl.exe");
            if (!File.Exists(tmpExe) || new FileInfo(tmpExe).Length < 100000)
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (Stream rs = asm.GetManifestResourceStream("smartctlbin"))
                {
                    if (rs != null)
                    {
                        Directory.CreateDirectory(tmpDir);
                        using (FileStream fs = new FileStream(tmpExe, FileMode.Create, FileAccess.Write))
                        {
                            byte[] buf = new byte[81920];
                            int n;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                        }
                    }
                }
            }
            if (File.Exists(tmpExe) && new FileInfo(tmpExe).Length > 100000)
            {
                SmartctlPath = tmpExe;
                return tmpExe;
            }
        }
        catch { }

        string dir = AppDir();
        string[] candidates = new string[] {
            Path.Combine(dir, "smartctl.exe"),
            @"C:\Program Files\smartmontools\bin\smartctl.exe",
            @"C:\Program Files (x86)\smartmontools\bin\smartctl.exe"
        };
        foreach (string p in candidates)
        {
            if (File.Exists(p)) { SmartctlPath = p; return p; }
        }
        try
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string folder in pathEnv.Split(';'))
            {
                if (folder == null || folder.Trim().Length == 0) continue;
                string p = Path.Combine(folder.Trim(), "smartctl.exe");
                if (File.Exists(p)) { SmartctlPath = p; return p; }
            }
        }
        catch { }
        SmartctlPath = "";
        return "";
    }

    private static string GetSmartSerial(string exe, int driveIndex)
    {
        string letter = driveIndex < 26 ? ((char)('a' + driveIndex)).ToString() : "";
        // Windows 版 smartctl 两种设备名都试：\\.\PhysicalDriveN 与 /dev/sdN
        string[] devices = letter.Length > 0
            ? new string[] { @"\\.\PhysicalDrive" + driveIndex, "/dev/sd" + letter }
            : new string[] { @"\\.\PhysicalDrive" + driveIndex };
        foreach (string dev in devices)
        {
            string output = RunSmartctl(exe, "-i \"" + dev + "\"");
            if (output.Length == 0) continue;
            string sn = ParseSmartSerial(output);
            if (sn.Length > 0) return sn;
        }
        return "";
    }

    private static string RunSmartctl(string exe, string args)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(6000)) { try { p.Kill(); } catch { } }
                return output;
            }
        }
        catch { return ""; }
    }

    private static string ParseSmartSerial(string text)
    {
        string[] lines = text.Split(new char[] { '\r', '\n' });
        foreach (string line in lines)
        {
            string t = line.Trim();
            if (t.StartsWith("Serial Number:", StringComparison.OrdinalIgnoreCase))
            {
                string v = t.Substring("Serial Number:".Length).Trim();
                if (v.Length > 0) return v;
            }
        }
        return "";
    }

    // 清洗 WMI 序列号：去尾部点、识别全 0/下划线占位符（虚拟机常见）
    private static string CleanSerial(string raw)
    {
        string s = (raw ?? "").Trim().TrimEnd('.').Trim();
        if (s.Length == 0) return "";
        bool placeholder = true;
        foreach (char c in s)
        {
            if (c != '0' && c != '_' && c != ' ') { placeholder = false; break; }
        }
        if (placeholder) return "";
        return s;
    }

    // Win32_PhysicalMedia 兜底（部分机器 Win32_DiskDrive 为占位符时此接口有真值）
    private static string GetPhysicalMediaSerial(int driveIndex)
    {
        try
        {
            ManagementObjectCollection c = new ManagementObjectSearcher(
                "SELECT Tag, SerialNumber FROM Win32_PhysicalMedia").Get();
            string target = @"\\.\PHYSICALDRIVE" + driveIndex;
            foreach (ManagementObject o in c)
            {
                if (string.Equals(Str(o, "Tag"), target, StringComparison.OrdinalIgnoreCase))
                    return Str(o, "SerialNumber").Trim();
            }
        }
        catch { }
        return "";
    }

    // 从 Mark-of-the-Web 的 Zone.Identifier ADS 推断下载来源服务器地址，实现"下载后双击即用"
    private static string GetServerFromZoneIdentifier()
    {
        try
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            if (exe.Length == 0 || !File.Exists(exe)) return "";
            string ads = exe + ":Zone.Identifier";
            const uint GENERIC_READ = 0x80000000;
            const uint SHARE_ALL = 0x07;
            const uint OPEN_EXISTING = 3;
            IntPtr h = CreateFileW(ads, GENERIC_READ, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.ToInt64() < 0 || h.ToInt64() == -1) return "";
            try
            {
                byte[] buf = new byte[8192];
                uint read = 0;
                if (!ReadFile(h, buf, (uint)buf.Length, out read, IntPtr.Zero)) return "";
                string content = Encoding.Default.GetString(buf, 0, (int)read);
                string[] keys = { "HostUrl=", "ReferrerUrl=" };
                foreach (string line in content.Replace("\r", "\n").Split('\n'))
                {
                    string t = line.Trim();
                    foreach (string k in keys)
                    {
                        if (t.StartsWith(k, StringComparison.OrdinalIgnoreCase))
                        {
                            string v = t.Substring(k.Length).Trim();
                            Uri u;
                            if (Uri.TryCreate(v, UriKind.Absolute, out u) &&
                                (string.Equals(u.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(u.Scheme, "https", StringComparison.OrdinalIgnoreCase)))
                            {
                                return u.GetLeftPart(UriPartial.Authority);
                            }
                        }
                    }
                }
            }
            finally { CloseHandle(h); }
        }
        catch { }
        return "";
    }

    // ---------------- Software (registry) ----------------
    private static List<string[]> ReadSoftware()
    {
        List<string[]> list = new List<string[]>();
        HashSet<string> seen = new HashSet<string>();
        string sub = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        ReadUninstall(RegistryHive.LocalMachine, RegistryView.Registry64, sub, list, seen);
        ReadUninstall(RegistryHive.LocalMachine, RegistryView.Registry32, sub, list, seen);
        ReadUninstall(RegistryHive.CurrentUser, RegistryView.Default, sub, list, seen);
        list.Sort(delegate(string[] a, string[] b)
        {
            int c = string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            return string.Compare(a[1], b[1], StringComparison.OrdinalIgnoreCase);
        });
        return list;
    }

    private static void ReadUninstall(RegistryHive hive, RegistryView view, string sub,
        List<string[]> list, HashSet<string> seen)
    {
        try
        {
            using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey un = root.OpenSubKey(sub))
            {
                if (un == null) return;
                foreach (string name in un.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey k = un.OpenSubKey(name))
                        {
                            if (k == null) continue;
                            string dn = k.GetValue("DisplayName") as string;
                            if (string.IsNullOrWhiteSpace(dn)) continue;
                            object sc = k.GetValue("SystemComponent");
                            if (sc != null)
                            {
                                try { if (Convert.ToInt32(sc) == 1) continue; } catch { }
                            }
                            if (dn.StartsWith("KB", StringComparison.OrdinalIgnoreCase)) continue;
                            string ver = k.GetValue("DisplayVersion") as string;
                            string pub = k.GetValue("Publisher") as string;
                            if (ver == null) ver = "";
                            if (pub == null) pub = "";
                            string key = dn.Trim().ToLowerInvariant() + "|" + ver.Trim().ToLowerInvariant();
                            if (seen.Contains(key)) continue;
                            seen.Add(key);
                            list.Add(new string[] { dn.Trim(), ver.Trim(), pub.Trim() });
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    // ---------------- JSON / HTTP ----------------
    private static string J(string s)
    {
        if (s == null) s = "";
        StringBuilder sb = new StringBuilder("\"", s.Length + 2);
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(Convert.ToInt32(c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append("\"");
        return sb.ToString();
    }

    private static string HttpPost(string url, string json)
    {
        try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        req.Timeout = 30000;
        req.ReadWriteTimeout = 30000;
        byte[] data = Encoding.UTF8.GetBytes(json);
        req.ContentLength = data.Length;
        using (Stream rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (Stream st = resp.GetResponseStream())
        using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
            return sr.ReadToEnd();
    }

    private static string ExtractJsonString(string json, string key)
    {
        string pat = "\"" + key + "\":\"";
        int i = json.IndexOf(pat, StringComparison.Ordinal);
        if (i < 0) return "";
        int start = i + pat.Length;
        StringBuilder sb = new StringBuilder();
        for (int p = start; p < json.Length; p++)
        {
            char c = json[p];
            if (c == '\\' && p + 1 < json.Length) { sb.Append(json[p + 1]); p++; continue; }
            if (c == '"') break;
            sb.Append(c);
        }
        return sb.ToString();
    }
}
