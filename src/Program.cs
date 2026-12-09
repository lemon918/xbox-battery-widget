// Xbox 手柄电量悬浮窗 —— 一个无边框、始终置顶的 Windows 桌面小窗。
// 通过 XInput 读取 Xbox 手柄的电池状态（有线 / 碱性电池 / 充电电池 + 电量百分比），
// 固定在桌面右上角显示，可拖动、可切换置顶、可设置开机启动。
//
// 编译：csc /target:winexe /win32manifest:src\app.manifest /out:dist\XboxBatteryWidget.exe src\Program.cs
// 运行测试：XboxBatteryWidget.exe --demo 3:186:0   （模拟：类型:电量:手柄序号）
//           XboxBatteryWidget.exe --demo-off       （模拟未连接）

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Xbox 手柄电量")]
[assembly: AssemblyDescription("桌面右上角置顶显示的 Xbox 手柄电量小窗")]
[assembly: AssemblyProduct("XboxBatteryWidget")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace XboxBatteryWidget
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            StartupOptions options = StartupOptions.Parse(args);
            if (!string.IsNullOrEmpty(options.HidOffsets))
            {
                string[] pair = options.HidOffsets.Split(',');
                int usb, bt;
                if (pair.Length == 2 && int.TryParse(pair[0], out usb) && int.TryParse(pair[1], out bt))
                {
                    DualSense.UsbBatteryOffset = usb;
                    DualSense.BtBatteryOffset = bt;
                }
            }
            if (options.HidSelfTest)
            {
                Environment.ExitCode = HidDiagnostics.SelfTest() ? 0 : 1;
                return;
            }
            if (options.HidProbe)
            {
                HidDiagnostics.Probe(3);
                return;
            }
            if (options.SetStartup.HasValue)
            {
                // 安装/卸载脚本复用同一条注册表逻辑，避免两处实现走样。
                StartupRegistration.Set(options.SetStartup.Value);
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\XboxBatteryWidget.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    // 已经在运行：--unlock 通过标志文件让已有实例临时解锁，便于拖动/设置。
                    if (options.StartUnlocked) WidgetForm.RequestUnlock();
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new WidgetForm(options));
            }
        }
    }

    /// <summary>命令行开关，主要供本地调试与视觉验收。</summary>
    internal sealed class DemoController
    {
        public readonly byte Type;
        public readonly byte Level;
        public readonly int Index;

        public DemoController(byte type, byte level, int index)
        {
            Type = type;
            Level = level;
            Index = index;
        }
    }

    internal sealed class StartupOptions
    {
        public bool DemoOff;
        public bool DemoOn;
        public readonly List<DemoController> Demos = new List<DemoController>();
        public bool ResetPosition;
        public bool OpenMenuOnce;
        public bool? SetStartup;
        public bool Log;
        public string DumpPath;
        public bool? ForceDark;
        public int DpiOverride;
        public bool EnableTray = true;
        public bool StartUnlocked;
        public bool NoAdapt;
        public bool AboutOnce;
        public int? Opacity;
        public bool DemoDs5;
        public int DemoDs5Percent = 72;
        public bool HidSelfTest;
        public bool HidProbe;
        public string HidOffsets;

        public static StartupOptions Parse(string[] args)
        {
            var o = new StartupOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--log", StringComparison.OrdinalIgnoreCase))
                {
                    o.Log = true;
                }
                else if (string.Equals(a, "--unlock", StringComparison.OrdinalIgnoreCase))
                {
                    o.StartUnlocked = true;
                }
                else if (string.Equals(a, "--no-adapt", StringComparison.OrdinalIgnoreCase))
                {
                    o.NoAdapt = true;
                }
                else if (string.Equals(a, "--dump", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    o.DumpPath = args[++i];
                }
                else if (string.Equals(a, "--theme", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string t = args[++i];
                    if (string.Equals(t, "dark", StringComparison.OrdinalIgnoreCase)) o.ForceDark = true;
                    else if (string.Equals(t, "light", StringComparison.OrdinalIgnoreCase)) o.ForceDark = false;
                }
                else if (string.Equals(a, "--dpi", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int dpi;
                    if (int.TryParse(args[++i], out dpi) && dpi >= 96 && dpi <= 480) o.DpiOverride = dpi;
                }
                else if (string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string[] parts = args[++i].Split(':');
                    byte t = 3;
                    byte l = 186;
                    int idx = o.Demos.Count;
                    bool ok = byte.TryParse(parts[0], out t);
                    if (ok && parts.Length > 1 && !byte.TryParse(parts[1], out l)) ok = false;
                    if (ok && parts.Length > 2 && int.TryParse(parts[2], out idx)) { }
                    if (ok)
                    {
                        o.DemoOn = true;
                        o.Demos.Add(new DemoController(t, l, idx));
                    }
                }
                else if (string.Equals(a, "--demo-off", StringComparison.OrdinalIgnoreCase))
                {
                    o.DemoOff = true;
                }
                else if (string.Equals(a, "--reset-position", StringComparison.OrdinalIgnoreCase))
                {
                    o.ResetPosition = true;
                }
                else if (string.Equals(a, "--open-menu", StringComparison.OrdinalIgnoreCase))
                {
                    o.OpenMenuOnce = true;
                }
                else if (string.Equals(a, "--about-once", StringComparison.OrdinalIgnoreCase))
                {
                    o.AboutOnce = true;
                }
                else if (string.Equals(a, "--opacity", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int percent;
                    if (int.TryParse(args[++i], out percent)) o.Opacity = percent;
                }
                else if (string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase))
                {
                    o.EnableTray = false;
                }
                else if (string.Equals(a, "--set-startup", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string v = args[++i];
                    if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) o.SetStartup = true;
                    else if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) o.SetStartup = false;
                }
                else if (string.Equals(a, "--hid-selftest", StringComparison.OrdinalIgnoreCase))
                {
                    o.HidSelfTest = true;
                }
                else if (string.Equals(a, "--hid-probe", StringComparison.OrdinalIgnoreCase))
                {
                    o.HidProbe = true;
                }
                else if (string.Equals(a, "--hid-offsets", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    o.HidOffsets = args[++i];
                }
                else if (string.Equals(a, "--demo-ds5", StringComparison.OrdinalIgnoreCase))
                {
                    o.DemoDs5 = true;
                    if (i + 1 < args.Length)
                    {
                        int pct;
                        if (int.TryParse(args[i + 1], out pct))
                        {
                            o.DemoDs5Percent = Math.Max(0, Math.Min(100, pct));
                            i++;
                        }
                    }
                }
            }
            return o;
        }
    }

    /// <summary>%APPDATA%\XboxBatteryWidget\settings.ini，纯 key=value，便于排查。</summary>
    internal sealed class Settings
    {
        public int MarginRight = 12;
        public int MarginTop = 8;
        public bool TopMost = true;
        public bool HideWhenDisconnected;
        public bool ClickThrough = true;

        /// <summary>跟随下层窗口自动切换配色/透明度。</summary>
        public bool AutoAdapt = true;

        /// <summary>卡片不透明度百分比（0 = 全透明，100 = 不透明），100 为设计默认。</summary>
        public int Opacity = 100;

        private static string DirPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XboxBatteryWidget"); }
        }

        private static string FilePath
        {
            get { return Path.Combine(DirPath, "settings.ini"); }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    int n;
                    if (k == "marginRight" && int.TryParse(v, out n)) s.MarginRight = n;
                    else if (k == "marginTop" && int.TryParse(v, out n)) s.MarginTop = n;
                    else if (k == "topmost") s.TopMost = v != "0";
                    else if (k == "hideWhenDisconnected") s.HideWhenDisconnected = v != "0";
                    else if (k == "clickThrough") s.ClickThrough = v != "0";
                    else if (k == "autoAdapt") s.AutoAdapt = v != "0";
                    else if (k == "opacity" && int.TryParse(v, out n)) s.Opacity = Math.Max(0, Math.Min(100, n));
                }
            }
            catch
            {
                // 设置文件损坏时回到默认值即可。
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DirPath);
                File.WriteAllLines(FilePath, new[]
                {
                    "marginRight=" + MarginRight,
                    "marginTop=" + MarginTop,
                    "topmost=" + (TopMost ? "1" : "0"),
                    "hideWhenDisconnected=" + (HideWhenDisconnected ? "1" : "0"),
                    "clickThrough=" + (ClickThrough ? "1" : "0"),
                    "autoAdapt=" + (AutoAdapt ? "1" : "0"),
                    "opacity=" + Opacity,
                });
            }
            catch
            {
            }
        }
    }

    internal static class Log
    {
        public static bool Enabled;

        public static void Write(string message)
        {
            if (!Enabled) return;
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "XboxBatteryWidget.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch
            {
            }
        }
    }

    internal sealed class ControllerInfo
    {
        public int Index;
        public byte BatteryType;
        public byte BatteryLevel;

        // DualSense（DS5）走 HID 直读，XInput 看不到它。
        public bool IsDualSense;
        public int DsPercent;
        public bool DsCharging;
        public bool DsFull;
        public bool DsWireless;

        public bool Wired { get { return BatteryType == 1; } }

        public int Percent
        {
            get
            {
                if (IsDualSense) return DsPercent;
                if (Wired) return 100;
                if (BatteryLevel <= 3)
                {
                    // 0=EMPTY 1=LOW 2=MEDIUM 3=FULL
                    switch (BatteryLevel)
                    {
                        case 0: return 5;
                        case 1: return 25;
                        case 2: return 62;
                        default: return 100;
                    }
                }
                // 无线手柄通常直接上报 0..255 的电量刻度。
                return (int)Math.Round(BatteryLevel * 100.0 / 255.0);
            }
        }

        public static string TypeLabel(byte type)
        {
            switch (type)
            {
                case 0: return "未连接";
                case 1: return "有线";
                case 2: return "碱性电池";
                case 3: return "充电电池";
                case 255: return "未知电池";
                default: return "电池";
            }
        }
    }

    /// <summary>XInput 动态加载：优先 1.4，再退回 1.3 / 9.1.0。</summary>
    internal sealed class XInputApi
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_BATTERY_INFORMATION
        {
            public byte BatteryType;
            public byte BatteryLevel;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint GetStateDelegate(uint dwUserIndex, ref XINPUT_STATE pState);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint GetBatteryDelegate(uint dwUserIndex, byte devType, ref XINPUT_BATTERY_INFORMATION pBattery);

        private IntPtr module = IntPtr.Zero;
        private GetStateDelegate getState;
        private GetBatteryDelegate getBattery;

        public string LoadedFrom { get; private set; }

        public static XInputApi TryCreate()
        {
            string[] candidates = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };
            foreach (string name in candidates)
            {
                IntPtr mod = NativeMethods.LoadLibrary(name);
                if (mod == IntPtr.Zero) continue;
                IntPtr pState = NativeMethods.GetProcAddress(mod, "XInputGetState");
                IntPtr pBattery = NativeMethods.GetProcAddress(mod, "XInputGetBatteryInformation");
                if (pState == IntPtr.Zero)
                {
                    NativeMethods.FreeLibrary(mod);
                    continue;
                }
                var api = new XInputApi();
                api.module = mod;
                api.LoadedFrom = name;
                api.getState = (GetStateDelegate)Marshal.GetDelegateForFunctionPointer(pState, typeof(GetStateDelegate));
                if (pBattery != IntPtr.Zero)
                {
                    api.getBattery = (GetBatteryDelegate)Marshal.GetDelegateForFunctionPointer(pBattery, typeof(GetBatteryDelegate));
                }
                return api;
            }
            return null;
        }

        /// <summary>读取一个槽位的手柄；返回 null 表示该槽位没有已连接的手柄。</summary>
        public ControllerInfo Read(int index)
        {
            if (getState == null) return null;
            XINPUT_STATE state = new XINPUT_STATE();
            uint result = getState((uint)index, ref state);
            if (result != 0) return null;
            var info = new ControllerInfo();
            info.Index = index;
            if (getBattery != null)
            {
                XINPUT_BATTERY_INFORMATION battery = new XINPUT_BATTERY_INFORMATION();
                uint br = getBattery((uint)index, 0, ref battery);
                if (br == 0)
                {
                    info.BatteryType = battery.BatteryType;
                    info.BatteryLevel = battery.BatteryLevel;
                }
                else
                {
                    info.BatteryType = 255;
                    info.BatteryLevel = 255;
                }
            }
            else
            {
                info.BatteryType = 255;
                info.BatteryLevel = 255;
            }
            return info;
        }

        public void Dispose()
        {
            if (module != IntPtr.Zero)
            {
                NativeMethods.FreeLibrary(module);
                module = IntPtr.Zero;
            }
        }
    }

    internal sealed class WidgetForm : Form
    {
        // ---- 逻辑尺寸（96 DPI 下的像素），实际绘制时按 DPI 缩放 ----
        private const int CardWidth = 216;
        private const int CardHeight = 58;
        private const int ShadowPad = 14;
        private const int CornerRadius = 15;

        private readonly StartupOptions options;
        private readonly Settings settings;
        private readonly XInputApi xinput;

        private readonly System.Windows.Forms.Timer pollTimer;
        private readonly System.Windows.Forms.Timer topMostTimer;
        private ContextMenuStrip menu;
        private ContextMenuStrip trayMenu;
        private NotifyIcon tray;
        private ToolStripMenuItem showItem;
        private bool suppressOpacitySync;
        private bool modalOpen;

        private readonly List<ControllerInfo> controllers = new List<ControllerInfo>();
        private int active = 0;
        private bool demoDisconnected;
        private bool xinputFailed;

        private float scale = 1f;
        private bool darkTheme;
        private string lastSignature;
        private bool startupHidden;
        private int lastCount = -1;

        /// <summary>鼠标穿透：默认开启，卡片不拦任何点击。</summary>
        private bool clickThrough;
        private System.Windows.Forms.Timer unlockTimer;

        /// <summary>悬停 3 秒临时解锁、移开 1 秒自动锁回。</summary>
        private System.Windows.Forms.Timer hoverTimer;
        private bool hoverUnlocked;
        private int hoverAwayMs;
        private int dwellStep;
        private bool pointerDown;
        private int hoverInsideSince = -1;
        private int hoverAwaySince = -1;

        private const int HoverUnlockMs = 3000;
        private const int HoverRelockMs = 1000;
        private const int HoverPollMs = 120;

        /// <summary>跟随下层窗口的配色/透明度。</summary>
        private bool surfaceAdapted;
        private bool surfaceDark;
        private Color surfaceTint = Color.Empty;
        private float surfaceOpacity = 0.94f;
        private string lastAdaptSignature = string.Empty;

        private Point dragStartScreen;
        private Rectangle dragStartBounds;
        private bool mouseDown;
        private bool dragMoved;

        private DualSense.Manager dualSense;

        public WidgetForm(StartupOptions options)
        {
            this.options = options;
            this.settings = Settings.Load();
            Log.Enabled = options.Log;
            if (options.Log)
            {
                try { File.Delete(Path.Combine(Path.GetTempPath(), "XboxBatteryWidget.log")); } catch { }
            }
            if (options.ResetPosition)
            {
                settings.MarginRight = 12;
                settings.MarginTop = 8;
            }
            if (options.Opacity.HasValue)
            {
                settings.Opacity = Math.Max(0, Math.Min(100, options.Opacity.Value));
            }
            demoDisconnected = options.DemoOff;
            xinput = XInputApi.TryCreate();
            xinputFailed = xinput == null;
            if (!options.DemoOn)
            {
                try
                {
                    dualSense = new DualSense.Manager();
                    dualSense.Start();
                    Log.Write("dualSense manager started");
                }
                catch
                {
                    dualSense = null;
                }
            }

            Text = "Xbox 手柄电量";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = settings.TopMost;
            BackColor = Color.Black;
            DoubleBuffered = true;
            MinimumSize = new Size(60, 30);

            darkTheme = options.ForceDark ?? Theme.IsDark();
            clickThrough = settings.ClickThrough;
            if (options.StartUnlocked) clickThrough = false;
            surfaceDark = darkTheme;
            menu = CreateMenu(false);
            trayMenu = CreateMenu(true);

            pollTimer = new System.Windows.Forms.Timer();
            pollTimer.Interval = 1200;
            pollTimer.Tick += delegate { Poll(); };

            topMostTimer = new System.Windows.Forms.Timer();
            topMostTimer.Interval = 2500;
            topMostTimer.Tick += delegate { KeepOnTop(); };

            hoverTimer = new System.Windows.Forms.Timer();
            hoverTimer.Interval = HoverPollMs;
            hoverTimer.Tick += delegate { HoverTick(); };

            PlaceFromSettings();
            Poll();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED：逐像素透明
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：点击不抢焦点
                return cp;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            scale = DpiScale();
            Log.Write("OnLoad dpiScale=" + scale.ToString("0.###") + " hwndDpi=" + SafeDpi());
            PlaceFromSettings();
            Render(true);
            if (options.EnableTray) CreateTray();
            if (options.StartUnlocked) SetClickThrough(false, false);
            else ApplyClickThrough();
            pollTimer.Start();
            topMostTimer.Start();
            hoverTimer.Start();
        }

        private static string SafeDpi()
        {
            try { return NativeMethods.GetDpiForWindow(IntPtr.Zero).ToString(); }
            catch (Exception ex) { return ex.GetType().Name; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (options.OpenMenuOnce)
            {
                var t = new System.Windows.Forms.Timer();
                t.Interval = 600;
                t.Tick += delegate
                {
                    t.Stop();
                    if (menu != null)
                    {
                        menu.Show(this, new Point((int)(ShadowPad * scale) + (int)(CardWidth * scale) / 2,
                            (int)(ShadowPad * scale) + (int)(CardHeight * scale)));
                    }
                };
                t.Start();
            }
            if (options.AboutOnce)
            {
                var at = new System.Windows.Forms.Timer();
                at.Interval = 700;
                at.Tick += delegate
                {
                    at.Stop();
                    Log.Write("about-once opening dialog");
                    ShowModalMessage("Xbox 手柄电量 1.0.1\n\n（自检：此对话框应始终位于电量卡片之上）", MessageBoxIcon.Information);
                    Log.Write("about-once dialog closed");
                };
                at.Start();
            }
            if (settings.HideWhenDisconnected && controllers.Count == 0)
            {
                startupHidden = true;
                Hide();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (dualSense != null)
            {
                dualSense.Dispose();
                dualSense = null;
            }
            pollTimer.Stop();
            topMostTimer.Stop();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            if (xinput != null) xinput.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 全部内容由分层窗口位图提供。
        }

        // ------------------------------------------------------------------
        // 数据采集
        // ------------------------------------------------------------------
        private void Poll()
        {
            try
            {
                ConsumeUnlockIfRequested();
                darkTheme = options.ForceDark ?? Theme.IsDark();
                controllers.Clear();
                if (options.DemoOn)
                {
                    foreach (DemoController d in options.Demos)
                    {
                        var demo = new ControllerInfo();
                        demo.Index = d.Index;
                        demo.BatteryType = d.Type;
                        demo.BatteryLevel = d.Level;
                        controllers.Add(demo);
                    }
                    demoDisconnected = false;
                }
                else if (!options.DemoOff && xinput != null)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        ControllerInfo c = xinput.Read(i);
                        if (c != null) controllers.Add(c);
                    }
                }

                if (options.DemoDs5)
                {
                    var demoPad = new ControllerInfo();
                    demoPad.Index = controllers.Count;
                    demoPad.IsDualSense = true;
                    demoPad.DsPercent = options.DemoDs5Percent;
                    demoPad.DsCharging = true;
                    demoPad.DsWireless = true;
                    controllers.Add(demoPad);
                }
                else if (dualSense != null)
                {
                    List<DualSense.Reading> pads = dualSense.Snapshot();
                    for (int i = 0; i < pads.Count; i++)
                    {
                        var pad = new ControllerInfo();
                        pad.Index = controllers.Count;
                        pad.IsDualSense = true;
                        pad.DsPercent = pads[i].Percent;
                        pad.DsCharging = pads[i].Charging;
                        pad.DsFull = pads[i].Full;
                        pad.DsWireless = pads[i].Wireless;
                        controllers.Add(pad);
                    }
                }

                if (active >= controllers.Count) active = 0;
                if (controllers.Count != lastCount)
                {
                    lastCount = controllers.Count;
                    Log.Write("Poll controllers=" + controllers.Count + (controllers.Count > 0 ? " first=type" + controllers[0].BatteryType + " level" + controllers[0].BatteryLevel : string.Empty));
                }

                if (settings.HideWhenDisconnected)
                {
                    if (controllers.Count == 0)
                    {
                        if (Visible)
                        {
                            startupHidden = true;
                            Hide();
                        }
                    }
                    else if (!Visible)
                    {
                        startupHidden = false;
                        Show();
                    }
                }
                else if (startupHidden)
                {
                    startupHidden = false;
                    Show();
                }

                SampleBackdrop();
                Render(false);
            }
            catch
            {
                // 单次采样失败不应让窗口崩溃。
            }
        }

        private string Signature()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(darkTheme ? "d" : "l").Append('|').Append(scale.ToString("0.###"));
            sb.Append('|').Append(surfaceAdapted ? (surfaceDark ? "D" : "L") : "N")
              .Append(':').Append((int)Math.Round(surfaceOpacity * Opacity)).Append(':')
              .Append(surfaceTint.IsEmpty ? "0" : (surfaceTint.R / 4) + "." + (surfaceTint.G / 4) + "." + (surfaceTint.B / 4));
            sb.Append('|').Append(active).Append('|').Append(clickThrough ? dwellStep : -1).Append('|');
            if (xinputFailed) sb.Append("noinput");
            else if (controllers.Count == 0) sb.Append("none");
            else
            {
                foreach (ControllerInfo c in controllers)
                {
                    sb.Append(c.Index).Append(':');
                    if (c.IsDualSense)
                    {
                        sb.Append('D').Append(c.DsPercent).Append(c.DsCharging ? 'c' : '-')
                          .Append(c.DsFull ? 'F' : '-').Append(c.DsWireless ? 'w' : 'u');
                    }
                    else
                    {
                        sb.Append(c.BatteryType).Append(':').Append(c.BatteryLevel);
                    }
                    sb.Append(';');
                }
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 绘制
        // ------------------------------------------------------------------
        private void Render(bool force)
        {
            string sig = Signature();
            if (!force && sig == lastSignature) return;
            if (!IsHandleCreated) return;

            int pad = (int)Math.Round(ShadowPad * scale);
            int cardW = (int)Math.Round(CardWidth * scale);
            int cardH = (int)Math.Round(CardHeight * scale);
            int w = cardW + pad * 2;
            int h = cardH + pad * 2;

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    var card = new RectangleF(pad, pad, cardW, cardH);
                    float radius = CornerRadius * scale;
                    DrawShadow(g, card, radius, w, h);
                    DrawCardSurface(g, card, radius);
                    DrawContent(g, card, scale);
                    if (clickThrough && dwellStep > 0) DrawHoverHint(g, card, radius);
                    if (!clickThrough) DrawUnlockedOutline(g, card, radius);
                }

                if (options.DumpPath != null)
                {
                    try { bmp.Save(options.DumpPath, ImageFormat.Png); } catch { }
                }

                PushBitmap(bmp);
            }

            lastSignature = sig;
            if (Width != w || Height != h) SetBounds(Left, Top, w, h);
        }

        private void DrawShadow(Graphics g, RectangleF card, float radius, int width, int height)
        {
            // 先画一张纯形状图再模糊：比多重描边更柔和，也不会有台阶色环。
            using (var shadow = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                using (var sg = Graphics.FromImage(shadow))
                {
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    sg.Clear(Color.Transparent);
                    var r = RectangleF.Inflate(card, 0.5f * scale, 0.5f * scale);
                    r.Offset(0, 2f * scale);
                    using (GraphicsPath path = Rounded(r, radius + 0.5f * scale))
                    using (var brush = new SolidBrush(Color.FromArgb((int)Math.Round((darkTheme ? 150 : 84) * settings.Opacity / 100f), 0, 0, 0)))
                    {
                        sg.FillPath(brush, path);
                    }
                }

                BoxBlur(shadow, (int)Math.Max(2, Math.Round(8f * scale)));
                g.DrawImage(shadow, 0, 0);
            }
        }

        /// <summary>两遍盒式模糊（水平 + 垂直），把投影边缘柔化。</summary>
        private static void BoxBlur(Bitmap bmp, int radius)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] src = new byte[stride * h];
                byte[] dst = new byte[stride * h];
                Marshal.Copy(data.Scan0, src, 0, src.Length);

                BlurPass(src, dst, w, h, stride, radius, true);
                Buffer.BlockCopy(dst, 0, src, 0, src.Length);
                BlurPass(src, dst, w, h, stride, radius, false);

                Marshal.Copy(dst, 0, data.Scan0, dst.Length);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void BlurPass(byte[] src, byte[] dst, int w, int h, int stride, int radius, bool horizontal)
        {
            int outer = horizontal ? h : w;
            int inner = horizontal ? w : h;
            int window = radius * 2 + 1;

            for (int o = 0; o < outer; o++)
            {
                int line = o * (horizontal ? stride : 4);
                int pixelStep = horizontal ? 4 : stride;

                for (int channel = 0; channel < 4; channel++)
                {
                    int sum = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int idx = Math.Min(inner - 1, Math.Max(0, k));
                        sum += src[line + idx * pixelStep + channel];
                    }

                    for (int i = 0; i < inner; i++)
                    {
                        dst[line + i * pixelStep + channel] = (byte)(sum / window);
                        int add = Math.Min(inner - 1, i + radius + 1);
                        int sub = Math.Max(0, i - radius);
                        sum += src[line + add * pixelStep + channel] - src[line + sub * pixelStep + channel];
                    }
                }
            }
        }

        /// <summary>解锁拖动时画一圈虚线，提示此刻会拦截鼠标。</summary>
        /// <summary>悬停计时条：贴在卡片底部，满格代表即将解锁。</summary>
        private void DrawHoverHint(Graphics g, RectangleF card, float radius)
        {
            float inset = 12f * scale;
            float h = Math.Max(2f, 2.6f * scale);
            var track = new RectangleF(card.X + inset, card.Bottom - 7f * scale, card.Width - inset * 2f, h);
            if (track.Width <= h) return;
            using (GraphicsPath path = Rounded(track, h / 2f))
            using (var brush = new SolidBrush(Color.FromArgb(38, 84, 145, 255)))
            {
                g.FillPath(brush, path);
            }
            var fill = new RectangleF(track.X, track.Y, Math.Max(h, track.Width * dwellStep / 10f), h);
            using (GraphicsPath path = Rounded(fill, h / 2f))
            using (var brush = new SolidBrush(Color.FromArgb(210, 84, 145, 255)))
            {
                g.FillPath(brush, path);
            }
        }

        private void DrawUnlockedOutline(Graphics g, RectangleF card, float radius)
        {
            var r = RectangleF.Inflate(card, -1.5f * scale, -1.5f * scale);
            using (GraphicsPath path = Rounded(r, Math.Max(2f, radius - 1.5f * scale)))
            using (var pen = new Pen(Color.FromArgb((surfaceAdapted ? surfaceDark : darkTheme) ? 200 : 180, 84, 145, 255), Math.Max(1.2f, 1.2f * scale)))
            {
                pen.DashStyle = DashStyle.Dash;
                pen.DashPattern = new[] { 3f, 2.5f };
                g.DrawPath(pen, path);
            }
        }

        private void DrawCardSurface(Graphics g, RectangleF card, float radius)
        {
            bool dark = surfaceAdapted ? surfaceDark : darkTheme;
            Color tint = surfaceTint.IsEmpty ? Color.FromArgb(255, 255, 255, 255) : surfaceTint;
            double tintAmount = dark ? 0.10 : 0.06;
            int alpha = (int)Math.Round(255 * surfaceOpacity * settings.Opacity / 100f);

            using (GraphicsPath path = Rounded(card, radius))
            {
                Color top = WithAlpha(BlendRgb(dark ? Color.FromArgb(255, 26, 28, 35) : Color.FromArgb(255, 252, 252, 254), tint, tintAmount), alpha);
                Color bottom = WithAlpha(BlendRgb(dark ? Color.FromArgb(255, 18, 19, 25) : Color.FromArgb(255, 241, 242, 246), tint, tintAmount * 1.4), (int)(alpha * 0.985));
                using (var brush = new LinearGradientBrush(card, top, bottom, 90f))
                {
                    g.FillPath(brush, path);
                }

                // 顶部高光，给玻璃质感一点层次。
                using (var highlight = new LinearGradientBrush(
                    new RectangleF(card.X, card.Y, card.Width, card.Height * 0.55f),
                    WithAlpha(dark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 255, 255, 255),
                        (int)Math.Round((dark ? 18 : 40) * settings.Opacity / 100f)),
                    Color.FromArgb(0, 255, 255, 255), 90f))
                {
                    g.FillPath(highlight, path);
                }

                using (var pen = new Pen(WithAlpha(dark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 15, 23, 42),
                        (int)Math.Round((dark ? 34 : 16) * settings.Opacity / 100f)),
                    Math.Max(1f, scale)))
                {
                    g.DrawPath(pen, path);
                }
            }
        }
        private static Color BlendRgb(Color baseColor, Color tint, double amount)
        {
            int r = (int)Math.Round(baseColor.R + (tint.R - baseColor.R) * amount);
            int g = (int)Math.Round(baseColor.G + (tint.G - baseColor.G) * amount);
            int b = (int)Math.Round(baseColor.B + (tint.B - baseColor.B) * amount);
            return Color.FromArgb(255, Math.Min(255, Math.Max(0, r)), Math.Min(255, Math.Max(0, g)), Math.Min(255, Math.Max(0, b)));
        }

        private static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Math.Min(255, Math.Max(0, alpha)), color.R, color.G, color.B);
        }

        private void DrawContent(Graphics g, RectangleF card, float s)
        {
            bool dark = surfaceAdapted ? surfaceDark : darkTheme;
            Color primary = dark ? Color.FromArgb(246, 247, 250) : Color.FromArgb(24, 26, 32);
            Color muted = dark ? Color.FromArgb(158, 163, 173) : Color.FromArgb(110, 116, 126);
            Color faint = dark ? Color.FromArgb(95, 100, 110) : Color.FromArgb(160, 165, 174);

            ControllerInfo current = controllers.Count > 0 ? controllers[Math.Min(active, controllers.Count - 1)] : null;
            bool connected = current != null;

            float iconX = card.X + 16 * s;
            float iconY = card.Y + (CardHeight - 26) / 2f * s;
            float iconSize = 26 * s;
            float barX = card.X + 50 * s;
            float barY = card.Y + 15 * s;
            float barW = 84 * s;
            float barH = 11 * s;
            float pctX = card.X + 138 * s;
            float pctW = 64 * s;
            float subX = card.X + 50 * s;
            float subY = card.Y + 31 * s;
            float subW = CardWidth - 50 - 14;

            if (xinputFailed)
            {
                DrawIcon(g, iconX, iconY, iconSize, faint, s);
                using (var f = MakeFont(BodyFamily(true), 12.5f * s, FontStyle.Regular))
                {
                    DrawText(g, "XInput 不可用", new RectangleF(barX, card.Y + 10 * s, card.Width - 60 * s, 20 * s), f, muted, StringAlignment.Near);
                }
                using (var f2 = MakeFont(BodyFamily(false), 9f * s, FontStyle.Regular))
                {
                    DrawText(g, "未找到 xinput1_4.dll", new RectangleF(subX, subY, card.Width - 60 * s, 14 * s), f2, faint, StringAlignment.Near);
                }
                return;
            }

            if (!connected)
            {
                DrawIcon(g, iconX, iconY, iconSize, faint, s);
                using (var f = MakeFont(BodyFamily(true), 13f * s, FontStyle.Regular))
                {
                    DrawText(g, "手柄未连接", new RectangleF(barX, card.Y + 10 * s, card.Width - 60 * s, 20 * s), f, muted, StringAlignment.Near);
                }
                using (var f2 = MakeFont(BodyFamily(false), 9f * s, FontStyle.Regular))
                {
                    DrawText(g, "打开手柄电源即可显示电量", new RectangleF(subX, subY, card.Width - 60 * s, 14 * s), f2, faint, StringAlignment.Near);
                }
                return;
            }

            int pct = current.Percent;
            Color accent;
            bool powered = current.Wired || current.DsCharging;
            if (powered) accent = Color.FromArgb(84, 145, 255);
            else if (pct >= 60) accent = Color.FromArgb(66, 199, 130);
            else if (pct >= 30) accent = Color.FromArgb(240, 180, 41);
            else accent = Color.FromArgb(240, 92, 92);

            DrawIcon(g, iconX, iconY, iconSize, connected ? primary : faint, s);
            DrawBatteryBar(g, barX, barY, barW, barH, pct / 100f, accent, s);

            using (var f = MakeFont(BodyFamily(true), 15f * s, FontStyle.Regular))
            {
                Color pctColor = pct <= 15 && !powered ? accent : primary;
                DrawText(g, pct + "%", new RectangleF(pctX, card.Y + 8 * s, pctW, 22 * s), f, pctColor, StringAlignment.Far);
            }

            string sub = BuildSubLine(current, pct);
            Color subColor = pct <= 15 && !current.Wired ? Color.FromArgb(214, 106, 106) : muted;
            if (darkTheme) subColor = Color.FromArgb(148, 153, 163);
            using (var f2 = MakeFont(BodyFamily(false), 9.5f * s, FontStyle.Regular))
            {
                DrawText(g, sub, new RectangleF(subX, subY - 1 * s, subW * s, 15 * s), f2, subColor, StringAlignment.Near);
            }
        }

        private string BuildSubLine(ControllerInfo c, int pct)
        {
            string text;
            if (c.IsDualSense)
            {
                string source = c.DsWireless ? "无线" : "USB";
                if (c.DsFull) text = "内置电池 · 已充满 · " + source;
                else if (c.DsCharging) text = "内置电池 · 充电中 · " + source;
                else text = "内置电池 · " + source;
            }
            else if (c.Wired) text = "有线 · 供电中";
            else text = ControllerInfo.TypeLabel(c.BatteryType) + " · 无线";

            string position = "P" + (c.Index + 1);
            if (controllers.Count > 1) position += " " + (active + 1) + "/" + controllers.Count;
            text += " · " + position;

            if (pct <= 15 && !c.Wired && !c.DsCharging) text = "低电量 · " + text;
            return text;
        }

        private void DrawIcon(Graphics g, float x, float y, float size, Color color, float s)
        {
            string family = IconFamily();
            using (var f = MakeFont(family, size * 0.92f, FontStyle.Regular))
            {
                var rect = new RectangleF(x, y, size, size);
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags |= StringFormatFlags.NoClip;
                    using (var brush = new SolidBrush(color))
                    {
                        g.DrawString("\uE7FC", f, brush, rect, sf); // Segoe MDL2/Fluent Icons: Gamepad
                    }
                }
            }
        }

        private void DrawBatteryBar(Graphics g, float x, float y, float w, float h, float ratio, Color accent, float s)
        {
            float radius = h / 2f;
            var track = new RectangleF(x, y, w, h);
            using (var path = Rounded(track, radius))
            {
                using (var fill = new SolidBrush(darkTheme ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(26, 15, 23, 42)))
                {
                    g.FillPath(fill, path);
                }
            }

            if (ratio > 0)
            {
                float fillW = Math.Max(h, w * Math.Min(1f, ratio));
                var bar = new RectangleF(x, y, fillW, h);
                using (var fillPath = Rounded(bar, radius))
                {
                    using (var brush = new LinearGradientBrush(
                        new RectangleF(bar.X, bar.Y, Math.Max(bar.Width, 2f), bar.Height),
                        Lighten(accent, 0.14f), accent, 90f))
                    {
                        g.FillPath(brush, fillPath);
                    }

                    // 顶部一条极淡的高光，让电量条不至于太平。
                    var gloss = new RectangleF(bar.X + radius * 0.4f, bar.Y + Math.Max(1f, s * 0.9f),
                        Math.Max(1f, fillW - radius * 0.8f), Math.Max(1f, h * 0.28f));
                    using (var glossBrush = new SolidBrush(Color.FromArgb(26, 255, 255, 255)))
                    using (var glossPath = Rounded(gloss, gloss.Height / 2f))
                    {
                        g.FillPath(glossBrush, glossPath);
                    }
                }
            }
            else
            {
                using (var path = Rounded(track, radius))
                using (var pen = new Pen(darkTheme ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(16, 15, 23, 42), Math.Max(1f, s)))
                {
                    g.DrawPath(pen, path);
                }
            }
        }

        private static Color Lighten(Color c, float amount)
        {
            int r = (int)Math.Min(255, c.R + 255 * amount);
            int gg = (int)Math.Min(255, c.G + 255 * amount);
            int b = (int)Math.Min(255, c.B + 255 * amount);
            return Color.FromArgb(c.A, r, gg, b);
        }

        private static void DrawText(Graphics g, string text, RectangleF rect, Font font, Color color, StringAlignment align)
        {
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags |= StringFormatFlags.NoClip;
                using (var brush = new SolidBrush(color))
                {
                    g.DrawString(text, font, brush, rect, sf);
                }
            }
        }

        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Min(radius * 2f, r.Width), r.Height);
            if (d < 1f) d = 1f;
            float arc = d;
            path.AddArc(r.X, r.Y, arc, arc, 180, 90);
            path.AddArc(r.Right - arc, r.Y, arc, arc, 270, 90);
            path.AddArc(r.Right - arc, r.Bottom - arc, arc, arc, 0, 90);
            path.AddArc(r.X, r.Bottom - arc, arc, arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        // ------------------------------------------------------------------
        // 字体：Win11 优先可变字体/连击图标，缺失时退回 Segoe UI
        // ------------------------------------------------------------------
        private static readonly HashSet<string> installedFamilies = LoadFamilies();

        private static HashSet<string> LoadFamilies()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (FontFamily f in FontFamily.Families) set.Add(f.Name);
            }
            catch
            {
            }
            return set;
        }

        private static string IconFamily()
        {
            if (installedFamilies.Contains("Segoe Fluent Icons")) return "Segoe Fluent Icons";
            if (installedFamilies.Contains("Segoe MDL2 Assets")) return "Segoe MDL2 Assets";
            return "Segoe UI";
        }

        private static string BodyFamily(bool semibold)
        {
            if (semibold && installedFamilies.Contains("Segoe UI Semibold")) return "Segoe UI Semibold";
            return "Segoe UI";
        }

        private static string MenuFamily()
        {
            if (installedFamilies.Contains("Microsoft YaHei UI")) return "Microsoft YaHei UI";
            if (installedFamilies.Contains("Microsoft YaHei")) return "Microsoft YaHei";
            return "Segoe UI";
        }

        private static Font MakeFont(string family, float pixelSize, FontStyle style)
        {
            float size = Math.Max(6f, pixelSize);
            return new Font(family, size, style, GraphicsUnit.Pixel);
        }

        // ------------------------------------------------------------------
        // 原生窗口：逐像素透明 + 定位 + 鼠标
        // ------------------------------------------------------------------
        private float DpiScale()
        {
            if (options != null && options.DpiOverride >= 96) return options.DpiOverride / 96f;
            try
            {
                uint dpi = NativeMethods.GetDpiForWindow(Handle);
                if (dpi >= 72 && dpi <= 480) return dpi / 96f;
            }
            catch
            {
            }
            return 1f;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x0084;
            const int WM_DPICHANGED = 0x02E0;
            const int WM_MOUSEACTIVATE = 0x0021;

            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)3; // MA_NOACTIVATE：任何点击都不激活窗口
                return;
            }

            if (m.Msg == WM_DPICHANGED)
            {
                Log.Write("WM_DPICHANGED wParam=" + m.WParam.ToInt64().ToString("X4") + " lParam=" + m.LParam.ToInt64().ToString("X8"));
                base.WndProc(ref m);
                float next = DpiScale();
                if (Math.Abs(next - scale) > 0.01f)
                {
                    scale = next;
                    Render(true);
                }
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                if (clickThrough)
                {
                    m.Result = (IntPtr)(-1); // HTTRANSPARENT：整块卡片放行给下层窗口
                    return;
                }
                base.WndProc(ref m);
                if ((int)m.Result == 1) // HTCLIENT 时才做透明判断
                {
                    int lp = (int)m.LParam;
                    int sx = (short)(lp & 0xFFFF);
                    int sy = (short)((lp >> 16) & 0xFFFF);
                    Point p = PointToClient(new Point(sx, sy));
                    if (!CardRect().Contains(p))
                    {
                        m.Result = (IntPtr)(-1); // HTTRANSPARENT：阴影部分点击穿透
                    }
                }
                return;
            }

            base.WndProc(ref m);
        }

        /// <summary>跨进程「解锁」请求：桌面快捷方式用 exe --unlock 唤醒已运行实例。</summary>
        private static string UnlockFlagPath
        {
            get { return Path.Combine(Path.GetTempPath(), "XboxBatteryWidget.unlock"); }
        }

        public static void RequestUnlock()
        {
            try { File.WriteAllText(UnlockFlagPath, DateTime.Now.Ticks.ToString()); }
            catch
            {
            }
        }

        private static bool ConsumeUnlockRequest()
        {
            try
            {
                if (!File.Exists(UnlockFlagPath)) return false;
                File.Delete(UnlockFlagPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ConsumeUnlockIfRequested()
        {
            if (clickThrough && ConsumeUnlockRequest())
            {
                Log.Write("Unlock requested by another process");
                SetClickThrough(false, false);
            }
        }

        // ------------------------------------------------------------------
        // 跟随下层窗口：采样窗口四周的桌面像素，决定卡片深浅与不透明度
        // ------------------------------------------------------------------
        private void SampleBackdrop()
        {
            bool adapt = settings.AutoAdapt && !options.NoAdapt && !options.ForceDark.HasValue && IsHandleCreated && Visible;
            if (!adapt)
            {
                surfaceAdapted = false;
                surfaceDark = darkTheme;
                surfaceTint = Color.Empty;
                surfaceOpacity = 0.94f;
                return;
            }

            Rectangle bounds = Bounds;
            if (bounds.Width < 8 || bounds.Height < 8) return;

            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            Rectangle area = Rectangle.Inflate(bounds, 12, 12);
            area.Intersect(virtualScreen);
            if (area.Width < 8 || area.Height < 8) return;

            Color average;
            int count;
            if (!TrySampleOutside(area, bounds, out average, out count) || count < 400) return;

            double luma = (0.2126 * average.R + 0.7152 * average.G + 0.0722 * average.B) / 255.0;
            bool nextDark = luma < 0.42 ? true : (luma > 0.62 ? false : darkTheme);
            // 中间灰度（窗口内容最杂）时更不透明，避免文字糊在花纹上。
            float mid = 1f - Math.Abs((float)luma * 2f - 1f);
            float nextOpacity = 0.885f + 0.065f * mid;

            string sig = (nextDark ? "D" : "L") + "|" + (average.R / 4) + "," + (average.G / 4) + "," + (average.B / 4)
                + "|" + (int)Math.Round(nextOpacity * 100);
            if (sig != lastAdaptSignature)
            {
                lastAdaptSignature = sig;
                Log.Write("Adapt bg=" + average.R + "," + average.G + "," + average.B + " luma=" +
                    luma.ToString("0.00") + " dark=" + nextDark + " opacity=" + nextOpacity.ToString("0.00") + " samples=" + count);
            }

            // 量化到 8 级，避免视频/动画背景让卡片每秒重绘。
            surfaceAdapted = true;
            surfaceDark = nextDark;
            surfaceTint = Color.FromArgb(255, (average.R / 8) * 8, (average.G / 8) * 8, (average.B / 8) * 8);
            surfaceOpacity = nextOpacity;
        }

        /// <summary>采样 area 内、但不在 hole（本窗口）内的像素平均值。</summary>
        private bool TrySampleOutside(Rectangle area, Rectangle hole, out Color average, out int count)
        {
            average = Color.Empty;
            count = 0;
            IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;

            IntPtr mem = IntPtr.Zero;
            IntPtr bmp = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                mem = NativeMethods.CreateCompatibleDC(screen);
                bmp = NativeMethods.CreateCompatibleBitmap(screen, area.Width, area.Height);
                if (mem == IntPtr.Zero || bmp == IntPtr.Zero) return false;
                old = NativeMethods.SelectObject(mem, bmp);
                if (!NativeMethods.BitBlt(mem, 0, 0, area.Width, area.Height, screen, area.X, area.Y, 0x00CC0020))
                {
                    return false;
                }

                var bmi = new NativeMethods.BITMAPINFO();
                bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(NativeMethods.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = area.Width;
                bmi.bmiHeader.biHeight = -area.Height;
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0;

                var pixels = new byte[area.Width * area.Height * 4];
                if (NativeMethods.GetDIBits(mem, bmp, 0, (uint)area.Height, pixels, ref bmi, 0) == 0) return false;

                long sr = 0, sg = 0, sb = 0;
                int n = 0;
                for (int y = 0; y < area.Height; y++)
                {
                    int sy = area.Y + y;
                    if (sy >= hole.Top && sy < hole.Bottom)
                    {
                        // 这一行中间那段属于本窗口，整段跳过，只取左右两条。
                        int rowStart = y * area.Width;
                        int leftEnd = hole.Left - area.X;
                        int rightStart = hole.Right - area.X;
                        for (int x = 0; x < area.Width; x++)
                        {
                            if (x >= leftEnd && x < rightStart) continue;
                            int p = (rowStart + x) * 4;
                            sb += pixels[p];
                            sg += pixels[p + 1];
                            sr += pixels[p + 2];
                            n++;
                        }
                    }
                    else
                    {
                        int rowStart = y * area.Width;
                        for (int x = 0; x < area.Width; x++)
                        {
                            int p = (rowStart + x) * 4;
                            sb += pixels[p];
                            sg += pixels[p + 1];
                            sr += pixels[p + 2];
                            n++;
                        }
                    }
                }

                if (n == 0) return false;
                average = Color.FromArgb(255, (int)(sr / n), (int)(sg / n), (int)(sb / n));
                count = n;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (old != IntPtr.Zero && mem != IntPtr.Zero) NativeMethods.SelectObject(mem, old);
                if (bmp != IntPtr.Zero) NativeMethods.DeleteObject(bmp);
                if (mem != IntPtr.Zero) NativeMethods.DeleteDC(mem);
                NativeMethods.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        /// <summary>把鼠标穿透状态写到窗口扩展样式（WS_EX_TRANSPARENT）。</summary>
        /// <summary>卡片本体（不含阴影留白）在屏幕上的矩形，物理像素。</summary>
        private Rectangle CardScreenRect()
        {
            int pad = (int)Math.Round(ShadowPad * scale);
            return new Rectangle(
                Left + pad,
                Top + pad,
                (int)Math.Round(CardWidth * scale),
                (int)Math.Round(CardHeight * scale));
        }

        /// <summary>
        /// 悬停解锁：穿透状态下鼠标停在卡片上满 3 秒就解除穿透（可以直接拖），
        /// 鼠标移出卡片满 1 秒再自动锁回穿透。菜单展开或拖动过程中不参与计时，
        /// 免得设置到一半被锁回去。
        /// </summary>
        private void HoverTick()
        {
            if (!Visible || !IsHandleCreated) return;
            if (modalOpen) return;
            if ((menu != null && menu.Visible) || (trayMenu != null && trayMenu.Visible))
            {
                CloseMenusOnOutsideClick();
                    SetDwellStep(0);
                return;
            }

            bool inside = CardScreenRect().Contains(Cursor.Position);
            int now = Environment.TickCount;   // 用真实时间算，避免定时器抖动让“1 秒”变 1.5 秒

            if (clickThrough)
            {
                if (inside)
                {
                    if (hoverInsideSince < 0) hoverInsideSince = now;
                    int held = now - hoverInsideSince;
                    if (held >= HoverUnlockMs)
                    {
                        hoverInsideSince = -1;
                                    SetDwellStep(0);
                        hoverUnlocked = true;
                        SetClickThrough(false, false);
                        return;
                    }
                    SetDwellStep(Math.Min(10, held * 10 / HoverUnlockMs));
                }
                else
                {
                    hoverInsideSince = -1;
                            SetDwellStep(0);
                }
                return;
            }

            if (!hoverUnlocked) return;
            if (inside || mouseDown)
            {
                hoverAwaySince = -1;
                hoverAwayMs = 0;
                return;
            }
            if (hoverAwaySince < 0) hoverAwaySince = now;
            hoverAwayMs = now - hoverAwaySince;
            if (hoverAwayMs >= HoverRelockMs)
            {
                hoverAwaySince = -1;
                hoverAwayMs = 0;
                hoverUnlocked = false;
                SavePositionIfMoved();
                SetClickThrough(true, false);
            }
        }

        /// <summary>
        /// 卡片永不激活，菜单收不到常规的失焦消息，鼠标在菜单外按下时得自己收起来。
        /// </summary>
        private void CloseMenusOnOutsideClick()
        {
            bool down = (NativeMethods.GetAsyncKeyState(0x01) & 0x8000) != 0 ||
                        (NativeMethods.GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (down && !pointerDown)
            {
                Point p = Cursor.Position;
                if (menu != null && menu.Visible && !menu.Bounds.Contains(p)) menu.Close();
                if (trayMenu != null && trayMenu.Visible && !trayMenu.Bounds.Contains(p)) trayMenu.Close();
            }
            pointerDown = down;
        }

        /// <summary>悬停进度（0–10 格）变了才重绘，避免每秒刷几十帧。</summary>
        private void SetDwellStep(int step)
        {
            if (step != dwellStep) Log.Write("Dwell " + step);
            if (dwellStep == step) return;
            dwellStep = step;
            lastSignature = null;
            Render(true);
        }

        private void ApplyClickThroughStyle()
        {
            if (!IsHandleCreated) return;
            const int GWL_EXSTYLE = -20;
            const int WS_EX_TRANSPARENT = 0x00000020;
            int ex = NativeMethods.GetWindowLong(Handle, GWL_EXSTYLE);
            if (clickThrough) ex |= WS_EX_TRANSPARENT;
            else ex &= ~WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLong(Handle, GWL_EXSTYLE, ex);
            Log.Write("ApplyClickThrough=" + clickThrough + " ex=0x" + ex.ToString("X8"));
        }

        /// <summary>切换穿透后立刻重绘（解锁时出现虚线框）。</summary>
        private void ApplyClickThrough()
        {
            if (!IsHandleCreated) return;
            ApplyClickThroughStyle();
            lastSignature = null;
            Render(true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 第一帧就开始穿透，避免刚显示时误拦点击。
            ApplyClickThroughStyle();
        }

        /// <summary>临时解锁：可以拖动/右键，30 秒后自动恢复穿透。</summary>
        private void SetClickThrough(bool value, bool persist)
        {
            clickThrough = value;
            if (persist)
            {
                settings.ClickThrough = value;
                settings.Save();
            }
            ApplyClickThrough();
            if (value)
            {
                // 锁回穿透后菜单收不到外部点击，必须主动关掉，否则会一直悬在卡片上。
                hoverUnlocked = false;
                hoverAwayMs = 0;
                if (menu != null && menu.Visible) menu.Close();
                if (trayMenu != null && trayMenu.Visible) trayMenu.Close();
            }
            if (!value && !hoverUnlocked)
            {
                if (unlockTimer == null)
                {
                    unlockTimer = new System.Windows.Forms.Timer();
                    unlockTimer.Interval = 30000;
                    unlockTimer.Tick += delegate
                    {
                        unlockTimer.Stop();
                        SavePositionIfMoved();
                        SetClickThrough(true, true);
                    };
                }
                unlockTimer.Stop();
                unlockTimer.Start();
            }
            else if (unlockTimer != null)
            {
                unlockTimer.Stop();
            }
        }

        private void SavePositionIfMoved()
        {
            try
            {
                int pad = (int)Math.Round(ShadowPad * scale);
                Rectangle work = CurrentWorkArea();
                settings.MarginRight = (int)Math.Round((work.Right - (Right - pad)) / (double)scale);
                settings.MarginTop = (int)Math.Round((Top + pad - work.Top) / (double)scale);
                settings.Save();
            }
            catch
            {
            }
        }

        private Rectangle CardRect()
        {
            int pad = (int)Math.Round(ShadowPad * scale);
            return new Rectangle(pad, pad, (int)Math.Round(CardWidth * scale), (int)Math.Round(CardHeight * scale));
        }

        private void PushBitmap(Bitmap bitmap)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr dib = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                var bmi = new NativeMethods.BITMAPINFO();
                bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(NativeMethods.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = bitmap.Width;
                bmi.bmiHeader.biHeight = -bitmap.Height; // 自上而下
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                IntPtr bits;
                dib = NativeMethods.CreateDIBSection(memDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) return;
                old = NativeMethods.SelectObject(memDc, dib);

                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int w = bitmap.Width;
                    int h = bitmap.Height;
                    int stride = data.Stride;
                    byte[] src = new byte[stride * h];
                    Marshal.Copy(data.Scan0, src, 0, src.Length);
                    byte[] dst = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                    {
                        int s = y * stride;
                        int d = y * w * 4;
                        for (int x = 0; x < w; x++, s += 4, d += 4)
                        {
                            byte b = src[s];
                            byte gg = src[s + 1];
                            byte r = src[s + 2];
                            byte a = src[s + 3];
                            if (a != 0 && a != 255)
                            {
                                b = (byte)(b * a / 255);
                                gg = (byte)(gg * a / 255);
                                r = (byte)(r * a / 255);
                            }
                            dst[d] = b;
                            dst[d + 1] = gg;
                            dst[d + 2] = r;
                            dst[d + 3] = a;
                        }
                    }
                    Marshal.Copy(dst, 0, bits, dst.Length);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                var size = new NativeMethods.SIZE(bitmap.Width, bitmap.Height);
                var srcPt = new NativeMethods.POINT(0, 0);
                var top = new NativeMethods.POINT(Left, Top);
                var blend = new NativeMethods.BLENDFUNCTION();
                blend.BlendOp = 0;   // AC_SRC_OVER
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1; // AC_SRC_ALPHA

                bool ok = NativeMethods.UpdateLayeredWindow(Handle, screenDc, ref top, ref size, memDc, ref srcPt, 0, ref blend, 2);
                Log.Write("PushBitmap " + bitmap.Width + "x" + bitmap.Height + " at " + Left + "," + Top +
                    " ok=" + ok + " err=" + Marshal.GetLastWin32Error());
            }
            finally
            {
                if (old != IntPtr.Zero) NativeMethods.SelectObject(memDc, old);
                if (dib != IntPtr.Zero) NativeMethods.DeleteObject(dib);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void PlaceFromSettings()
        {
            int pad = (int)Math.Round(ShadowPad * scale);
            int cardW = (int)Math.Round(CardWidth * scale);
            int cardH = (int)Math.Round(CardHeight * scale);
            int w = cardW + pad * 2;
            int h = cardH + pad * 2;
            Rectangle work = CurrentWorkArea();
            Rectangle virtualScreen = SystemInformation.VirtualScreen;

            // 边距以“卡片”为准，而不是含阴影的窗口，这样看到的留白才是设置里的数字。
            int cardRight = work.Right - (int)Math.Round(settings.MarginRight * scale);
            int cardTop = work.Top + (int)Math.Round(settings.MarginTop * scale);
            int x = cardRight - cardW - pad;
            int y = cardTop - pad;

            Log.Write("Place margins=" + settings.MarginRight + "," + settings.MarginTop + " work=" + work + " virtual=" + virtualScreen + " scale=" + scale.ToString("0.###") + " -> " + x + "," + y + " " + w + "x" + h);
            x = Math.Max(virtualScreen.Left - w + 80, Math.Min(x, virtualScreen.Right - 80));
            y = Math.Max(virtualScreen.Top - pad, Math.Min(y, virtualScreen.Bottom - 80));
            SetBounds(x, y, w, h);
        }

        private Rectangle CurrentWorkArea()
        {
            try
            {
                return Screen.FromRectangle(Bounds).WorkingArea;
            }
            catch
            {
                return Screen.PrimaryScreen.WorkingArea;
            }
        }

        private void KeepOnTop()
        {
            if (!TopMost) return;
            if (modalOpen) return; // 关于等模态框自己在前，别把它盖掉
            IntPtr openMenu = OpenedMenuHandle();
            if (openMenu != IntPtr.Zero)
            {
                // 菜单打开期间把菜单顶到最上层，卡片保持在其下方。
                RaiseTopMost(openMenu);
                return;
            }
            RaiseTopMost(Handle);
        }

        private static void RaiseTopMost(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0,
                0x0002 | 0x0001 | 0x0010); // SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
        }

        /// <summary>当前打开着的设置菜单窗口（没有则返回 Zero）。</summary>
        private IntPtr OpenedMenuHandle()
        {
            if (menu != null && menu.Visible) return menu.Handle;
            if (trayMenu != null && trayMenu.Visible) return trayMenu.Handle;
            return IntPtr.Zero;
        }

        /// <summary>带模态标记的提示框：期间不抢焦点层级，关闭后恢复卡片置顶。</summary>
        private void ShowModalMessage(string text, MessageBoxIcon icon)
        {
            modalOpen = true;
            try
            {
                MessageBox.Show(this, text, "Xbox 手柄电量", MessageBoxButtons.OK, icon);
            }
            finally
            {
                modalOpen = false;
                lastSignature = null;
                Render(true);
                KeepOnTop();
            }
        }

        // ------------------------------------------------------------------
        // 鼠标：拖动 / 单击切换 / 右键菜单
        // ------------------------------------------------------------------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Log.Write("MouseDown " + e.Button + " " + e.Location);
            if (e.Button == MouseButtons.Left && CardRect().Contains(e.Location))
            {
                mouseDown = true;
                dragMoved = false;
                dragStartScreen = Cursor.Position;
                dragStartBounds = Bounds;
                Capture = true;                    // 保证拖到卡片外面松手也能收到 MouseUp
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!mouseDown) return;
            mouseDown = false;
            if (dragMoved) SavePositionIfMoved();
            Log.Write("CaptureLost");
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!mouseDown) return;
            Point now = Cursor.Position;
            int dx = now.X - dragStartScreen.X;
            int dy = now.Y - dragStartScreen.Y;
            if (!dragMoved && Math.Abs(dx) + Math.Abs(dy) < 4) return;
            dragMoved = true;
            SetBounds(dragStartBounds.X + dx, dragStartBounds.Y + dy, dragStartBounds.Width, dragStartBounds.Height);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Log.Write("MouseUp " + e.Button + " " + e.Location);
            if (e.Button == MouseButtons.Left && mouseDown)
            {
                mouseDown = false;
                Capture = false;
                if (dragMoved)
                {
                    SavePositionIfMoved();
                }
                else if (CardRect().Contains(e.Location))
                {
                    Log.Write("ClickCard controllers=" + controllers.Count + " active=" + active);
                    if (controllers.Count > 1)
                    {
                        active = (active + 1) % controllers.Count;
                        Log.Write("CycleTo active=" + active);
                    }
                    Poll();
                }
            }
            else if (e.Button == MouseButtons.Right && CardRect().Contains(e.Location))
            {
                if (menu != null)
                {
                    menu.Show(this, e.Location);
                    RaiseTopMost(menu.Handle);
                }
            }
        }

        /// <summary>改卡片不透明度（0 = 全透明只剩文字，100 = 不透明）。不落盘，由调用方决定保存时机。</summary>
        private void ApplyOpacity(int percent)
        {
            int v = Math.Max(0, Math.Min(100, percent));
            if (settings.Opacity == v) return;
            settings.Opacity = v;
            lastSignature = null;
            Render(true);
        }
        private ContextMenuStrip CreateMenu(bool tray)
        {
            var menu = new ContextMenuStrip();
            menu.Font = new Font(MenuFamily(), 9f);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.DropShadowEnabled = true;
            menu.RenderMode = ToolStripRenderMode.Professional;
            menu.Renderer = new WidgetMenuRenderer(delegate { return darkTheme; });
            menu.Opened += delegate { Log.Write("menu opened " + menu.Width + "x" + menu.Height); RaiseTopMost(menu.Handle); };
            menu.Closed += delegate { Log.Write("menu closed"); settings.Save(); KeepOnTop(); };

            showItem = new ToolStripMenuItem("隐藏手柄电量");
            showItem.Click += delegate { if (Visible) Hide(); else ShowWidget(); };
            if (tray) menu.Items.Add(showItem);

            var lockItem = new ToolStripMenuItem("锁定位置（鼠标穿透）");
            lockItem.Click += delegate { SetClickThrough(!clickThrough, true); };
            menu.Items.Add(lockItem);

            var refresh = new ToolStripMenuItem("刷新");
            refresh.Click += delegate { Poll(); };
            menu.Items.Add(refresh);

            var pin = new ToolStripMenuItem("始终置顶");
            pin.CheckOnClick = false;
            pin.Click += delegate
            {
                settings.TopMost = !settings.TopMost;
                TopMost = settings.TopMost;
                settings.Save();
                if (settings.TopMost) KeepOnTop();
                lastSignature = null;
                Render(true);
            };
            menu.Items.Add(pin);

            var adapt = new ToolStripMenuItem("跟随窗口配色");
            adapt.Click += delegate
            {
                settings.AutoAdapt = !settings.AutoAdapt;
                settings.Save();
                lastAdaptSignature = string.Empty;
                Poll();
            };
            menu.Items.Add(adapt);

            var opacityLabel = new ToolStripLabel("卡片透明度 100%");
            opacityLabel.Margin = new Padding(10, 2, 4, 0);
            menu.Items.Add(opacityLabel);

            var opacitySlider = new OpacitySlider(
                delegate { return darkTheme; },
                delegate { return darkTheme ? Color.FromArgb(30, 32, 39) : Color.FromArgb(252, 252, 254); },
                1f, settings.Opacity);
            opacitySlider.ValueChanged += delegate
            {
                if (suppressOpacitySync) return;
                ApplyOpacity(opacitySlider.Value);
                opacityLabel.Text = "卡片透明度 " + settings.Opacity + "%";
            };
            opacitySlider.MouseUp += delegate { settings.Save(); };
            opacitySlider.KeyUp += delegate { settings.Save(); };

            var opacityHost = new ToolStripControlHost(opacitySlider);
            opacityHost.AutoSize = false;
            opacityHost.Size = new Size(230, 34);
            opacityHost.Margin = new Padding(8, 0, 8, 0);
            menu.Items.Add(opacityHost);

            var opacityHint = new ToolStripLabel("0 = 全透明 · 100 = 不透明");
            opacityHint.Enabled = false;
            opacityHint.Margin = new Padding(10, 0, 4, 2);
            menu.Items.Add(opacityHint);

            var hide = new ToolStripMenuItem("手柄未连接时隐藏");
            hide.Click += delegate
            {
                settings.HideWhenDisconnected = !settings.HideWhenDisconnected;
                settings.Save();
                Poll();
            };
            menu.Items.Add(hide);

            var startup = new ToolStripMenuItem("开机自动启动");
            startup.Click += delegate
            {
                bool enabled = StartupRegistration.IsEnabled();
                StartupRegistration.Set(!enabled);
                if (!enabled && !StartupRegistration.IsEnabled())
                {
                    ShowModalMessage("无法写入开机启动项，可能被安全软件拦截。", MessageBoxIcon.Warning);
                }
            };
            menu.Items.Add(startup);

            menu.Items.Add(new ToolStripSeparator());

            var reset = new ToolStripMenuItem("重置到右上角");
            reset.Click += delegate
            {
                settings.MarginRight = 12;
                settings.MarginTop = 8;
                settings.Save();
                PlaceFromSettings();
            };
            menu.Items.Add(reset);

            var about = new ToolStripMenuItem("关于");
            about.Click += delegate
            {
                ShowModalMessage(
                    "Xbox 手柄电量 1.1.0\n\n" +
                    "· 左键单击：多手柄时切换手柄\n" +
                    "· 悬停 3 秒：临时解锁，可以直接拖动\n" +
                    "· 移开 1 秒：自动恢复鼠标穿透\n" +
                    "· 右键：设置（解锁后可用）\n" +
                    "· 默认鼠标穿透，不拦任何点击\n\n" +
                    (xinput != null ? "XInput 来源：" + xinput.LoadedFrom : "XInput 不可用") + "\n" +
                    "DualSense（DS5）：HID 直读，无需驱动",
                    MessageBoxIcon.Information);
            };
            menu.Items.Add(about);

            menu.Items.Add(new ToolStripSeparator());

            var quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { Close(); };
            menu.Items.Add(quit);

            menu.Opening += delegate
            {
                pin.Checked = settings.TopMost;
                hide.Checked = settings.HideWhenDisconnected;
                startup.Checked = StartupRegistration.IsEnabled();
                refresh.Text = controllers.Count > 1 && active < controllers.Count
                    ? "刷新（当前 P" + (controllers[active].Index + 1) + "）"
                    : "刷新";
                if (showItem != null) showItem.Text = Visible ? "隐藏手柄电量" : "显示手柄电量";
                lockItem.Checked = clickThrough;
                adapt.Checked = settings.AutoAdapt;
                opacitySlider.UiScale = scale;
                int hostW = (int)Math.Round(210 * scale) + (int)Math.Round(26 * scale);
                int hostH = (int)Math.Round(34 * scale);
                if (opacityHost.Size.Width != hostW || opacityHost.Size.Height != hostH)
                {
                    opacityHost.Size = new Size(hostW, hostH);
                }
                suppressOpacitySync = true;
                opacitySlider.Value = Math.Max(0, Math.Min(100, settings.Opacity));
                suppressOpacitySync = false;
                opacityLabel.Text = "卡片透明度 " + settings.Opacity + "%";
            };

            return menu;
        }

        /// <summary>右下角托盘图标：隐藏后仍能打开菜单。</summary>
        private void CreateTray()
        {
            try
            {
                Icon icon;
                try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                catch { icon = SystemIcons.Application; }
                tray = new NotifyIcon();
                tray.Icon = icon ?? SystemIcons.Application;
                tray.Text = "Xbox 手柄电量";
                tray.ContextMenuStrip = trayMenu;
                tray.Visible = true;
                tray.DoubleClick += delegate { ShowWidget(); };
            }
            catch (Exception ex)
            {
                Log.Write("tray failed: " + ex.Message);
            }
        }

        private void ShowWidget()
        {
            if (!Visible) Show();
            TopMost = settings.TopMost;
            if (settings.TopMost) KeepOnTop();
            lastSignature = null;
            Render(true);
        }
    }

    /// <summary>右键菜单的扁平化绘制，颜色跟随卡片主题。</summary>
    /// <summary>
    /// 0–100 的透明度滑杆：自绘，跟随菜单深浅色，拖到哪就实时改到哪。
    /// 用自绘控件而不是 WinForms 的 TrackBar，是为了和卡片的玻璃风格、深色菜单保持一致。
    /// </summary>
    internal sealed class OpacitySlider : Control
    {
        private readonly Func<bool> isDark;
        private readonly Func<Color> background;
        private float uiScale;
        private int value;
        private bool dragging;

        public OpacitySlider(Func<bool> isDark, Func<Color> background, float uiScale, int value)
        {
            this.isDark = isDark;
            this.background = background;
            this.uiScale = uiScale <= 0f ? 1f : uiScale;
            this.value = Math.Max(0, Math.Min(100, value));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        public event EventHandler ValueChanged;

        /// <summary>跟随窗口 DPI 调整滑杆粗细；菜单每次打开时由 WidgetForm 刷新。</summary>
        public float UiScale
        {
            get { return uiScale; }
            set
            {
                float v = value <= 0f ? 1f : value;
                if (Math.Abs(v - uiScale) < 0.01f) return;
                uiScale = v;
                Invalidate();
            }
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(0, Math.Min(100, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                var handler = ValueChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private int PadX { get { return (int)Math.Round(10f * uiScale); } }

        private int TrackH { get { return Math.Max(4, (int)Math.Round(5f * uiScale)); } }

        private float TrackLeft { get { return PadX; } }

        private float TrackWidth { get { return Math.Max(1f, Width - PadX * 2); } }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 滑杆嵌在菜单里，底色必须和下拉菜单一致，否则会出现一条浅灰色的带。
            e.Graphics.Clear(background != null ? background() : BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool dark = isDark();
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float mid = Height / 2f;
            int th = TrackH;
            var track = new RectangleF(TrackLeft, mid - th / 2f, TrackWidth, th);
            using (GraphicsPath path = RoundedBar(track, th / 2f))
            using (var brush = new SolidBrush(dark ? Color.FromArgb(255, 60, 64, 76) : Color.FromArgb(255, 221, 225, 233)))
            {
                g.FillPath(brush, path);
            }

            float ratio = value / 100f;
            if (ratio > 0f)
            {
                float fillW = Math.Max(th, TrackWidth * ratio);
                var fill = new RectangleF(TrackLeft, mid - th / 2f, fillW, th);
                using (GraphicsPath path = RoundedBar(fill, th / 2f))
                using (var brush = new SolidBrush(Color.FromArgb(255, 84, 145, 255)))
                {
                    g.FillPath(brush, path);
                }
            }

            float cx = TrackLeft + TrackWidth * ratio;
            float r = Math.Max(5f, 7f * uiScale);
            using (var brush = new SolidBrush(dark ? Color.FromArgb(255, 240, 242, 247) : Color.White))
            {
                g.FillEllipse(brush, cx - r, mid - r, r * 2f, r * 2f);
            }
            using (var pen = new Pen(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(38, 15, 23, 42), Math.Max(1f, uiScale)))
            {
                g.DrawEllipse(pen, cx - r, mid - r, r * 2f, r * 2f);
            }
        }

        private static GraphicsPath RoundedBar(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 90f, 180f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 180f);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragging = true;
                Capture = true;
                Focus();
                SetFromX(e.X);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) SetFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging)
            {
                dragging = false;
                Capture = false;
                SetFromX(e.X);
            }
            base.OnMouseUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) { Value--; e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Value++; e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { Value = 0; e.Handled = true; }
            else if (e.KeyCode == Keys.End) { Value = 100; e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { Value -= 10; e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { Value += 10; e.Handled = true; }
            base.OnKeyDown(e);
        }

        private void SetFromX(int x)
        {
            float ratio = (x - TrackLeft) / TrackWidth;
            Value = (int)Math.Round(Math.Max(0f, Math.Min(1f, ratio)) * 100f);
        }
    }
    internal sealed class WidgetMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly Func<bool> isDark;

        public WidgetMenuRenderer(Func<bool> isDark)
            : base(new WidgetColorTable(isDark))
        {
            this.isDark = isDark;
            RoundedEdges = false;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item as ToolStripMenuItem;
            if (item == null || !item.Selected) return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
            using (var path = RoundedPath(r, 5f))
            using (var brush = new SolidBrush(isDark() ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(224, 236, 240, 250)))
            {
                g.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = e.ImageRectangle;
            var r = new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4);
            using (var path = RoundedPath(r, 4f))
            using (var brush = new SolidBrush(Color.FromArgb(84, 145, 255)))
            {
                g.FillPath(brush, path);
            }

            using (var pen = new Pen(Color.White, Math.Max(1.4f, e.Item.Height / 15f)))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                float cx = r.X + r.Width / 2f;
                float cy = r.Y + r.Height / 2f;
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(cx - r.Width * 0.24f, cy + r.Height * 0.02f),
                    new PointF(cx - r.Width * 0.05f, cy + r.Height * 0.20f),
                    new PointF(cx + r.Width * 0.26f, cy - r.Height * 0.20f)
                });
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled
                ? (isDark() ? Color.FromArgb(110, 114, 124) : Color.FromArgb(165, 169, 178))
                : (isDark() ? Color.FromArgb(240, 242, 247) : Color.FromArgb(26, 28, 34));
            base.OnRenderItemText(e);
        }

        private static GraphicsPath RoundedPath(Rectangle r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Min(radius * 2f, r.Width), r.Height);
            if (d < 1f) d = 1f;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class WidgetColorTable : ProfessionalColorTable
    {
        private readonly Func<bool> isDark;

        public WidgetColorTable(Func<bool> isDark)
        {
            this.isDark = isDark;
        }

        public override Color ToolStripDropDownBackground
        {
            get { return isDark() ? Color.FromArgb(30, 32, 39) : Color.FromArgb(252, 252, 254); }
        }

        public override Color MenuBorder
        {
            get { return isDark() ? Color.FromArgb(58, 62, 74) : Color.FromArgb(226, 228, 235); }
        }

        public override Color MenuItemBorder
        {
            get { return Color.Transparent; }
        }

        public override Color ImageMarginGradientBegin
        {
            get { return ToolStripDropDownBackground; }
        }

        public override Color ImageMarginGradientMiddle
        {
            get { return ToolStripDropDownBackground; }
        }

        public override Color ImageMarginGradientEnd
        {
            get { return ToolStripDropDownBackground; }
        }

        public override Color MenuItemPressedGradientBegin
        {
            get { return ToolStripDropDownBackground; }
        }

        public override Color MenuItemPressedGradientEnd
        {
            get { return ToolStripDropDownBackground; }
        }

        public override Color MenuItemSelected
        {
            get { return isDark() ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(224, 236, 240, 250); }
        }

        public override Color MenuItemSelectedGradientBegin
        {
            get { return MenuItemSelected; }
        }

        public override Color MenuItemSelectedGradientEnd
        {
            get { return MenuItemSelected; }
        }

        public override Color SeparatorDark
        {
            get { return isDark() ? Color.FromArgb(54, 58, 68) : Color.FromArgb(232, 234, 240); }
        }

        public override Color SeparatorLight
        {
            get { return SeparatorDark; }
        }
    }

    internal static class StartupRegistration
    {
        private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "XboxBatteryWidget";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunPath))
                {
                    if (key == null) return false;
                    var value = key.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(value);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void Set(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunPath, true))
                {
                    if (key == null) return;
                    if (enabled) key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\" --startup");
                    else key.DeleteValue(ValueName, false);
                }
            }
            catch
            {
            }
        }
    }

    internal static class Theme
    {
        public static bool IsDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key == null) return true;
                    object value = key.GetValue("AppsUseLightTheme");
                    if (value is int) return (int)value == 0;
                }
            }
            catch
            {
            }
            return true;
        }
    }

    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public int bmiColors;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

        [DllImport("gdi32.dll")]
        public static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint start, uint lines, byte[] bits,
            ref BITMAPINFO bmi, uint usage);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits,
            IntPtr hSection, uint offset);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        // ---- HID（DualSense / DS5）----

        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 0x00000001;
        public const uint FILE_SHARE_WRITE = 0x00000002;
        public const uint OPEN_EXISTING = 3;
        public const uint DIGCF_PRESENT = 0x00000002;
        public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, int nNumberOfBytesToRead,
            out int lpNumberOfBytesRead, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
            ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet,
            ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData,
            int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(ref Guid hidGuid);

        [DllImport("hid.dll")]
        public static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll")]
        public static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll")]
        public static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsedData, IntPtr capabilities);

        [DllImport("hid.dll", CharSet = CharSet.Unicode)]
        public static extern bool HidD_GetProductString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);
    }
}
