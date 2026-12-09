using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace XboxBatteryWidget
{
    /// <summary>
    /// DualSense（DS5）电量：XInput 看不到 PS5 手柄，这里直接枚举 HID 设备、
    /// 读输入报告，从报告里的电池字节解出电量与充电状态。
    ///
    /// 报告格式（hid-playstation 的实现）：
    ///   USB 报告 0x01（64 字节）：电池字节在 offset 53
    ///   BT  报告 0x31（78 字节）：电池字节在 offset 54
    ///   低 4 位 = 电量档位 0..10（0 空、10 满），高 4 位 = 0 放电 / 1 充电 / 2 满电
    /// </summary>
    internal static class DualSense
    {
        // 索尼的 USB 厂商号 + DualSense / DualSense Edge 的产品号。
        private const ushort SonyVendorId = 0x054C;
        private static readonly ushort[] ProductIds = new ushort[] { 0x0CE6, 0x0DF2 };

        public const int DefaultUsbBatteryOffset = 53;
        public const int DefaultBtBatteryOffset = 54;

        public static int UsbBatteryOffset = DefaultUsbBatteryOffset;
        public static int BtBatteryOffset = DefaultBtBatteryOffset;

        public sealed class Reading
        {
            public string Path;
            public string Name;
            public int Percent;
            public bool Charging;
            public bool Full;
            public bool Wireless;
            public DateTime LastSeenUtc;
        }

        /// <summary>解析一条输入报告；返回 false 表示不是 DualSense 的电池报告。</summary>
        public static bool TryParse(byte[] report, int length, out int percent, out bool charging, out bool full, out bool wireless)
        {
            percent = 0;
            charging = false;
            full = false;
            wireless = false;
            if (report == null || length < 6) return false;

            int offset;
            byte id = report[0];
            if (id == 0x01)
            {
                offset = UsbBatteryOffset;
                wireless = false;
            }
            else if (id == 0x31)
            {
                offset = BtBatteryOffset;
                wireless = true;
            }
            else
            {
                return false;
            }

            if (length <= offset) return false;

            byte battery = report[offset];
            int level = battery & 0x0F;
            int status = (battery >> 4) & 0x0F;
            if (level > 10) level = 10;

            percent = level * 10;
            charging = status == 1;
            full = status == 2;
            if (full) percent = 100;
            return true;
        }

        /// <summary>后台枚举 + 读取所有 DualSense，缓存最近一次读数。</summary>
        internal sealed class Manager : IDisposable
        {
            private readonly Dictionary<string, Worker> workers = new Dictionary<string, Worker>(StringComparer.OrdinalIgnoreCase);
            private readonly object sync = new object();
            private Thread scanner;
            private volatile bool running = true;

            public void Start()
            {
                scanner = new Thread(ScanLoop);
                scanner.IsBackground = true;
                scanner.Name = "ds5-scan";
                scanner.Start();
            }

            public List<Reading> Snapshot()
            {
                var result = new List<Reading>();
                lock (sync)
                {
                    var stale = new List<string>();
                    foreach (var pair in workers)
                    {
                        Worker w = pair.Value;
                        Reading r = w.Current;
                        if (r == null) continue;
                        if ((DateTime.UtcNow - r.LastSeenUtc).TotalSeconds > 6 || !w.Alive)
                        {
                            stale.Add(pair.Key);
                            continue;
                        }
                        var copy = new Reading();
                        copy.Path = r.Path;
                        copy.Name = r.Name;
                        copy.Percent = r.Percent;
                        copy.Charging = r.Charging;
                        copy.Full = r.Full;
                        copy.Wireless = r.Wireless;
                        copy.LastSeenUtc = r.LastSeenUtc;
                        result.Add(copy);
                    }
                    for (int i = 0; i < stale.Count; i++)
                    {
                        Worker w = workers[stale[i]];
                        workers.Remove(stale[i]);
                        w.Stop();
                    }
                }
                return result;
            }

            private void ScanLoop()
            {
                while (running)
                {
                    try
                    {
                        List<HidDevice> devices = Enumerate();
                        lock (sync)
                        {
                            for (int i = 0; i < devices.Count; i++)
                            {
                                HidDevice d = devices[i];
                                if (workers.ContainsKey(d.Path)) continue;
                                var w = new Worker(d);
                                workers[d.Path] = w;
                                w.Start();
                            }
                        }
                    }
                    catch
                    {
                    }
                    for (int i = 0; i < 20 && running; i++) Thread.Sleep(100);
                }
            }

            public void Dispose()
            {
                running = false;
                lock (sync)
                {
                    foreach (var pair in workers) pair.Value.Stop();
                    workers.Clear();
                }
            }
        }

        internal sealed class Worker
        {
            private readonly HidDevice device;
            private readonly Thread thread;
            private IntPtr handle = IntPtr.Zero;
            private volatile bool alive = true;
            private volatile bool stopping;

            public Worker(HidDevice d)
            {
                device = d;
                thread = new Thread(Loop);
                thread.IsBackground = true;
                thread.Name = "ds5-read";
            }

            public volatile Reading Current;
            public bool Alive { get { return alive; } }

            public void Start() { thread.Start(); }

            public void Stop()
            {
                stopping = true;
                IntPtr h = handle;
                if (h != IntPtr.Zero) NativeMethods.CancelIoEx(h, IntPtr.Zero);
                if (h != IntPtr.Zero) NativeMethods.CloseHandle(h);
            }

            private void Loop()
            {
                try
                {
                    handle = NativeMethods.CreateFile(device.Path,
                        NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                        NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                        IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    {
                        return;
                    }

                    int len = Math.Max(64, Math.Min(256, device.InputReportBytes));
                    byte[] buffer = new byte[len];
                    int read;

                    while (!stopping)
                    {
                        bool ok = NativeMethods.ReadFile(handle, buffer, buffer.Length, out read, IntPtr.Zero);
                        if (!ok || read <= 0)
                        {
                            break;
                        }

                        int percent;
                        bool charging;
                        bool full;
                        bool wireless;
                        if (TryParse(buffer, read, out percent, out charging, out full, out wireless))
                        {
                            var r = new Reading();
                            r.Path = device.Path;
                            r.Name = device.Name;
                            r.Percent = percent;
                            r.Charging = charging;
                            r.Full = full;
                            r.Wireless = wireless;
                            r.LastSeenUtc = DateTime.UtcNow;
                            Current = r;
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    alive = false;
                    IntPtr h = handle;
                    handle = IntPtr.Zero;
                    if (h != IntPtr.Zero && h != new IntPtr(-1)) NativeMethods.CloseHandle(h);
                }
            }
        }

        internal sealed class HidDevice
        {
            public string Path;
            public string Name;
            public ushort VendorId;
            public ushort ProductId;
            public int InputReportBytes;
        }

        /// <summary>枚举所有 Sony 的 HID 游戏手柄（Usage Page 1 / Usage 5）。</summary>
        internal static List<HidDevice> Enumerate()
        {
            var found = new List<HidDevice>();
            Guid hidGuid = Guid.Empty;
            NativeMethods.HidD_GetHidGuid(ref hidGuid);

            IntPtr set = NativeMethods.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return found;

            try
            {
                var data = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                data.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));

                for (uint i = 0; ; i++)
                {
                    if (!NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref data)) break;

                    int required;
                    NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required <= 0) continue;

                    IntPtr detail = Marshal.AllocHGlobal(required);
                    try
                    {
                        // SP_DEVICE_INTERFACE_DETAIL_DATA: cbSize + 变长字符串（x86 偏移 4、x64 也是 4）
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, detail, required, out required, IntPtr.Zero))
                            continue;

                        string path = Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        HidDevice d = Inspect(path);
                        if (d != null) found.Add(d);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }
            return found;
        }

        /// <summary>打开设备确认是 Sony 手柄并取输入报告长度；不是则返回 null。</summary>
        private static HidDevice Inspect(string path)
        {
            IntPtr handle = NativeMethods.CreateFile(path,
                NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return null;

            try
            {
                var attrs = new NativeMethods.HIDD_ATTRIBUTES();
                attrs.Size = Marshal.SizeOf(typeof(NativeMethods.HIDD_ATTRIBUTES));
                if (!NativeMethods.HidD_GetAttributes(handle, ref attrs)) return null;
                if (attrs.VendorID != SonyVendorId) return null;

                bool known = false;
                for (int i = 0; i < ProductIds.Length; i++)
                {
                    if (ProductIds[i] == attrs.ProductID) { known = true; break; }
                }
                if (!known) return null;

                IntPtr preparsed;
                if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsed)) return null;
                int usagePage, usage, inputBytes;
                try
                {
                    // HIDP_CAPS 的布局随版本略有差异，固定分配 256 字节后按固定偏移读，避免结构体踩内存。
                    IntPtr caps = Marshal.AllocHGlobal(256);
                    try
                    {
                        if (NativeMethods.HidP_GetCaps(preparsed, caps) != 0x110000) return null;
                        usage = Marshal.ReadInt16(caps, 0);
                        usagePage = Marshal.ReadInt16(caps, 2);
                        inputBytes = (ushort)Marshal.ReadInt16(caps, 4);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(caps);
                    }
                }
                finally
                {
                    NativeMethods.HidD_FreePreparsedData(preparsed);
                }

                if (usagePage != 0x01 || usage != 0x05) return null;

                var device = new HidDevice();
                device.Path = path;
                device.VendorId = attrs.VendorID;
                device.ProductId = attrs.ProductID;
                device.InputReportBytes = inputBytes > 0 ? inputBytes : 64;
                device.Name = ReadProductName(handle);
                if (string.IsNullOrEmpty(device.Name))
                {
                    device.Name = attrs.ProductID == 0x0DF2 ? "DualSense Edge" : "DualSense";
                }
                return device;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        private static string ReadProductName(IntPtr handle)
        {
            try
            {
                var sb = new StringBuilder(128);
                if (NativeMethods.HidD_GetProductString(handle, sb, sb.Capacity)) return sb.ToString();
            }
            catch
            {
            }
            return null;
        }
    }
}

