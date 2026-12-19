using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("WatermarkHider")]
[assembly: AssemblyDescription("Hides the Windows 11 activation notice window without changing activation.")]
[assembly: AssemblyProduct("WatermarkHider")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]
[assembly: AssemblyInformationalVersion("1.5.0")]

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
            if (args.Length >= 3 && args[0] == "--score-file")
            {
                // Diagnostic: score a 400x140 screen crop (from 2560x1440 at 125% DPI)
                // using the same detector the running hider uses.
                try
                {
                    using (Bitmap all = new Bitmap(args[1]))
                    {
                        Rectangle roi = new Rectangle(70, 40, GhostDetector.Width, GhostDetector.Height);
                        using (Bitmap sample = all.Clone(roi, PixelFormat.Format32bppArgb))
                        {
                            File.WriteAllText(args[2],
                                GhostDetector.ScoreSample(sample).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                        }
                    }
                }
                catch (Exception ex)
                {
                    File.WriteAllText(args[2], "error: " + ex.Message);
                    Environment.ExitCode = 2;
                }
                return;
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
        public const byte VK_LWIN = 0x5B;
        public const byte VK_ESCAPE = 0x1B;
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
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        // A single key tap. Used only to force a full desktop repaint when the 26H2
        // compositor keeps showing a stale watermark after the window is already hidden.
        public static void TapKey(byte virtualKey)
        {
            keybd_event(virtualKey, 0, 0, UIntPtr.Zero);
            keybd_event(virtualKey, 0, 2, UIntPtr.Zero);
        }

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

    // Windows 11 26H2 can leave the last rendered watermark on screen (a compositor
    // "ghost") even though the Worker Window is hidden and its region is empty. The
    // window-based hiding alone cannot remove that stale frame. Detect it from a
    // small DPI-aware screen sample and ask the shell for a desktop repaint.
    // Asking the shell to toggle "Show desktop" forces the compositor to rebuild
    // the desktop bands without opening the Start menu. Toggling twice restores
    // all windows. This clears a stale 26H2 watermark frame left after a re-show.
    internal static class ShellRepaint
    {
        public static void ClearStaleFrame()
        {
            object shell = null;
            Type type = null;
            bool toggled = false;
            try
            {
                type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null)
                {
                    return;
                }
                shell = Activator.CreateInstance(type);
                type.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
                toggled = true;
                Thread.Sleep(400);
            }
            catch
            {
            }
            finally
            {
                if (toggled && shell != null)
                {
                    try
                    {
                        type.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
                    }
                    catch
                    {
                    }
                }
                if (shell != null)
                {
                    try
                    {
                        Marshal.FinalReleaseComObject(shell);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    internal static class GhostDetector
    {
        public const int Width = 255;
        public const int Height = 65;
        public const double Threshold = 95.0;

        // Bitmap of the activation-watermark glyph pixels inside a 255x65 sample of the
        // notice window at 125% DPI (26H2 build 26300.10253). One bit per pixel, row-major,
        // MSB first. Derived from the difference between the shown and hidden states.
        private const string MaskBase64 =
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAYGAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAYCAwGAAHgAAAAAwAAAAcAAAAAAAAAAAAAAAAAAAAAABwwGA4//8A4AwDnAAAADgAAAAAAAAAA" +
            "AAAAAAAAAAAAH/4gD3/wADAPAc4AAAAcAAAAAAAAAAAAAAAAAAAAAAAWDMAMAYAAcB4DgAAAADgAAAAAAAAAAAAAAAAAAAAAAAwZ" +
            "/AADAADgPAYAAAAAcAAAAAAAAAAAAAAAAAAAAAAAH/M4AAYAAMD4HAAAAADgAAAAAAAAAAAAAAAAAAAAAAQ/7mIADAABwfg4wY8A" +
            "ecA+BgYGD4AAAAAAAAAAAAAAHGDczx//+AODcGHD/wH/gf4MDAw/gAAAAAAAAAAAAAAOwbmHP//wBwZhw4fHBx8HDhg8GOMAAAAA" +
            "AAAAAAAAAAn/8wcAYAAGHOOHDgYcDhwOOHhzgAAAAAAAAAAAAAAAAybmBADAAA4xxw4cDjAcMAxw8McAAAAAAAAAAAAAAAAAwEwA" +
            "AYAAHGGMHDgc4DjgHGNxhwAAAAAAAAAAAAAAAB/8kAADAAAZwzg4cDnAccA4xmcPgAAAAAAAAAAAAAAAP/ngIf/4ADOHcHDgc4Dj" +
            "gHHMzAfAAAAAAAAAAAAAAAEYA8Bj//AAdg7A4cDnAccA4bmYA8AAAAAAAAAAAAAABjgDgcYAYADsDYHDgc4DjgGDYbABgAAAAAAA" +
            "AAAAAAAMf4YDDADAAPgfA4cDjAcOBwfD4AOAAAAAAAAAAAAAABjDHAYYAYAB4D4HDgccHhwOB4eCBgAAAAAAAAAAAAAAMYY8HDAD" +
            "AAPAeA4cDh/8H/gODwf8AAAAAAAAAAAAAADGCNwwYAYAA4BwHDgcH7gfwBwOD/AAAAAAAAAAAAAAAYwznGD//AAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAADM+4Zwf/4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAZjGBEDADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AACAgAACAAAAAAAAAACEEEAAHgAAAAAAAAAAAAAAAAAAAAED/wQAg/g//wkQgQQggZ/ABAwIgAABAAAAAAAAAAAEAACAiSCEEEQi" +
            "EiCCBfkAgQAIGBEAAAIAAAAAAAAAAD+/wSESQIgg//wkQQQCE+ACABg4YAAABAAAAAAAAAAAIBAEIi2AMEAGAJCBCAfokAQAMPDA" +
            "AAAIAAAAAAAAAABQIAhEQADA9//4AQAQiFE7/+AhoYheB5B8YYY4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD+AAAEQAQAgf/gAQ" +
            "AgH8oA/4ASEghBEBEBEkhgAAAAAAAAf8iACEECAEACAACAABABACQkEIIgIgIkkPAAAAAAe/wMEwAQxAf/gARBgRAQZAIAaGghBm" +
            "BEBGigcAAAAAPAEBgmAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHYzAMAwAcAAMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADDw" +
            "B+GAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAYHH4AwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADAMAA+AAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

        private static readonly bool[] Mask = BuildMask();

        private static bool[] BuildMask()
        {
            byte[] packed = Convert.FromBase64String(MaskBase64);
            bool[] bits = new bool[Width * Height];
            for (int i = 0; i < bits.Length; i++)
            {
                bits[i] = (packed[i >> 3] & (0x80 >> (i & 7))) != 0;
            }
            return bits;
        }

        // Returns true when a screen sample could be taken. score is a matched-
        // gradient measure: the watermark raises it from roughly 0 to over 100.
        public static bool TryScore(IntPtr window, out double score)
        {
            score = 0.0;
            try
            {
                Native.RECT rect;
                if (!Native.GetWindowRect(window, out rect))
                {
                    return false;
                }
                int ww = rect.Right - rect.Left;
                int wh = rect.Bottom - rect.Top;
                if (ww <= 0 || wh <= 0)
                {
                    return false;
                }

                // The known glyph template was measured around a 248x56 window rect.
                double s = ww / 248.0;
                int left = rect.Left - (int)Math.Round(6.0 * s);
                int top = rect.Top - (int)Math.Round(4.0 * s);
                int width = (int)Math.Round(Width * s);
                int height = (int)Math.Round(Height * s);
                if (width < 40 || height < 16)
                {
                    return false;
                }

                using (Bitmap sample = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(sample))
                    {
                        if (width == Width && height == Height)
                        {
                            g.CopyFromScreen(left, top, 0, 0, new Size(Width, Height), CopyPixelOperation.SourceCopy);
                        }
                        else
                        {
                            using (Bitmap native = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                            {
                                using (Graphics ng = Graphics.FromImage(native))
                                {
                                    ng.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                                }
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.DrawImage(native, 0, 0, Width, Height);
                            }
                        }
                    }

                    score = ScoreSample(sample);
                    return !double.IsNaN(score);
                }
            }
            catch
            {
                return false;
            }
        }

        // Matched Sobel-gradient score for a 255x65 sample. Exposed so the embedded
        // template can be checked against captured frames (see --score-file).
        public static double ScoreSample(Bitmap sample)
        {
            byte[] gray = new byte[Width * Height];
            BitmapData data = sample.LockBits(new Rectangle(0, 0, Width, Height),
                                              ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] pixels = new byte[stride * Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                for (int y = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        int i = y * stride + x * 4;
                        int b = pixels[i];
                        int g = pixels[i + 1];
                        int r = pixels[i + 2];
                        gray[y * Width + x] = (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);
                    }
                }
            }
            finally
            {
                sample.UnlockBits(data);
            }

            double inside = 0.0;
            double outside = 0.0;
            int insideCount = 0;
            int outsideCount = 0;
            for (int y = 1; y < Height - 1; y++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int row = y * Width;
                    int above = row - Width;
                    int below = row + Width;
                    int gx = -gray[above + x - 1] - 2 * gray[row + x - 1] - gray[below + x - 1]
                             + gray[above + x + 1] + 2 * gray[row + x + 1] + gray[below + x + 1];
                    int gy = -gray[above + x - 1] - 2 * gray[above + x] - gray[above + x + 1]
                             + gray[below + x - 1] + 2 * gray[below + x] + gray[below + x + 1];
                    double magnitude = Math.Abs(gx) + Math.Abs(gy);
                    if (Mask[row + x])
                    {
                        inside += magnitude;
                        insideCount++;
                    }
                    else
                    {
                        outside += magnitude;
                        outsideCount++;
                    }
                }
            }
            return inside / insideCount - outside / outsideCount;
        }

        public static void Log(string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                          "WatermarkHider");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "hider.log");
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message +
                                         Environment.NewLine);
            }
            catch
            {
            }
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
        private readonly WinFormsTimer ghostTimer;
        private readonly Icon appIcon;
        private readonly Native.WinEventDelegate winEventCallback;
        private IntPtr hookCreate = IntPtr.Zero;
        private IntPtr hookShow = IntPtr.Zero;
        private readonly HashSet<long> shieldedWindows = new HashSet<long>();
        private DateTime lastGhostRepairUtc = DateTime.MinValue;
        private int ghostHits;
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

            // Windows 11 26H2 can leave the last rendered watermark on screen even
            // though the window is hidden and its region is empty. Poll the notice
            // area occasionally (DPI-aware screen sample) and clear such stale frames.
            ghostTimer = new WinFormsTimer();
            ghostTimer.Interval = 400;
            ghostTimer.Tick += delegate { CheckForGhost(); };
            ghostTimer.Start();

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

        // A "ghost" is the watermark still being displayed after we have already
        // hidden the window. Two consecutive samples are required so ordinary UI
        // edge patterns cannot trigger a repaint.
        private void CheckForGhost()
        {
            if (exiting)
            {
                return;
            }
            if ((DateTime.UtcNow - lastGhostRepairUtc).TotalMilliseconds < 2000.0)
            {
                return;
            }

            IntPtr candidate = IntPtr.Zero;
            foreach (IntPtr window in Native.FindWatermarkWindows())
            {
                if (Native.IsVisible(window))
                {
                    ghostHits = 0;
                    return;
                }
                if (candidate == IntPtr.Zero)
                {
                    candidate = window;
                }
            }
            if (candidate == IntPtr.Zero)
            {
                ghostHits = 0;
                return;
            }

            double score;
            if (!GhostDetector.TryScore(candidate, out score) || score < GhostDetector.Threshold)
            {
                ghostHits = 0;
                return;
            }

            ghostHits++;
            if (ghostHits < 2)
            {
                return;
            }

            ghostHits = 0;
            lastGhostRepairUtc = DateTime.UtcNow;
            GhostDetector.Log("stale watermark detected (score=" + score.ToString("F0") + "), forcing repaint");
            ShellRepaint.ClearStaleFrame();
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
                // Hide first: SetWindowRgn can take a while on a visible 26H2 window
                // (measured up to ~260 ms). Doing it before SW_HIDE stretches the
                // visible time; doing it afterwards keeps the flash minimal.
                if (Native.IsVisible(window))
                {
                    Native.ShowWindow(window, Native.SW_HIDE);
                    if (Native.IsVisible(window))
                    {
                        Native.ShowWindow(window, Native.SW_HIDE);
                    }
                }
                // Fully transparent layered window: the primary defence. Explorer may
                // reset the window region when it re-shows the window; alpha=0 persists
                // and keeps the window unpainted. Re-apply on every scan.
                Native.MakeTransparent(window);
                // Empty-region the window while it is hidden. Then a later ShowWindow by
                // Explorer cannot present a frame, regardless of hook delivery latency.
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
            ghostTimer.Stop();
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
                ghostTimer.Dispose();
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
