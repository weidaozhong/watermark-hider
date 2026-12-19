using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("WatermarkHider")]
[assembly: AssemblyDescription("Hides the Windows 11 activation notice window without changing activation.")]
[assembly: AssemblyProduct("WatermarkHider")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]
[assembly: AssemblyInformationalVersion("1.4.0")]

namespace WatermarkHider
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            SetProcessDPIAware();
            bool noAutostart = false;
            foreach (string arg in args)
            {
                if (arg == "--no-autostart")
                {
                    noAutostart = true;
                }
            }
            if (args.Length > 0 && args[0] == "--restore")
            {
                List<IntPtr> windows = Native.FindWatermarkWindows();
                foreach (IntPtr window in windows)
                {
                    Native.MakeOpaque(window);
                    Native.Unshield(window);
                    Native.ShowWindow(window, Native.SW_SHOWNA);
                }
                Environment.ExitCode = windows.Count > 0 ? 0 : 1;
                return;
            }

            // Double-clicking the released EXE should be enough to make it persist across
            // logons. The Startup-folder shortcut points at this EXE's fixed location.
            if (!noAutostart)
            {
                StartupManager.EnableForCurrentExe();
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\Dsh.WatermarkHider", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new HiderContext());
                }
                catch (Exception ex)
                {
                    try
                    {
                        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                  "WatermarkHider");
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(Path.Combine(dir, "error.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex.ToString());
                    }
                    catch
                    {
                    }
                    throw;
                }
            }
        }
    }

    internal static class Native
    {
        public const int SW_HIDE = 0;
        public const int SW_SHOWNA = 8;
        public const uint EVENT_OBJECT_CREATE = 0x8000;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
                                              int idObject, int idChild, uint dwEventThread,
                                              uint dwmsEventTime);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string title);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool ShowWindow(IntPtr hWnd, int command);

        public const uint LWA_ALPHA = 0x2;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

        // The activation notice is a layered window. Setting its alpha to zero makes
        // it fully transparent even if Explorer re-shows it or resets its window region.
        public static void MakeTransparent(IntPtr hWnd)
        {
            SetLayeredWindowAttributes(hWnd, 0, 0, LWA_ALPHA);
        }

        public static void MakeOpaque(IntPtr hWnd)
        {
            SetLayeredWindowAttributes(hWnd, 0, 255, LWA_ALPHA);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
                                                    WinEventDelegate lpfnWinEventProc, uint idProcess,
                                                    uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        // Give the hidden watermark window an empty visible region. Windows 11 26H2 can
        // hand a frame to the compositor in the instant it re-shows the window, before
        // an out-of-context SHOW event can call SW_HIDE. A window with an empty region
        // draws nothing even if its WS_VISIBLE bit is briefly turned on.
        public static bool Shield(IntPtr hWnd)
        {
            IntPtr emptyRegion = CreateRectRgn(0, 0, 0, 0);
            if (emptyRegion == IntPtr.Zero)
            {
                return false;
            }
            // On success the system owns the region; only delete it when the call fails.
            if (SetWindowRgn(hWnd, emptyRegion, true) == 0)
            {
                DeleteObject(emptyRegion);
                return false;
            }
            return true;
        }

        // Passing NULL restores the default (whole-window) region.
        public static void Unshield(IntPtr hWnd)
        {
            SetWindowRgn(hWnd, IntPtr.Zero, true);
        }

        public static bool IsVisible(IntPtr hWnd)
        {
            return hWnd != IntPtr.Zero && IsWindowVisible(hWnd);
        }

        // On this Windows build the activation notice is a separate top-level window in the
        // ZBID_GENUINE_WINDOWS band. It has no title and its class name is "Worker Window".
        // It is not returned by an out-of-process EnumWindows call, so use FindWindowEx.
        // Returns every matching window: a transient voice overlay can briefly create a
        // second one while the original handle is still alive.
        public static List<IntPtr> FindWatermarkWindows()
        {
            List<IntPtr> found = new List<IntPtr>();
            IntPtr after = IntPtr.Zero;
            for (int i = 0; i < 256; i++)
            {
                IntPtr window = FindWindowEx(IntPtr.Zero, after, "Worker Window", null);
                if (window == IntPtr.Zero)
                {
                    break;
                }
                after = window;

                RECT rect;
                if (!GetWindowRect(window, out rect))
                {
                    continue;
                }
                uint pid;
                if (GetWindowThreadProcessId(window, out pid) == 0 || pid == 0)
                {
                    continue;
                }

                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                // Keep a tight geometry check so a future unrelated "Worker Window"
                // cannot be hidden by accident.
                if (width >= 150 && width <= 600 && height >= 30 && height <= 140)
                {
                    found.Add(window);
                }
            }
            return found;
        }
    }

    internal static class StartupManager
    {
        private const string ShortcutName = "WatermarkHider.lnk";

        public static string ShortcutPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);
            }
        }

        public static bool IsEnabled()
        {
            return File.Exists(ShortcutPath);
        }

        public static bool EnableForCurrentExe()
        {
            object shell = null;
            object shortcut = null;
            try
            {
                string exe = Application.ExecutablePath;
                string directory = Path.GetDirectoryName(exe);
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                {
                    return false;
                }
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                                                  new object[] { ShortcutPath });
                if (shortcut == null)
                {
                    return false;
                }
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut,
                                          new object[] { directory });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut,
                                          new object[] { "隐藏 Windows 激活提示（不改变激活状态）" });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut,
                                          new object[] { exe + ",0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                return File.Exists(ShortcutPath);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (shortcut != null)
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
                if (shell != null)
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
        }

        public static bool Disable()
        {
            try
            {
                if (File.Exists(ShortcutPath))
                {
                    File.Delete(ShortcutPath);
                }
                return !File.Exists(ShortcutPath);
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class HiderContext : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly WinFormsTimer timer;
        private readonly Icon appIcon;
        private readonly Native.WinEventDelegate winEventCallback;
        private IntPtr hookCreate = IntPtr.Zero;
        private IntPtr hookShow = IntPtr.Zero;
        private readonly HashSet<long> shieldedWindows = new HashSet<long>();
        private bool exiting;

        public HiderContext()
        {
            menu = new ContextMenuStrip();
            menu.Items.Add("立即重新隐藏", null, delegate { EnsureHidden(); });
            ToolStripMenuItem autoStartMenu = new ToolStripMenuItem("登录后自动启动");
            autoStartMenu.Checked = StartupManager.IsEnabled();
            autoStartMenu.Click += delegate
            {
                if (autoStartMenu.Checked)
                {
                    StartupManager.Disable();
                }
                else
                {
                    StartupManager.EnableForCurrentExe();
                }
                autoStartMenu.Checked = StartupManager.IsEnabled();
            };
            menu.Items.Add(autoStartMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出并恢复水印", null, delegate { Quit(true); });

            tray = new NotifyIcon();
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WatermarkHider.ghost.ico"))
                {
                    appIcon = new Icon(stream, SystemInformation.SmallIconSize);
                }
            }
            catch
            {
                appIcon = (Icon)SystemIcons.Information.Clone();
            }
            tray.Icon = appIcon;
            tray.Text = "激活提示已隐藏（右键菜单可退出）";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.DoubleClick += delegate { EnsureHidden(); };

            // React to newly shown/created top-level windows immediately instead of waiting
            // for the next polling tick. This is what suppresses brief flashes while a
            // voice-input capsule or other overlay is being brought up.
            winEventCallback = OnWinEvent;
            hookCreate = Native.SetWinEventHook(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_CREATE,
                IntPtr.Zero, winEventCallback, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            hookShow = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW,
                IntPtr.Zero, winEventCallback, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);

            timer = new WinFormsTimer();
            timer.Interval = 20;
            timer.Tick += delegate { EnsureHidden(); };
            timer.Start();
            EnsureHidden();
        }

        private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
                                uint eventThread, uint eventTime)
        {
            if (exiting || idObject != 0 || idChild != 0)
            {
                return;
            }
            if (eventType == Native.EVENT_OBJECT_CREATE || eventType == Native.EVENT_OBJECT_SHOW)
            {
                // Re-apply the empty region after a SHOW in case Explorer reset it.
                if (eventType == Native.EVENT_OBJECT_SHOW)
                {
                    shieldedWindows.Remove(hwnd.ToInt64());
                }
                EnsureHidden();
            }
        }

        private void EnsureHidden()
        {
            if (exiting)
            {
                return;
            }

            List<IntPtr> windows = Native.FindWatermarkWindows();
            HashSet<long> live = new HashSet<long>();
            foreach (IntPtr window in windows)
            {
                long key = window.ToInt64();
                live.Add(key);
                // Hide first. SetWindowRgn can be slow on a visible 26H2 window (measured
                // up to ~260 ms), which would stretch the visible time.
                if (Native.IsVisible(window))
                {
                    Native.ShowWindow(window, Native.SW_HIDE);
                    if (Native.IsVisible(window))
                    {
                        Native.ShowWindow(window, Native.SW_HIDE);
                    }
                }
                // Fully transparent layered window. Unlike the window region (which
                // Explorer can reset when it re-shows the window), the layered alpha
                // persists across ShowWindow, so a re-shown window cannot paint.
                // Re-apply it on every scan in case the attribute was changed.
                Native.MakeTransparent(window);
                // Keep the empty region as a second line of defence.
                if (!shieldedWindows.Contains(key) && Native.Shield(window))
                {
                    shieldedWindows.Add(key);
                }
            }
            // Forget handles that no longer exist, so a reused handle gets shielded again.
            shieldedWindows.IntersectWith(live);
        }

        private void RemoveHooks()
        {
            if (hookCreate != IntPtr.Zero)
            {
                Native.UnhookWinEvent(hookCreate);
                hookCreate = IntPtr.Zero;
            }
            if (hookShow != IntPtr.Zero)
            {
                Native.UnhookWinEvent(hookShow);
                hookShow = IntPtr.Zero;
            }
        }

        private void Quit(bool restore)
        {
            if (exiting)
            {
                return;
            }
            exiting = true;
            timer.Stop();
            RemoveHooks();
            if (restore)
            {
                foreach (IntPtr window in Native.FindWatermarkWindows())
                {
                    Native.MakeOpaque(window);
                    Native.Unshield(window);
                    Native.ShowWindow(window, Native.SW_SHOWNA);
                }
            }
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                RemoveHooks();
                timer.Dispose();
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (appIcon != null)
                {
                    appIcon.Dispose();
                }
                if (menu != null)
                {
                    menu.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