namespace XboxBatteryWidget
{
    /// <summary>HID 诊断：--hid-selftest 验证解析逻辑，--hid-probe 抓真机报告。</summary>
    internal static class HidDiagnostics
    {
        private static string OutputPath
        {
            get { return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "XboxBatteryWidget.hid.txt"); }
        }

        private static void Emit(System.IO.StreamWriter w, string line)
        {
            Console.WriteLine(line);
            if (w != null) w.WriteLine(line);
        }

        public static bool SelfTest()
        {
            bool ok = true;
            System.IO.StreamWriter w = null;
            try
            {
                w = new System.IO.StreamWriter(OutputPath, false, Encoding.UTF8);
                SelfTestCore(w, ref ok);
                Emit(w, ok ? "SELFTEST PASS" : "SELFTEST FAIL");
            }
            catch (Exception ex)
            {
                Console.WriteLine("selftest error: " + ex.Message);
                ok = false;
            }
            finally
            {
                if (w != null) w.Dispose();
            }
            return ok;
        }

        private static void SelfTestCore(System.IO.StreamWriter w, ref bool ok)
        {
            int percent; bool charging, full, wireless;

            byte[] usb = new byte[64];
            usb[0] = 0x01;
            usb[DualSense.UsbBatteryOffset] = 0x06;      // 档位 6 / 放电
            bool r1 = DualSense.TryParse(usb, usb.Length, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "usb 60%", r1 && percent == 60 && !charging && !full && !wireless,
                r1 ? percent + "," + charging + "," + full + "," + wireless : "parse failed");

            byte[] bt = new byte[78];
            bt[0] = 0x31;
            bt[DualSense.BtBatteryOffset] = 0x17;        // 档位 7 / 充电
            bool r2 = DualSense.TryParse(bt, bt.Length, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "bt 70% charging", r2 && percent == 70 && charging && !full && wireless,
                r2 ? percent + "," + charging + "," + full + "," + wireless : "parse failed");

            bt[DualSense.BtBatteryOffset] = 0x2A;        // 档位 10 / 满电
            bool r3 = DualSense.TryParse(bt, bt.Length, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "bt full 100%", r3 && percent == 100 && full && !charging,
                r3 ? percent + "," + charging + "," + full : "parse failed");

            usb[DualSense.UsbBatteryOffset] = 0x0F;      // 档位越界 15 → 夹到 10
            bool r4 = DualSense.TryParse(usb, usb.Length, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "usb clamp 100%", r4 && percent == 100, r4 ? percent.ToString() : "parse failed");

            byte[] unknown = new byte[64];
            unknown[0] = 0x05;
            bool r5 = DualSense.TryParse(unknown, unknown.Length, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "unknown id rejected", !r5, r5.ToString());

            bool r6 = DualSense.TryParse(usb, 40, out percent, out charging, out full, out wireless);
            Check(w, ref ok, "short report rejected", !r6, r6.ToString());
        }

