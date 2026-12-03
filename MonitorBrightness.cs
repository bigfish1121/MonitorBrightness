// 螢幕亮度調整工具（常駐右下角系統匣）
// 外接螢幕：DDC/CI（需在螢幕 OSD 選單中開啟 DDC/CI）
// 筆電內建螢幕：Windows WMI
//
// 用 Windows 內建的編譯器自行編譯（不需安裝任何東西）：
//   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /win32icon:app.ico
//     /r:System.Management.dll /out:MonitorBrightness.exe MonitorBrightness.cs

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("螢幕亮度")]
[assembly: AssemblyProduct("螢幕亮度")]
[assembly: AssemblyDescription("螢幕亮度")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool SetVCPFeature(IntPtr h, byte code, uint value);

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool DestroyPhysicalMonitor(IntPtr h);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr h);
}

class MonitorEntry
{
    public string Kind;      // "DDC" 或 "WMI"
    public string Name;
    public IntPtr Handle;
    public int Max;
    public int Current;
    public TrackBar Bar;
    public Label ValueLabel;
}

static class Brightness
{
    const byte VCP_BRIGHTNESS = 0x10;

    public static List<MonitorEntry> Detect()
    {
        List<MonitorEntry> list = new List<MonitorEntry>();

        // 筆電內建螢幕
        int wmi = WmiGet();
        if (wmi >= 0)
        {
            MonitorEntry e = new MonitorEntry();
            e.Kind = "WMI"; e.Name = "筆電內建螢幕"; e.Handle = IntPtr.Zero; e.Max = 100; e.Current = wmi;
            list.Add(e);
        }

        // 外接螢幕
        List<IntPtr> hmons = new List<IntPtr>();
        Native.MonitorEnumProc cb = delegate(IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d) { hmons.Add(h); return true; };
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
        GC.KeepAlive(cb);

        int idx = 0;
        foreach (IntPtr hm in hmons)
        {
            uint n;
            if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out n) || n == 0) continue;
            Native.PHYSICAL_MONITOR[] arr = new Native.PHYSICAL_MONITOR[n];
            if (!Native.GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
            foreach (Native.PHYSICAL_MONITOR pm in arr)
            {
                uint cur = 0, max = 0;
                bool ok = false;
                for (int i = 0; i < 3 && !ok; i++)
                {
                    ok = Native.GetVCPFeatureAndVCPFeatureReply(pm.hPhysicalMonitor, VCP_BRIGHTNESS, IntPtr.Zero, out cur, out max);
                    if (!ok) Thread.Sleep(60);
                }
                if (ok && max > 0)
                {
                    idx++;
                    string name = pm.szPhysicalMonitorDescription;
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Generic", StringComparison.OrdinalIgnoreCase))
                        name = "外接螢幕 " + idx;
                    MonitorEntry e = new MonitorEntry();
                    e.Kind = "DDC"; e.Name = name; e.Handle = pm.hPhysicalMonitor; e.Max = (int)max; e.Current = (int)cur;
                    list.Add(e);
                }
                else
                {
                    Native.DestroyPhysicalMonitor(pm.hPhysicalMonitor);
                }
            }
        }
        return list;
    }

    public static int Get(MonitorEntry e)
    {
        if (e.Kind == "WMI") return WmiGet();
        uint cur, max;
        if (Native.GetVCPFeatureAndVCPFeatureReply(e.Handle, VCP_BRIGHTNESS, IntPtr.Zero, out cur, out max)) return (int)cur;
        return -1;
    }

    // 回傳是否成功；外接螢幕失敗通常代表連線已失效
    public static bool Set(MonitorEntry e, int value)
    {
        if (e.Kind == "WMI") { WmiSet(value); return true; }
        if (Native.SetVCPFeature(e.Handle, VCP_BRIGHTNESS, (uint)value)) return true;
        Thread.Sleep(50);
        return Native.SetVCPFeature(e.Handle, VCP_BRIGHTNESS, (uint)value);
    }

    public static void Release(MonitorEntry e)
    {
        if (e.Kind == "DDC" && e.Handle != IntPtr.Zero)
        {
            Native.DestroyPhysicalMonitor(e.Handle);
            e.Handle = IntPtr.Zero;
        }
    }

    static int WmiGet()
    {
        try
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("WmiMonitorBrightness")))
            {
                foreach (ManagementObject o in s.Get())
                {
                    using (o) { return Convert.ToInt32(o["CurrentBrightness"]); }
                }
            }
        }
        catch { }
        return -1;
    }

    static void WmiSet(int value)
    {
        try
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("WmiMonitorBrightnessMethods")))
            {
                foreach (ManagementObject o in s.Get())
                {
                    using (o) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)value }); }
                    break;
                }
            }
        }
        catch { }
    }
}

