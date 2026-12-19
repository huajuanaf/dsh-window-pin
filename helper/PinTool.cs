using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("窗口置顶助手")]
[assembly: AssemblyDescription("把任意窗口钉在最上层")]
[assembly: AssemblyProduct("窗口置顶助手")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PinTool
{
    internal static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOPMOST = 0x00000008;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_NOOWNERZORDER = 0x0200;
        public const uint GA_ROOT = 2;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        public const uint SYNCHRONIZE = 0x00100000;
        public const uint WAIT_INFINITE = 0xFFFFFFFF;

        public static string GetTitle(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetClass(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    public class MainForm : Form
    {
        private const int HOTKEY_TOGGLE = 1;
        private const int HOTKEY_PICK = 2;
        private const int WM_HOTKEY = 0x0312;
        private const uint VK_T = 0x54;
        private const uint VK_P = 0x50;

        private sealed class PinnedItem
        {
            public IntPtr Hwnd;
            public string Title;
            public string ProcName;

            public override string ToString()
            {
                string t = string.IsNullOrEmpty(Title) ? "(无标题)" : Title;
                return string.IsNullOrEmpty(ProcName) ? t : t + "  —  " + ProcName;
            }
        }

        private readonly List<PinnedItem> pinned = new List<PinnedItem>();

        private Label lblTitle;
        private Label lblSub;
        private Button btnToggle;
        private Button btnPick;
        private Label lblStatus;
        private Label lblList;
        private ListBox lstPinned;
        private Button btnUnpin;
        private Button btnUnpinAll;
        private Label lblHint;
        private Button btnExit;

        private NotifyIcon tray;
        private ContextMenuStrip trayMenu;
        private Icon appIcon;
        private System.Windows.Forms.Timer uiTimer;
        private IntPtr lastExternal;
        private PickOverlay overlay;

        private bool toggleHotkeyOk;
        private bool pickHotkeyOk;
        private bool exitRequested;
        private bool trayHintShown;
        private bool statusIsError;
        private readonly bool backgroundMode;
        private readonly int parentPid;
        private EventWaitHandle stopEvent;

        public MainForm(bool background, int parentPid)
        {
            backgroundMode = background;
            this.parentPid = parentPid;

            // 单实例检查
            bool createdNew;
            Mutex mutex = new Mutex(true, "Local\\DshWindowPinTool", out createdNew);
            if (!createdNew && background)
            {
                // 插件热重载时旧助手可能还在退出，稍等它释放单实例锁
                try
                {
                    createdNew = mutex.WaitOne(2500);
                }
                catch (AbandonedMutexException)
                {
                    createdNew = true;
                }
            }
            if (!createdNew)
            {
                mutex.Dispose();
                if (!background)
                {
                    MessageBox.Show("窗口置顶助手已经在运行了（看右下角托盘图标）。", "窗口置顶助手",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                Environment.Exit(0);
                return;
            }
            AppDomain.CurrentDomain.SetData("PinToolMutex", mutex);

            appIcon = CreateAppIcon();

            Text = "窗口置顶助手";
            Icon = appIcon;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(356, 392);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(248, 249, 250);

            lblTitle = new Label();
            lblTitle.AutoSize = true;
            lblTitle.Text = "窗口置顶助手";
            lblTitle.Font = new Font(Font.FontFamily, 13F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(35, 35, 35);
            lblTitle.Location = new Point(14, 10);
            Controls.Add(lblTitle);

            lblSub = new Label();
            lblSub.AutoSize = true;
            lblSub.Text = "把任意窗口钉在最上层，切到别的程序也不会被盖住。";
            lblSub.ForeColor = Color.FromArgb(115, 115, 115);
            lblSub.Location = new Point(16, 40);
            Controls.Add(lblSub);

            btnToggle = MakeButton("置顶当前窗口  (Ctrl+Alt+T)", Color.FromArgb(40, 150, 70), Color.White, 0);
            btnToggle.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold);
            btnToggle.Location = new Point(16, 66);
            btnToggle.Size = new Size(324, 44);
            btnToggle.Click += OnToggleClick;
            Controls.Add(btnToggle);

            btnPick = MakeButton("点选窗口置顶 / 取消  (Ctrl+Alt+P)", Color.FromArgb(228, 235, 246), Color.FromArgb(30, 60, 110), 0);
            btnPick.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Regular);
            btnPick.Location = new Point(16, 116);
            btnPick.Size = new Size(324, 34);
            btnPick.Click += OnPickClick;
            Controls.Add(btnPick);

            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(16, 158);
            lblStatus.Size = new Size(324, 20);
            lblStatus.ForeColor = Color.FromArgb(90, 90, 90);
            lblStatus.Text = "就绪";
            lblStatus.AutoEllipsis = true;
            Controls.Add(lblStatus);

            lblList = new Label();
            lblList.AutoSize = true;
            lblList.Text = "已置顶的窗口（由本工具管理）：";
            lblList.ForeColor = Color.FromArgb(80, 80, 80);
            lblList.Location = new Point(16, 184);
            Controls.Add(lblList);

            lstPinned = new ListBox();
            lstPinned.Location = new Point(16, 206);
            lstPinned.Size = new Size(324, 92);
            lstPinned.Font = new Font(Font.FontFamily, 9F);
            lstPinned.HorizontalScrollbar = true;
            lstPinned.IntegralHeight = false;
            Controls.Add(lstPinned);

            btnUnpin = MakeSmallButton("取消置顶所选");
            btnUnpin.Location = new Point(16, 306);
            btnUnpin.Size = new Size(158, 30);
            btnUnpin.Click += OnUnpinSelected;
            Controls.Add(btnUnpin);

            btnUnpinAll = MakeSmallButton("全部取消置顶");
            btnUnpinAll.Location = new Point(182, 306);
            btnUnpinAll.Size = new Size(158, 30);
            btnUnpinAll.Click += OnUnpinAllClick;
            Controls.Add(btnUnpinAll);

            lblHint = new Label();
            lblHint.AutoSize = false;
            lblHint.Location = new Point(16, 344);
            lblHint.Size = new Size(224, 36);
            lblHint.ForeColor = Color.FromArgb(125, 125, 125);
            lblHint.Text = "关闭窗口会最小化到托盘，热键继续有效。";
            Controls.Add(lblHint);

            btnExit = MakeSmallButton("退出工具");
            btnExit.Location = new Point(250, 346);
            btnExit.Size = new Size(90, 28);
            btnExit.Click += delegate { ExitApp(); };
            Controls.Add(btnExit);

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("显示窗口", null, delegate { ShowFromTray(); });
            trayMenu.Items.Add("取消全部置顶", null, delegate { UnpinAll(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出", null, delegate { ExitApp(); });

            tray = new NotifyIcon();
            tray.Icon = appIcon;
            tray.Text = "窗口置顶助手";
            tray.ContextMenuStrip = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowFromTray(); };

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 300;
            uiTimer.Tick += OnUiTick;

            Shown += OnShown;
        }

        private static Button MakeButton(string text, Color back, Color fore, int borderSize)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = borderSize;
            b.BackColor = back;
            b.ForeColor = fore;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            return b;
        }

        private Button MakeSmallButton(string text)
        {
            Button b = MakeButton(text, Color.FromArgb(240, 242, 246), Color.FromArgb(50, 50, 50), 1);
            b.FlatAppearance.BorderColor = Color.FromArgb(200, 205, 214);
            b.Font = new Font(Font.FontFamily, 9F);
            return b;
        }

        private static Icon CreateAppIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush red = new SolidBrush(Color.FromArgb(220, 55, 48)))
                {
                    g.FillEllipse(red, 5, 3, 22, 22);
                    PointF[] pts = new PointF[] { new PointF(11, 20), new PointF(21, 20), new PointF(16, 31) };
                    g.FillPolygon(red, pts);
                }
                using (SolidBrush white = new SolidBrush(Color.White))
                {
                    g.FillEllipse(white, 12, 9, 8, 8);
                }
                IntPtr h = bmp.GetHicon();
                return Icon.FromHandle(h);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            toggleHotkeyOk = Native.RegisterHotKey(Handle, HOTKEY_TOGGLE,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, VK_T);
            pickHotkeyOk = Native.RegisterHotKey(Handle, HOTKEY_PICK,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, VK_P);

            if (backgroundMode)
            {
                try
                {
                    stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\DshWindowPinHelperStop");
                    Thread stopThread = new Thread(delegate()
                    {
                        try { stopEvent.WaitOne(); } catch { return; }
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                exitRequested = true;
                                Close();
                            });
                        }
                        catch { }
                    });
                    stopThread.IsBackground = true;
                    stopThread.Start();
                }
                catch { }

                if (parentPid > 0)
                {
                    Thread parentThread = new Thread(delegate()
                    {
                        IntPtr h = Native.OpenProcess(Native.SYNCHRONIZE, false, parentPid);
                        if (h == IntPtr.Zero) return;
                        try
                        {
                            Native.WaitForSingleObject(h, Native.WAIT_INFINITE);
                        }
                        finally
                        {
                            Native.CloseHandle(h);
                        }
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                exitRequested = true;
                                Close();
                            });
                        }
                        catch { }
                    });
                    parentThread.IsBackground = true;
                    parentThread.Start();
                }
            }

            uiTimer.Start();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (toggleHotkeyOk) { Native.UnregisterHotKey(Handle, HOTKEY_TOGGLE); toggleHotkeyOk = false; }
            if (pickHotkeyOk) { Native.UnregisterHotKey(Handle, HOTKEY_PICK); pickHotkeyOk = false; }
            base.OnHandleDestroyed(e);
        }

        private void OnShown(object sender, EventArgs e)
        {
            if (!toggleHotkeyOk || !pickHotkeyOk)
            {
                string msg = "热键被占用：";
                if (!toggleHotkeyOk) msg += " Ctrl+Alt+T";
                if (!pickHotkeyOk) msg += " Ctrl+Alt+P";
                msg += "，可用按钮操作";
                SetStatus(msg, true);
            }
            else
            {
                SetStatus("就绪：切到目标窗口，按 Ctrl+Alt+T。", false);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_TOGGLE)
                {
                    ToggleForeground();
                    return;
                }
                if (id == HOTKEY_PICK)
                {
                    BeginPick();
                    return;
                }
            }
            base.WndProc(ref m);
        }

        private void OnToggleClick(object sender, EventArgs e)
        {
            ToggleForeground();
        }

        private void OnPickClick(object sender, EventArgs e)
        {
            BeginPick();
        }

        private void OnUnpinSelected(object sender, EventArgs e)
        {
            PinnedItem item = lstPinned.SelectedItem as PinnedItem;
            if (item == null)
            {
                SetStatus("请先在列表里选中要取消置顶的窗口。", false);
                return;
            }
            UnpinItem(item);
        }

        private void OnUnpinAllClick(object sender, EventArgs e)
        {
            UnpinAll();
        }

        private void ToggleForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsOwnWindow(fg))
            {
                IntPtr root = Native.GetAncestor(fg, Native.GA_ROOT);
                if (root != IntPtr.Zero && !IsOwnWindow(root))
                {
                    lastExternal = root;
                    ToggleWindow(root);
                    return;
                }
            }
            if (lastExternal != IntPtr.Zero && Native.IsWindow(lastExternal))
            {
                ToggleWindow(lastExternal);
                return;
            }
            SetStatus("没有可操作的目标窗口：先切到要置顶的窗口再按热键。", true);
        }

        private bool IsOwnWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            if (h == Handle) return true;
            if (overlay != null && !overlay.IsDisposed && h == overlay.Handle) return true;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        private bool IsEligible(IntPtr h, out string procName)
        {
            procName = "";
            if (h == IntPtr.Zero || !Native.IsWindow(h) || !Native.IsWindowVisible(h)) return false;
            string cls = Native.GetClass(h);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" ||
                cls == "Shell_SecondaryTrayWnd" || cls == "Windows.UI.Core.CoreWindow" ||
                cls == "SysShadow" || cls == "ForegroundStaging")
            {
                return false;
            }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == 0 || pid == (uint)Process.GetCurrentProcess().Id) return false;
            try
            {
                procName = Process.GetProcessById((int)pid).ProcessName;
            }
            catch
            {
                procName = "";
            }
            return true;
        }

        private static string ShortTitle(IntPtr h)
        {
            string t = Native.GetTitle(h);
            if (string.IsNullOrEmpty(t)) t = Native.GetClass(h);
            if (t.Length > 36) t = t.Substring(0, 35) + "…";
            return t;
        }

        private void ToggleWindow(IntPtr h)
        {
            h = Native.GetAncestor(h, Native.GA_ROOT);
            string proc;
            if (!IsEligible(h, out proc))
            {
                SetStatus("没有找到可置顶的普通窗口。", true);
                return;
            }

            string title = ShortTitle(h);
            bool isTop = (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;
            uint flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER;

            if (isTop)
            {
                bool ok = Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0, flags);
                pinned.RemoveAll(delegate(PinnedItem it) { return it.Hwnd == h; });
                if (ok) SetStatus("已取消置顶：" + title, false);
                else SetStatus("取消置顶失败（如目标是管理员程序，请以管理员身份运行本工具）", true);
            }
            else
            {
                bool ok = Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, flags);
                if (ok)
                {
                    pinned.RemoveAll(delegate(PinnedItem it) { return it.Hwnd == h; });
                    PinnedItem item = new PinnedItem();
                    item.Hwnd = h;
                    item.Title = Native.GetTitle(h);
                    item.ProcName = proc;
                    pinned.Add(item);
                    SetStatus("已置顶：" + title, false);
                }
                else
                {
                    SetStatus("置顶失败（如目标是管理员程序，请以管理员身份运行本工具）", true);
                }
            }
            RebuildList();
        }

        private void UnpinItem(PinnedItem item)
        {
            if (item == null) return;
            if (Native.IsWindow(item.Hwnd) &&
                (Native.GetWindowLong(item.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0)
            {
                Native.SetWindowPos(item.Hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
            }
            pinned.Remove(item);
            RebuildList();
            SetStatus("已取消置顶：" + (string.IsNullOrEmpty(item.Title) ? "(无标题)" : item.Title), false);
        }

        private void UnpinAll()
        {
            int n = 0;
            foreach (PinnedItem it in new List<PinnedItem>(pinned))
            {
                if (Native.IsWindow(it.Hwnd) &&
                    (Native.GetWindowLong(it.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0)
                {
                    if (Native.SetWindowPos(it.Hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER))
                    {
                        n++;
                    }
                }
            }
            pinned.Clear();
            RebuildList();
            if (n > 0) SetStatus("已取消全部置顶（" + n + " 个窗口）。", false);
            else SetStatus("当前没有由本工具置顶的窗口。", false);
        }

        private void UnpinAllSilent()
        {
            foreach (PinnedItem it in pinned)
            {
                if (Native.IsWindow(it.Hwnd) &&
                    (Native.GetWindowLong(it.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0)
                {
                    Native.SetWindowPos(it.Hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
                }
            }
            pinned.Clear();
        }

        private void RebuildList()
        {
            IntPtr sel = IntPtr.Zero;
            PinnedItem cur = lstPinned.SelectedItem as PinnedItem;
            if (cur != null) sel = cur.Hwnd;

            lstPinned.BeginUpdate();
            lstPinned.Items.Clear();
            int selIndex = -1;
            for (int i = 0; i < pinned.Count; i++)
            {
                lstPinned.Items.Add(pinned[i]);
                if (pinned[i].Hwnd == sel) selIndex = i;
            }
            if (selIndex >= 0) lstPinned.SelectedIndex = selIndex;
            lstPinned.EndUpdate();
        }

        private void SetStatus(string text, bool isError)
        {
            statusIsError = isError;
            lblStatus.ForeColor = isError ? Color.FromArgb(190, 50, 45) : Color.FromArgb(60, 110, 80);
            lblStatus.Text = text;
        }

        private void OnUiTick(object sender, EventArgs e)
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsOwnWindow(fg))
            {
                IntPtr root = Native.GetAncestor(fg, Native.GA_ROOT);
                if (root != IntPtr.Zero && !IsOwnWindow(root) && Native.IsWindowVisible(root))
                {
                    lastExternal = root;
                }
            }

            bool changed = false;
            for (int i = pinned.Count - 1; i >= 0; i--)
            {
                PinnedItem it = pinned[i];
                if (!Native.IsWindow(it.Hwnd) ||
                    (Native.GetWindowLong(it.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0)
                {
                    pinned.RemoveAt(i);
                    changed = true;
                    continue;
                }
                string t = Native.GetTitle(it.Hwnd);
                if (t != it.Title)
                {
                    it.Title = t;
                    changed = true;
                }
            }
            if (changed) RebuildList();
        }

        private void BeginPick()
        {
            if (overlay != null && !overlay.IsDisposed) return;
            PickOverlay o = new PickOverlay();
            overlay = o;
            o.Clicked += OnOverlayClicked;
            o.Cancelled += OnOverlayCancelled;
            o.Show();
            o.Activate();
            SetStatus("请在屏幕上点击目标窗口；右键或 Esc 取消。", false);
        }

        private void OnOverlayClicked(Point screenPoint)
        {
            CloseOverlay();
            // 等遮罩窗口从屏幕上消失后再取它下面的窗口
            BeginInvoke((MethodInvoker)delegate { FinishPick(screenPoint); });
        }

        private void FinishPick(Point screenPoint)
        {
            Native.POINT pt;
            pt.X = screenPoint.X;
            pt.Y = screenPoint.Y;
            IntPtr h = Native.WindowFromPoint(pt);
            if (h == IntPtr.Zero)
            {
                SetStatus("没有找到窗口。", true);
                return;
            }
            ToggleWindow(h);
        }

        private void OnOverlayCancelled()
        {
            CloseOverlay();
            SetStatus("已取消选择。", false);
        }

        private void CloseOverlay()
        {
            PickOverlay o = overlay;
            overlay = null;
            if (o != null)
            {
                try
                {
                    o.Hide();
                    o.Dispose();
                }
                catch { }
            }
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void HideToTray()
        {
            Hide();
            if (!trayHintShown && tray != null)
            {
                trayHintShown = true;
                tray.ShowBalloonTip(3000, "窗口置顶助手",
                    "已最小化到托盘，热键仍然有效。右键托盘图标可以退出。", ToolTipIcon.Info);
            }
        }

        private void ExitApp()
        {
            exitRequested = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exitRequested && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            exitRequested = true;
            uiTimer.Stop();
            CloseOverlay();
            UnpinAllSilent();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            if (trayMenu != null)
            {
                trayMenu.Dispose();
                trayMenu = null;
            }
        }

        private sealed class PickOverlay : Form
        {
            public event Action<Point> Clicked;
            public event Action Cancelled;

            public PickOverlay()
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = SystemInformation.VirtualScreen;
                TopMost = true;
                ShowInTaskbar = false;
                BackColor = Color.Black;
                Opacity = 0.45;
                Cursor = Cursors.Cross;
                KeyPreview = true;
                DoubleBuffered = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                string text = "点击要置顶（或取消置顶）的窗口";
                string sub = "左键选择 · 右键或 Esc 取消";
                using (Font f1 = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold))
                using (Font f2 = new Font("Microsoft YaHei UI", 11F))
                using (Brush b = new SolidBrush(Color.White))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    Rectangle r = ClientRectangle;
                    Rectangle r1 = new Rectangle(r.X, r.Y + r.Height / 2 - 48, r.Width, 52);
                    Rectangle r2 = new Rectangle(r.X, r.Y + r.Height / 2 + 8, r.Width, 36);
                    e.Graphics.DrawString(text, f1, b, r1, sf);
                    e.Graphics.DrawString(sub, f2, b, r2, sf);
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left)
                {
                    Action<Point> h = Clicked;
                    if (h != null) h(PointToScreen(e.Location));
                }
                else
                {
                    Action c = Cancelled;
                    if (c != null) c();
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Escape)
                {
                    Action c = Cancelled;
                    if (c != null) c();
                }
            }
        }

        private static bool HasArg(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == name) return true;
            }
            return false;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            // 由插件调用：让后台助手优雅退出（会先取消它置顶的窗口）
            if (HasArg(args, "--shutdown"))
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\DshWindowPinHelperStop"))
                    {
                        ev.Set();
                    }
                }
                catch { }
                return;
            }

            bool background = HasArg(args, "--background");
            int parentPid = 0;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--parent")
                {
                    int.TryParse(args[i + 1], out parentPid);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            MainForm form = new MainForm(background, parentPid);
            if (background)
            {
                // 后台模式：只创建窗口句柄（注册热键/托盘），不显示主窗口
                IntPtr force = form.Handle;
                Application.Run(new ApplicationContext(form));
            }
            else
            {
                Application.Run(form);
            }
        }
    }
}