        private static void Check(System.IO.StreamWriter w, ref bool ok, string name, bool pass, string detail)
        {
            if (!pass) ok = false;
            Emit(w, (pass ? "  [ok]   " : "  [FAIL] ") + name + "  (" + detail + ")");
        }

        public static void Probe(int seconds)
        {
            System.IO.StreamWriter w = null;
            try
            {
                w = new System.IO.StreamWriter(OutputPath, false, Encoding.UTF8);
                Emit(w, "offsets: usb=" + DualSense.UsbBatteryOffset + " bt=" + DualSense.BtBatteryOffset);
                List<DualSense.HidDevice> devices = DualSense.Enumerate();
                Emit(w, "devices: " + devices.Count);
                for (int i = 0; i < devices.Count; i++)
                {
                    DualSense.HidDevice d = devices[i];
                    Emit(w, string.Format("  #{0} vid=0x{1:X4} pid=0x{2:X4} report={3} name={4}", i + 1, d.VendorId, d.ProductId, d.InputReportBytes, d.Name));
                    Emit(w, "      path=" + d.Path);
                    CaptureDevice(w, d, seconds);
                }
                Emit(w, "probe done");
            }
            catch (Exception ex)
            {
                Console.WriteLine("probe error: " + ex.Message);
            }
            finally
            {
                if (w != null) w.Dispose();
            }
        }