class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "MonitorBrightness";

    readonly float scale;
    readonly Form form;
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer;
    readonly System.Windows.Forms.Timer rescanTimer;
    DateTime lastRescan = DateTime.Now;
    readonly Dictionary<MonitorEntry, int> pending = new Dictionary<MonitorEntry, int>();
    readonly ToolStripMenuItem itemStartup;
    List<MonitorEntry> entries = new List<MonitorEntry>();
    bool suppress;
    bool allowExit;
    DateTime lastHide = DateTime.MinValue;
    IntPtr trayIconHandle;

    int S(int v) { return (int)Math.Round(v * scale); }

    public TrayApp(bool startup)
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 150;
        timer.Tick += delegate { FlushPending(); };

        // 螢幕插拔、解析度變更、睡眠喚醒後，延遲幾秒再重新偵測（螢幕剛喚醒時還不會回應 DDC/CI）
        rescanTimer = new System.Windows.Forms.Timer();
        rescanTimer.Interval = 3000;
        rescanTimer.Tick += delegate { Rescan(); };

        form = new Form();
        form.Text = "螢幕亮度";
        form.FormBorderStyle = FormBorderStyle.FixedToolWindow;
        form.ShowInTaskbar = false;
        form.TopMost = true;
        form.StartPosition = FormStartPosition.Manual;
        form.KeyPreview = true;
        form.AutoScaleMode = AutoScaleMode.None;
        form.Font = new Font("Microsoft JhengHei UI", 10f);
        form.FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (!allowExit) { e.Cancel = true; form.Hide(); }
        };
        form.Deactivate += delegate { lastHide = DateTime.Now; form.Hide(); };
        form.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) form.Hide(); };

        BuildUI();

        IntPtr forceHandle = form.Handle; // 先建立視窗控制代碼，讓系統事件能轉回 UI 執行緒
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // 系統匣
        ContextMenuStrip menu = new ContextMenuStrip();
        ToolStripMenuItem itemOpen = new ToolStripMenuItem("開啟調整視窗");
        ToolStripMenuItem itemRescan = new ToolStripMenuItem("重新偵測螢幕");
        itemStartup = new ToolStripMenuItem("開機時自動啟動");
        ToolStripMenuItem itemExit = new ToolStripMenuItem("結束程式");
        itemOpen.Click += delegate { ShowPopup(); };
        itemRescan.Click += delegate { Rescan(); ShowPopup(); };
        itemStartup.Click += delegate { ToggleStartup(); };
        itemExit.Click += delegate { ExitApp(); };
        menu.Items.Add(itemOpen);
        menu.Items.Add(itemRescan);
        menu.Items.Add(itemStartup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(itemExit);
        itemStartup.Checked = IsStartupEnabled();

        tray = new NotifyIcon();
        tray.Icon = MakeSunIcon();
        tray.Text = "螢幕亮度調整";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (form.Visible) form.Hide();
            else if ((DateTime.Now - lastHide).TotalMilliseconds > 250) ShowPopup();
        };

        if (!startup)
            tray.ShowBalloonTip(3000, "螢幕亮度", "已在右下角執行，點太陽圖示即可調整亮度。", ToolTipIcon.Info);
    }

    void BuildUI()
    {
        timer.Stop();
        pending.Clear();
        foreach (MonitorEntry old in entries) Brightness.Release(old);

        form.SuspendLayout();
        while (form.Controls.Count > 0)
        {
            Control c = form.Controls[0];
            form.Controls.RemoveAt(0);
            c.Dispose();
        }

        entries = Brightness.Detect();
        int y = S(12);
        int width = S(440);

        if (entries.Count == 0)
        {
            Label msg = new Label();
            msg.Text = "找不到可調整亮度的螢幕。\n\n請確認：\n1. 外接螢幕的 OSD 選單中已開啟「DDC/CI」\n2. 連接線為 HDMI / DisplayPort / USB-C（部分轉接器或擴充座不支援）\n\n調整後請在右下角圖示按右鍵 →「重新偵測螢幕」。";
            msg.Location = new Point(S(14), y);
            msg.Size = new Size(width - S(28), S(150));
            form.Controls.Add(msg);
            y += S(160);
        }
        else
        {
            Font bold = new Font(form.Font, FontStyle.Bold);
            foreach (MonitorEntry entry in entries)
            {
                MonitorEntry en = entry;

                Label title = new Label();
                title.Text = en.Name;
                title.Font = bold;
                title.AutoSize = true;
                title.Location = new Point(S(14), y);
                form.Controls.Add(title);

                Label val = new Label();
                val.Location = new Point(S(370), y + S(30));
                val.Size = new Size(S(60), S(24));
                val.TextAlign = ContentAlignment.MiddleLeft;
                form.Controls.Add(val);
                en.ValueLabel = val;

                TrackBar bar = new TrackBar();
                bar.Location = new Point(S(10), y + S(26));
                bar.Size = new Size(S(355), S(45));
                bar.Minimum = 0;
                bar.Maximum = en.Max;
                bar.TickFrequency = Math.Max(1, en.Max / 10);
                bar.SmallChange = 1;
                bar.LargeChange = Math.Max(1, en.Max / 10);
                bar.Value = Math.Min(Math.Max(en.Current, 0), en.Max);
                en.Bar = bar;
                UpdateLabel(en);
                bar.ValueChanged += delegate
                {
                    UpdateLabel(en);
                    if (!suppress)
                    {
                        pending[en] = en.Bar.Value;
                        timer.Stop(); timer.Start();
                    }
                };
                form.Controls.Add(bar);

                y += S(84);
            }

            int bx = S(14);
            foreach (int p in new int[] { 0, 25, 50, 75, 100 })
            {
                int pct = p;
                Button btn = new Button();
                btn.Text = pct + "%";
                btn.Size = new Size(S(76), S(30));
                btn.Location = new Point(bx, y);
                btn.Click += delegate
                {
                    foreach (MonitorEntry e in entries)
                        e.Bar.Value = (int)Math.Round(e.Bar.Maximum * pct / 100.0);
                };
                form.Controls.Add(btn);
                bx += S(83);
            }
            y += S(42);
        }

        form.ClientSize = new Size(width, y);
        form.ResumeLayout();
    }

    static void UpdateLabel(MonitorEntry e)
    {
        e.ValueLabel.Text = (e.Bar.Value * 100 / e.Max) + "%";
    }

    void FlushPending()
    {
        timer.Stop();
        List<KeyValuePair<MonitorEntry, int>> items = new List<KeyValuePair<MonitorEntry, int>>(pending);
        pending.Clear();
        bool failed = false;
        foreach (KeyValuePair<MonitorEntry, int> kv in items)
            if (!Brightness.Set(kv.Key, kv.Value)) failed = true;

        // 送不出去多半是螢幕重新連接過、系統事件沒抓到，自動重新偵測一次
        // （10 秒內不重複，避免某些螢幕本來就不接受寫入時一直重來）
        if (failed && !allowExit && (DateTime.Now - lastRescan).TotalSeconds > 10)
        {
            rescanTimer.Stop();
            rescanTimer.Interval = 500;
            rescanTimer.Start();
        }
    }

    void OnDisplayChanged(object sender, EventArgs e)
    {
        ScheduleRescan(3000);
    }

    void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) ScheduleRescan(4000);
    }

    // 系統事件可能從其他執行緒觸發，也可能連續觸發好幾次，所以轉回 UI 執行緒並合併成一次
    void ScheduleRescan(int delayMs)
    {
        if (allowExit || form.IsDisposed) return;
        try
        {
            form.BeginInvoke((MethodInvoker)delegate
            {
                if (allowExit) return;
                rescanTimer.Stop();
                rescanTimer.Interval = delayMs;
                rescanTimer.Start();
            });
        }
        catch { }
    }

    void Rescan()
    {
        rescanTimer.Stop();
        if (allowExit) return;
        lastRescan = DateTime.Now;
        bool wasVisible = form.Visible;
        if (wasVisible) form.Hide();
        BuildUI();
        if (wasVisible) ShowPopup();
    }

    // 打開視窗時重新讀取目前亮度（例如用螢幕按鈕或 Fn 鍵改過）
    void RefreshValues()
    {
        if (pending.Count > 0) return;
        suppress = true;
        try
        {
            foreach (MonitorEntry e in entries)
            {
                int cur = Brightness.Get(e);
                if (cur >= 0) e.Bar.Value = Math.Min(cur, e.Bar.Maximum);
            }
        }
        finally { suppress = false; }
    }

    void ShowPopup()
    {
        // 如果剛好有重新偵測在排隊，先做完再打開，避免顯示到舊的螢幕
        if (rescanTimer.Enabled) Rescan();
        RefreshValues();
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        form.Location = new Point(wa.Right - form.Width - S(10), wa.Bottom - form.Height - S(10));
        form.Show();
        form.Activate();
    }

    bool IsStartupEnabled()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                string v = k == null ? null : k.GetValue(RunName) as string;
                return v != null && v.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
        catch { return false; }
    }

    void ToggleStartup()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (IsStartupEnabled()) k.DeleteValue(RunName, false);
                else k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" /startup");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("設定開機啟動失敗：" + ex.Message, "螢幕亮度", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        itemStartup.Checked = IsStartupEnabled();
    }

    void ExitApp()
    {
        timer.Stop();
        FlushPending();
        allowExit = true;
        rescanTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        tray.Visible = false;
        tray.Dispose();
        if (trayIconHandle != IntPtr.Zero) Native.DestroyIcon(trayIconHandle);
        form.Close();
        foreach (MonitorEntry e in entries) Brightness.Release(e);
        ExitThread();
    }

    Icon MakeSunIcon()
    {
        int sz = SystemInformation.SmallIconSize.Width;
        using (Bitmap bmp = new Bitmap(sz, sz))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float c = sz / 2f;
                float r = sz * 0.24f;
                Color gold = Color.FromArgb(255, 200, 40);
                using (SolidBrush b = new SolidBrush(gold))
                    g.FillEllipse(b, c - r, c - r, r * 2, r * 2);
                using (Pen p = new Pen(gold, Math.Max(1.5f, sz / 10f)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        float r1 = sz * 0.36f, r2 = sz * 0.47f;
                        g.DrawLine(p,
                            c + (float)(Math.Cos(a) * r1), c + (float)(Math.Sin(a) * r1),
                            c + (float)(Math.Cos(a) * r2), c + (float)(Math.Sin(a) * r2));
                    }
                }
            }
            trayIconHandle = bmp.GetHicon();
            return Icon.FromHandle(trayIconHandle);
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool createdNew;
        using (Mutex mutex = new Mutex(true, @"Local\MonitorBrightnessTray", out createdNew))
        {
            if (!createdNew)
            {
                MessageBox.Show("螢幕亮度工具已經在執行中，請點右下角的太陽圖示。", "螢幕亮度",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startup = false;
            foreach (string a in args)
                if (a.Equals("/startup", StringComparison.OrdinalIgnoreCase) || a.Equals("-startup", StringComparison.OrdinalIgnoreCase))
                    startup = true;

            Application.Run(new TrayApp(startup));
            mutex.ReleaseMutex();
        }
    }
}
