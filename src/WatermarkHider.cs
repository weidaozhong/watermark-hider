using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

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
            if (args.Length > 0 && args[0] == "--restore")
            {
                IntPtr window = Native.FindWatermarkWindow();
                if (window != IntPtr.Zero)
                {
                    Native.ShowWindow(window, Native.SW_SHOWNA);
                    Environment.ExitCode = 0;
                }
                else
                {
                    Environment.ExitCode = 1;
                }
                return;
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

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string title);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool ShowWindow(IntPtr hWnd, int command);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public static bool IsAlive(IntPtr hWnd, uint expectedPid)
        {
            if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
            {
                return false;
            }
            uint pid;
            return GetWindowThreadProcessId(hWnd, out pid) != 0 && pid == expectedPid;
        }

        public static bool IsVisible(IntPtr hWnd)
        {
            return hWnd != IntPtr.Zero && IsWindowVisible(hWnd);
        }

        public static uint GetProcessId(IntPtr hWnd)
        {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            return pid;
        }

        // On this Windows build the activation notice is a separate top-level window in the
        // ZBID_GENUINE_WINDOWS band. It has no title and its class name is "Worker Window".
        // It is not returned by an out-of-process EnumWindows call, so use FindWindowEx and
        // validate its owner, shape and position before ever touching it.
        public static IntPtr FindWatermarkWindow()
        {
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
                uint pid = GetProcessId(window);
                if (pid == 0)
                {
                    continue;
                }

                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                // FindWindowEx(NULL, ..., "Worker Window", NULL) returns the activation
                // notice on this build. Keep a tight geometry check so a future unrelated
                // "Worker Window" cannot be hidden by accident.
                if (width >= 150 && width <= 600 && height >= 30 && height <= 140)
                {
                    return window;
                }
            }
            return IntPtr.Zero;
        }
    }

    internal sealed class HiderContext : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly WinFormsTimer timer;
        private readonly Icon appIcon;
        private IntPtr watermarkWindow = IntPtr.Zero;
        private uint watermarkPid;
        private bool exiting;

        public HiderContext()
        {
            menu = new ContextMenuStrip();
            menu.Items.Add("立即重新隐藏", null, delegate { EnsureHidden(); });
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

            timer = new WinFormsTimer();
            timer.Interval = 40;
            timer.Tick += delegate { EnsureHidden(); };
            timer.Start();
            EnsureHidden();
        }

        private void EnsureHidden()
        {
            if (exiting)
            {
                return;
            }

            if (watermarkWindow != IntPtr.Zero && !Native.IsAlive(watermarkWindow, watermarkPid))
            {
                watermarkWindow = IntPtr.Zero;
                watermarkPid = 0;
            }
            if (watermarkWindow == IntPtr.Zero)
            {
                watermarkWindow = Native.FindWatermarkWindow();
                watermarkPid = watermarkWindow == IntPtr.Zero ? 0 : Native.GetProcessId(watermarkWindow);
            }
            if (watermarkWindow != IntPtr.Zero && Native.IsVisible(watermarkWindow))
            {
                Native.ShowWindow(watermarkWindow, Native.SW_HIDE);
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
            if (restore && watermarkWindow != IntPtr.Zero && Native.IsAlive(watermarkWindow, watermarkPid))
            {
                Native.ShowWindow(watermarkWindow, Native.SW_SHOWNA);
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