        private static void CaptureDevice(System.IO.StreamWriter w, DualSense.HidDevice device, int seconds)
        {
            IntPtr handle = NativeMethods.CreateFile(device.Path,
                NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                Emit(w, "      open failed (被其他程序独占？)");
                return;
            }

            try
            {
                int len = Math.Max(64, Math.Min(256, device.InputReportBytes));
                byte[] buffer = new byte[len];
                DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
                int captured = 0;
                while (captured < 3 && DateTime.UtcNow < deadline)
                {
                    int read;
                    if (!NativeMethods.ReadFile(handle, buffer, buffer.Length, out read, IntPtr.Zero) || read <= 0)
                    {
                        Emit(w, "      read ended");
                        return;
                    }

                    int percent; bool charging, full, wireless;
                    bool known = DualSense.TryParse(buffer, read, out percent, out charging, out full, out wireless);
                    Emit(w, string.Format("      report len={0} id=0x{1:X2} -> {2}", read, buffer[0],
                        known ? (percent + "% charging=" + charging + " full=" + full + " wireless=" + wireless) : "unknown id"));
                    Emit(w, "      hex: " + ToHex(buffer, Math.Min(read, 64)));
                    captured++;
                }
            }
            finally
            {
                NativeMethods.CancelIoEx(handle, IntPtr.Zero);
                NativeMethods.CloseHandle(handle);
            }
        }

        private static string ToHex(byte[] data, int length)
        {
            var sb = new StringBuilder(length * 3);
            for (int i = 0; i < length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[i].ToString("X2"));
            }
            return sb.ToString();
        }
    }
}