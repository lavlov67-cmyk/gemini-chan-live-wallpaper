using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GeminiChanLiveWallpaper
{
    public static class NativeMethods
    {
        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const long WS_CHILD = 0x40000000L;
        public const long WS_VISIBLE = 0x10000000L;
        public const long WS_POPUP = 0x80000000L;
        public const long WS_CAPTION = 0x00C00000L;
        public const long WS_THICKFRAME = 0x00040000L;
        public const long WS_MINIMIZEBOX = 0x00020000L;
        public const long WS_MAXIMIZEBOX = 0x00010000L;
        public const long WS_SYSMENU = 0x00080000L;
        public const long WS_BORDER = 0x00800000L;

        public const long WS_EX_TOOLWINDOW = 0x00000080L;
        public const long WS_EX_NOACTIVATE = 0x08000000L;
        public const long WS_EX_LAYERED = 0x00080000L;
        public const long WS_EX_APPWINDOW = 0x00040000L;
        public const uint LWA_ALPHA = 0x00000002;

        public const uint WM_SPAWN_WORKER = 0x052C;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_FRAMECHANGED = 0x0020;
        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;

        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }

    public class WallpaperController : ApplicationContext
    {
        private const string WindowMarkerTitle = "Gemini-chan";
        private readonly string _cacheDir;
        private readonly string _profDir;
        private readonly string _logPath;
        private IntPtr _playerHwnd = IntPtr.Zero;
        private uint _playerPid = 0;
        private NotifyIcon _tray;
        private System.Windows.Forms.Timer _watchTimer;
        private bool _isExiting = false;
        private bool _isHidden = false;

        private string _initialRegWallpaper;
        private DateTime _initialTranscodedMtime;
        private bool _weWasRunningAtStart;

        public WallpaperController(string cacheDir, string htmlPath, string logPath)
        {
            _cacheDir = cacheDir;
            _profDir = Path.Combine(cacheDir, "edge_live_gemini_chan_v1");
            _logPath = logPath;

            SnapshotCurrentSystemWallpaper();
            SetupTrayIcon();

            if (!LaunchAndMountEdgePlayer(htmlPath))
            {
                MessageBox.Show(
                    "未能在系统上找到 Microsoft Edge 或挂载桌面图层失败。\n日志位置：" + _logPath,
                    "Gemini娘 60fps 动态壁纸",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                GracefulExit();
                return;
            }

            _watchTimer = new System.Windows.Forms.Timer { Interval = 800 };
            _watchTimer.Tick += CheckAutoYield;
            _watchTimer.Start();
        }

        private void Log(string msg)
        {
            try { File.AppendAllText(_logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine); }
            catch { }
        }

        private string FindEdgeOrChrome()
        {
            string[] cands = {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
            };
            foreach (string c in cands)
                if (File.Exists(c)) return c;
            return null;
        }

        private bool LaunchAndMountEdgePlayer(string htmlPath)
        {
            string browser = FindEdgeOrChrome();
            if (string.IsNullOrEmpty(browser))
            {
                Log("No Edge/Chrome found!");
                return false;
            }

            // Kill any stale edge process from our own isolated profile
            KillProfileBrowsers();
            Directory.CreateDirectory(_profDir);
            // Disable Edge translate popup permanently inside our isolated profile (works on EN/ZH/JP Windows!)
            try
            {
                string defDir = Path.Combine(_profDir, "Default");
                Directory.CreateDirectory(defDir);
                string prefPath = Path.Combine(defDir, "Preferences");
                if (!File.Exists(prefPath))
                    File.WriteAllText(prefPath, "{\"translate\":{\"enabled\":false}}");
            }
            catch { }

            // Remember whichever window the user was working in so we NEVER steal focus!
            IntPtr prevFg = NativeMethods.GetForegroundWindow();

            var screen = Screen.PrimaryScreen.Bounds;
            string url = "file:///" + htmlPath.Replace("\\", "/");
            string args =
                "--user-data-dir=\"" + _profDir + "\" " +
                "--no-first-run --no-default-browser-check --disable-extensions " +
                "--allow-file-access-from-files " +
                "--disable-features=Translate,TranslateUI,msEdgeTranslate --autoplay-policy=no-user-gesture-required " +
                "--kiosk \"" + url + "\"";

            Log("Launching DirectComposition Edge player: " + browser);
            Process.Start(new ProcessStartInfo
            {
                FileName = browser,
                Arguments = args,
                WindowStyle = ProcessWindowStyle.Minimized,
                UseShellExecute = false
            });

            // Poll rapidly (every 25ms) and hide IMMEDIATELY so it never flashes or steals focus
            for (int i = 0; i < 300; i++)
            {
                _playerHwnd = FindPlayerWindow();
                if (_playerHwnd != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(_playerHwnd, NativeMethods.SW_HIDE);
                    break;
                }
                Thread.Sleep(25);
            }

            if (_playerHwnd == IntPtr.Zero)
            {
                Log("Timed out waiting for Edge player window!");
                return false;
            }

            NativeMethods.GetWindowThreadProcessId(_playerHwnd, out _playerPid);
            Log("Found Edge player HWND=0x" + _playerHwnd.ToString("X") + " PID=" + _playerPid);

            bool ok = MountBehindDesktopIcons(_playerHwnd, screen);
            if (prevFg != IntPtr.Zero && NativeMethods.IsWindow(prevFg))
                NativeMethods.SetForegroundWindow(prevFg);
            return ok;
        }

        private IntPtr FindPlayerWindow()
        {
            IntPtr found = IntPtr.Zero;
            NativeMethods.EnumWindows((h, lp) =>
            {
                var sb = new StringBuilder(256);
                NativeMethods.GetWindowText(h, sb, 256);
                if (sb.ToString().IndexOf(WindowMarkerTitle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private bool MountBehindDesktopIcons(IntPtr hwnd, Rectangle screen)
        {
            IntPtr progman = NativeMethods.FindWindow("Progman", null);
            Log("Progman=0x" + progman.ToString("X") + " Screen=" + screen.Width + "x" + screen.Height);
            if (progman == IntPtr.Zero) return false;

            IntPtr res;
            NativeMethods.SendMessageTimeout(
                progman, NativeMethods.WM_SPAWN_WORKER,
                new IntPtr(0x0D), new IntPtr(0x01),
                0x0000, 1000, out res
            );

            // Hide briefly BEFORE changing WS_EX_TOOLWINDOW + SetParent so Windows Taskbar completely removes the browser icon!
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);

            // Strip all window borders, caption, resize frames, and taskbar button
            long st = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
            st &= ~(NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME | NativeMethods.WS_MINIMIZEBOX |
                    NativeMethods.WS_MAXIMIZEBOX | NativeMethods.WS_SYSMENU | NativeMethods.WS_BORDER | NativeMethods.WS_POPUP);
            st |= NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, new IntPtr(st));

            IntPtr defViewInProgman = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr workerInProgman = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            Log("Win11-24H2 check: defView=0x" + defViewInProgman.ToString("X") + " worker=0x" + workerInProgman.ToString("X"));

            if (defViewInProgman != IntPtr.Zero)
            {
                // Windows 11 24H2 / 25H2 (Raised Desktop):
                // DirectComposition Chromium window with WS_EX_LAYERED sandwiched: DefView > Edge > WorkerW
                long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                ex &= ~NativeMethods.WS_EX_APPWINDOW;
                ex |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
                NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 255, NativeMethods.LWA_ALPHA);

                NativeMethods.SetParent(hwnd, progman);
                NativeMethods.SetWindowPos(
                    hwnd, defViewInProgman,
                    0, 0, screen.Width, screen.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_FRAMECHANGED
                );
                if (workerInProgman != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(
                        workerInProgman, hwnd,
                        0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE
                    );
                }
                Log("Mounted Edge DirectComposition via Win11-24H2 Progman sandwich!");
                DumpProgmanChildren(progman);
                return true;
            }

            // Classic Windows 10 / Win11 23H2
            IntPtr siblingWorker = IntPtr.Zero;
            NativeMethods.EnumWindows((top, lp) =>
            {
                IntPtr sdv = NativeMethods.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (sdv != IntPtr.Zero)
                {
                    siblingWorker = NativeMethods.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            long exc = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            exc &= ~NativeMethods.WS_EX_APPWINDOW;
            exc |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exc));

            IntPtr host = siblingWorker != IntPtr.Zero ? siblingWorker : progman;
            NativeMethods.SetParent(hwnd, host);
            NativeMethods.SetWindowPos(
                hwnd, IntPtr.Zero,
                0, 0, screen.Width, screen.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_FRAMECHANGED
            );
            Log("Mounted Edge via Classic WorkerW host=0x" + host.ToString("X"));
            return true;
        }

        private void DumpProgmanChildren(IntPtr progman)
        {
            IntPtr c = NativeMethods.FindWindowEx(progman, IntPtr.Zero, null, null);
            int idx = 0;
            while (c != IntPtr.Zero && idx < 8)
            {
                var sb = new StringBuilder(128);
                NativeMethods.GetClassName(c, sb, 128);
                Log("  Progman child[" + idx + "] 0x" + c.ToString("X") + " class=" + sb + " vis=" + NativeMethods.IsWindowVisible(c));
                c = NativeMethods.FindWindowEx(progman, c, null, null);
                idx++;
            }
        }

        private void SnapshotCurrentSystemWallpaper()
        {
            _initialRegWallpaper = GetRegistryWallpaper();
            _initialTranscodedMtime = GetTranscodedWallpaperMtime();
            _weWasRunningAtStart = IsOtherWallpaperEngineRunning();
        }

        private void CheckAutoYield(object sender, EventArgs e)
        {
            if (_isExiting) return;

            if (_playerHwnd != IntPtr.Zero && !NativeMethods.IsWindow(_playerHwnd))
            {
                Log("Edge player closed externally -> exiting.");
                GracefulExit();
                return;
            }

            string curReg = GetRegistryWallpaper();
            DateTime curMtime = GetTranscodedWallpaperMtime();
            if (!string.Equals(curReg, _initialRegWallpaper, StringComparison.OrdinalIgnoreCase) ||
                curMtime != _initialTranscodedMtime)
            {
                Log("Detected new Windows wallpaper -> auto-yielding!");
                GracefulExit();
                return;
            }

            if (!_weWasRunningAtStart && IsOtherWallpaperEngineRunning())
            {
                Log("Detected Wallpaper Engine / Lively started -> auto-yielding!");
                GracefulExit();
            }
        }

        private static string GetRegistryWallpaper()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                    return (k != null ? k.GetValue("WallPaper") as string : "") ?? "";
            }
            catch { return ""; }
        }

        private static DateTime GetTranscodedWallpaperMtime()
        {
            try
            {
                string p = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Themes\TranscodedWallpaper"
                );
                return File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
            }
            catch { return DateTime.MinValue; }
        }

        private static bool IsOtherWallpaperEngineRunning()
        {
            return Process.GetProcessesByName("wallpaper64").Length > 0 ||
                   Process.GetProcessesByName("wallpaper32").Length > 0 ||
                   Process.GetProcessesByName("Lively").Length > 0;
        }

        private void KillProfileBrowsers()
        {
            try
            {
                if (_playerPid > 0)
                {
                    try { Process.GetProcessById((int)_playerPid).Kill(); } catch { }
                }
                // Synchronously clean any stale browser child processes tied to our isolated edge_live_profile
                Process kp = Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -WindowStyle Hidden -Command \"Get-CimInstance Win32_Process -Filter \\\"Name='msedge.exe' OR Name='chrome.exe'\\\" | Where-Object { $_.CommandLine -like '*edge_live_gemini_chan_v1*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                if (kp != null) kp.WaitForExit(2500);
            }
            catch { }
        }

        private void SetupTrayIcon()
        {
            var menu = new ContextMenuStrip();
            var itemToggle = new ToolStripMenuItem("隐藏 / 显示动态壁纸");
            itemToggle.Click += (s, e) =>
            {
                _isHidden = !_isHidden;
                if (_playerHwnd != IntPtr.Zero)
                    NativeMethods.ShowWindow(_playerHwnd, _isHidden ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
            };

            var itemExit = new ToolStripMenuItem("关闭并恢复原壁纸");
            itemExit.Click += (s, e) => GracefulExit();

            menu.Items.Add(itemToggle);
            menu.Items.Add(itemExit);

            Icon appIcon = null;
            try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            _tray = new NotifyIcon
            {
                Icon = appIcon ?? SystemIcons.Application,
                Text = "Gemini娘 · 云端多模态画阁 4K60 动态壁纸（换任意新壁纸自动退出）",
                ContextMenuStrip = menu,
                Visible = true
            };
        }

        public void GracefulExit()
        {
            if (_isExiting) return;
            _isExiting = true;
            try { if (_watchTimer != null) _watchTimer.Stop(); } catch { }
            try
            {
                if (_playerHwnd != IntPtr.Zero && NativeMethods.IsWindow(_playerHwnd))
                    NativeMethods.SetParent(_playerHwnd, IntPtr.Zero);
            }
            catch { }
            KillProfileBrowsers();
            try
            {
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch { }
            try
            {
                IntPtr progman = NativeMethods.FindWindow("Progman", null);
                if (progman != IntPtr.Zero) NativeMethods.InvalidateRect(progman, IntPtr.Zero, true);
            }
            catch { }
            ExitThread();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Per-Monitor DPI Aware v2 so Screen.Bounds returns true physical resolution (2560x1440 / 3840x2160)!
            try { NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            Application.EnableVisualStyles();

            int myPid = Process.GetCurrentProcess().Id;
            string myName = Process.GetCurrentProcess().ProcessName;
            foreach (Process p in Process.GetProcessesByName(myName))
            {
                if (p.Id != myPid)
                {
                    try { p.Kill(); p.WaitForExit(1500); } catch { }
                }
            }
            foreach (string a in args)
                if (string.Equals(a, "--stop", StringComparison.OrdinalIgnoreCase)) return;

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GeminiChan_Live2D_Wallpaper"
            );
            string webglDir = Path.Combine(cacheDir, "webgl_cloud_atelier_v2");
            Directory.CreateDirectory(webglDir);
            string htmlPath = Path.Combine(webglDir, "index.html");
            string logPath = Path.Combine(cacheDir, "debug.log");
            try { File.WriteAllText(logPath, "=== Start WebGL 2.0 Real-Time Engine " + DateTime.Now + " ===" + Environment.NewLine); } catch { }

            Assembly asm = Assembly.GetExecutingAssembly();
            string[] resFiles = {
                "index.html",
                "bg.webp",
                "chimes.webp",
                "tail.webp",
                "hair.webp",
                "body.webp",
                "castle.webp",
                "cherry.webp",
                "wave.webp",
                "star.webp",
                "masks.webp"
            };
            foreach (string rf in resFiles)
            {
                using (Stream s = asm.GetManifestResourceStream(rf))
                {
                    if (s == null) return;
                    string outP = Path.Combine(webglDir, rf);
                    // Always refresh index.html; extract textures once if size differs
                    if (rf == "index.html" || !File.Exists(outP) || new FileInfo(outP).Length != s.Length)
                    {
                        using (FileStream fs = new FileStream(outP, FileMode.Create, FileAccess.Write, FileShare.None))
                            s.CopyTo(fs);
                    }
                }
            }

            Application.Run(new WallpaperController(cacheDir, htmlPath, logPath));
        }
    }
}
