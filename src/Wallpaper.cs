// 그린 달력을 윈도우 배경화면으로 설정합니다.
// 공식 API 만 씁니다: IDesktopWallpaper (윈도우 8 이상, 모니터별 설정), 안 되면 SystemParametersInfo.
// 근거: https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-idesktopwallpaper
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopGCal
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        NativeRect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
        void SetSlideshow(IntPtr items);
        IntPtr GetSlideshow();
        void SetSlideshowOptions(int options, uint slideshowTick);
        void GetSlideshowOptions(out int options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitorID, int direction);
        int GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    class DesktopWallpaperClass
    {
    }

    public class MonitorInfo
    {
        public string Id = "";
        public Rectangle Bounds;
        public Rectangle WorkArea;   // Bounds 와 같은 좌표계
        public bool Primary;
        public float Scale = 1f;
    }

    public static class Wallpaper
    {
        const int PositionCenter = 0, PositionTile = 1, PositionFill = 4, PositionSpan = 5;
        const uint SPI_SETDESKWALLPAPER = 0x0014;
        const uint SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("shcore.dll")]
        static extern int SetProcessDpiAwareness(int value);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromRect(ref NativeRect lprc, uint dwFlags);

        // 화면 좌표를 실제 픽셀로 받기 위해 맨 처음(창을 만들기 전)에 부릅니다.
        // 빌드할 때 넣는 app.manifest 에도 같은 선언이 있습니다. 이미 선언돼 있으면 이 호출은 그냥 실패하고 넘어갑니다.
        public static void InitDpi()
        {
            if (!AppPaths.IsWindows) return;
            try
            {
                SetProcessDpiAwareness(2);   // PROCESS_PER_MONITOR_DPI_AWARE
                return;
            }
            catch (Exception) { }
            try { SetProcessDPIAware(); }
            catch (Exception) { }
        }

        static IDesktopWallpaper TryCreate()
        {
            try { return (IDesktopWallpaper)new DesktopWallpaperClass(); }
            catch (Exception ex)
            {
                Log.Error("IDesktopWallpaper 만들기", ex);
                return null;
            }
        }

        static void Release(object com)
        {
            try { if (com != null) Marshal.ReleaseComObject(com); }
            catch (Exception) { }
        }

        static float PrimaryScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f);
            }
            catch (Exception) { return 1f; }
        }

        static float ScaleFor(Rectangle bounds)
        {
            try
            {
                NativeRect r = new NativeRect();
                r.Left = bounds.Left; r.Top = bounds.Top; r.Right = bounds.Right; r.Bottom = bounds.Bottom;
                IntPtr mon = MonitorFromRect(ref r, 2);
                uint dx, dy;
                if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx >= 48) return dx / 96f;
            }
            catch (Exception) { }
            return PrimaryScale();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice dd, uint flags);

        static bool lastUsedFallback = false;

        // 모니터 장치 경로(IDesktopWallpaper 의 모니터 ID 와 같은 글자) → 그 모니터가 놓인 화면 사각형.
        // 근거: EnumDisplayDevices 의 EDD_GET_DEVICE_INTERFACE_NAME (마이크로소프트 문서)
        static Dictionary<string, Rectangle> DeviceRects()
        {
            Dictionary<string, Rectangle> map = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Screen[] screens = Screen.AllScreens;
                for (uint a = 0; a < 64; a++)
                {
                    DisplayDevice ad = new DisplayDevice();
                    ad.cb = Marshal.SizeOf(typeof(DisplayDevice));
                    if (!EnumDisplayDevices(null, a, ref ad, 0)) break;
                    if ((ad.StateFlags & 1) == 0) continue;   // 바탕화면에 붙어 있지 않은 출력
                    Rectangle bounds = Rectangle.Empty;
                    foreach (Screen sc in screens)
                    {
                        string name = sc.DeviceName ?? "";
                        int z = name.IndexOf('\0');
                        if (z >= 0) name = name.Substring(0, z);
                        if (string.Equals(name, ad.DeviceName, StringComparison.OrdinalIgnoreCase)) { bounds = sc.Bounds; break; }
                    }
                    if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                    for (uint m = 0; m < 16; m++)
                    {
                        DisplayDevice md = new DisplayDevice();
                        md.cb = Marshal.SizeOf(typeof(DisplayDevice));
                        if (!EnumDisplayDevices(ad.DeviceName, m, ref md, 1)) break;
                        if ((md.StateFlags & 1) == 0 || string.IsNullOrEmpty(md.DeviceID)) continue;   // 켜져 있는 모니터만
                        map[md.DeviceID] = bounds;
                    }
                }
            }
            catch (Exception ex) { Log.Error("화면 장치 목록 읽기", ex); }
            return map;
        }

        static List<MonitorInfo> ReadMonitors(IDesktopWallpaper dw)
        {
            List<MonitorInfo> list = new List<MonitorInfo>();
            uint count = dw.GetMonitorDevicePathCount();
            Screen[] screens = Screen.AllScreens;
            Dictionary<string, Rectangle> byDevice = null;
            bool usedFallback = false;
            for (uint i = 0; i < count; i++)
            {
                try
                {
                    string id = dw.GetMonitorDevicePathAt(i);
                    if (string.IsNullOrEmpty(id)) continue;
                    Rectangle b = Rectangle.Empty;
                    try
                    {
                        NativeRect rc = dw.GetMonitorRECT(id);
                        b = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                    }
                    catch (Exception) { b = Rectangle.Empty; }
                    if (b.Width <= 0 || b.Height <= 0)
                    {
                        // 윈도우 배경화면 기능이 위치를 못 알려 주면(E_FAIL) 화면 장치 목록에서 같은 모니터를 찾습니다.
                        if (byDevice == null) byDevice = DeviceRects();
                        Rectangle found;
                        if (!byDevice.TryGetValue(id, out found)) continue;   // 지금 연결돼 있지 않은 모니터
                        b = found;
                        usedFallback = true;
                    }
                    if (b.Width <= 0 || b.Height <= 0) continue;
                    MonitorInfo m = new MonitorInfo();
                    m.Id = id;
                    m.Bounds = b;
                    m.Scale = ScaleFor(b);
                    m.WorkArea = Rectangle.Empty;
                    // 화면 목록에서 가장 많이 겹치는 화면을 짝으로 봅니다(사각형이 한 픽셀이라도 다르면 못 찾던 것을 고침).
                    Screen best = null;
                    long bestArea = 0;
                    foreach (Screen sc in screens)
                    {
                        Rectangle x = Rectangle.Intersect(sc.Bounds, b);
                        long area = (long)x.Width * x.Height;
                        if (area > bestArea) { bestArea = area; best = sc; }
                    }
                    if (best != null && bestArea * 2 >= (long)b.Width * b.Height)
                    {
                        m.Primary = best.Primary;
                        Rectangle wa = Rectangle.Intersect(best.WorkingArea, b);
                        if (wa.Width >= 200 && wa.Height >= 150) m.WorkArea = wa;
                    }
                    else
                    {
                        m.Primary = b.Left == 0 && b.Top == 0;
                    }
                    if (m.WorkArea.IsEmpty)
                    {
                        // 작업 영역을 못 구하면 아래쪽 작업 표시줄 높이만큼 비워 둡니다.
                        int taskbar = (int)Math.Round(48 * m.Scale);
                        m.WorkArea = new Rectangle(b.Left, b.Top, b.Width, Math.Max(100, b.Height - taskbar));
                    }
                    list.Add(m);
                }
                catch (Exception ex)
                {
                    Log.Error("모니터 정보 읽기", ex);
                }
            }
            if (usedFallback != lastUsedFallback)
            {
                lastUsedFallback = usedFallback;
                Log.Write(usedFallback
                    ? "모니터 위치를 배경화면 기능에서 읽지 못해 화면 장치 목록으로 짝지었습니다."
                    : "모니터 위치를 배경화면 기능에서 다시 읽습니다.");
            }
            // 왼쪽 화면부터(같으면 위쪽부터) 번호를 매깁니다.
            list.Sort(delegate(MonitorInfo a, MonitorInfo c)
            {
                if (a.Bounds.Left != c.Bounds.Left) return a.Bounds.Left.CompareTo(c.Bounds.Left);
                return a.Bounds.Top.CompareTo(c.Bounds.Top);
            });
            return list;
        }

        // 지금 연결된 모니터 목록(설정 창의 목록과 '달력 위치 정하기' 틀이 씁니다).
        public static List<MonitorInfo> ListMonitors()
        {
            List<MonitorInfo> list = new List<MonitorInfo>();
            if (!AppPaths.IsWindows) return list;
            IDesktopWallpaper dw = TryCreate();
            try
            {
                if (dw != null) list = ReadMonitors(dw);
            }
            catch (Exception ex) { Log.Error("모니터 목록 읽기", ex); }
            finally { Release(dw); }
            if (list.Count == 0)
            {
                // IDesktopWallpaper 를 못 쓰면 주 모니터 하나만 알려 줍니다(그릴 때도 주 모니터에만 그립니다).
                try
                {
                    Screen p = Screen.PrimaryScreen;
                    MonitorInfo m = new MonitorInfo();
                    m.Bounds = p.Bounds;
                    m.WorkArea = p.WorkingArea;
                    m.Primary = true;
                    m.Scale = PrimaryScale();
                    list.Add(m);
                }
                catch (Exception ex) { Log.Error("모니터 목록 읽기", ex); }
            }
            return list;
        }

        // 목록에 보여 줄 이름. 예: "모니터 2 (1920×1080, 주 모니터)"
        public static string Describe(MonitorInfo m, int number)
        {
            return "모니터 " + number.ToString(CultureInfo.InvariantCulture) + " (" + m.Bounds.Width.ToString(CultureInfo.InvariantCulture)
                + "×" + m.Bounds.Height.ToString(CultureInfo.InvariantCulture) + (m.Primary ? ", 주 모니터" : "") + ")";
        }

        // 설정에 따라 달력을 그릴 모니터를 고릅니다: 모든 모니터 / 고른 모니터 하나 / 주 모니터.
        // 고른 모니터가 지금 연결돼 있지 않으면 주 모니터에 그립니다.
        public static List<MonitorInfo> PickTargets(List<MonitorInfo> monitors, Settings s)
        {
            List<MonitorInfo> targets = new List<MonitorInfo>();
            if (monitors == null || monitors.Count == 0) return targets;
            if (s.AllMonitors)
            {
                targets.AddRange(monitors);
                return targets;
            }
            if (!string.IsNullOrEmpty(s.MonitorId))
            {
                foreach (MonitorInfo m in monitors)
                    if (string.Equals(m.Id, s.MonitorId, StringComparison.OrdinalIgnoreCase)) { targets.Add(m); return targets; }
            }
            foreach (MonitorInfo m in monitors) if (m.Primary) { targets.Add(m); return targets; }
            targets.Add(monitors[0]);
            return targets;
        }

        // 모니터 구성을 한 줄로(바뀌었는지 비교용)
        public static string LayoutKey()
        {
            if (!AppPaths.IsWindows) return "";
            StringBuilder sb = new StringBuilder();
            try
            {
                foreach (Screen sc in Screen.AllScreens)
                    sb.Append(sc.Bounds.ToString()).Append(sc.WorkingArea.ToString()).Append(sc.Primary ? "P" : "").Append(';');
            }
            catch (Exception) { }
            return sb.ToString();
        }

        static string SaveImage(Bitmap bmp, int index)
        {
            string dir = AppPaths.WallDir;
            // 같은 이름으로 덮어쓰면 윈도우가 새 그림을 다시 읽지 않을 수 있어 매번 새 이름을 씁니다.
            string path = Path.Combine(dir, "cal_" + index.ToString(CultureInfo.InvariantCulture) + "_" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture) + ".png");
            bmp.Save(path, ImageFormat.Png);
            return path;
        }

        static void CleanOld(List<string> keep)
        {
            try
            {
                foreach (string f in Directory.GetFiles(AppPaths.WallDir, "cal_*.png"))
                {
                    bool keepIt = false;
                    foreach (string k in keep) if (string.Equals(k, f, StringComparison.OrdinalIgnoreCase)) { keepIt = true; break; }
                    if (keepIt) continue;
                    // 방금 전 그림은 윈도우가 아직 쓰고 있을 수 있어 1분 지난 것만 지웁니다.
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-1))
                    {
                        try { File.Delete(f); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }

        static bool IsOurs(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try { return Path.GetFullPath(path).StartsWith(Path.GetFullPath(AppPaths.WallDir), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        // 달력을 그려 배경화면으로 설정합니다. 설정 s 에 원래 배경화면 백업을 적을 수 있습니다.
        public static void Apply(Settings s, List<CalEvent> events, DateTime today, string notice)
        {
            if (!AppPaths.IsWindows) return;
            IDesktopWallpaper dw = TryCreate();
            try
            {
                if (dw != null)
                {
                    List<MonitorInfo> monitors = null;
                    try { monitors = ReadMonitors(dw); }
                    catch (Exception ex) { Log.Error("모니터 목록 읽기", ex); }
                    if (monitors != null && monitors.Count > 0)
                    {
                        ApplyPerMonitor(dw, monitors, s, events, today, notice);
                        return;
                    }
                }
                ApplyLegacy(s, events, today, notice);
            }
            finally
            {
                Release(dw);
            }
        }

        static void ApplyPerMonitor(IDesktopWallpaper dw, List<MonitorInfo> monitors, Settings s, List<CalEvent> events, DateTime today, string notice)
        {
            // 처음 한 번, 원래 배경화면을 적어 둡니다.
            if (!s.BackupTaken)
            {
                s.BackupWallpapers.Clear();
                foreach (MonitorInfo m in monitors)
                {
                    try
                    {
                        string cur = dw.GetWallpaper(m.Id) ?? "";
                        if (!IsOurs(cur)) s.BackupWallpapers[m.Id] = cur;
                    }
                    catch (Exception ex) { Log.Error("원래 배경화면 읽기", ex); }
                }
                try { s.BackupPosition = dw.GetPosition(); } catch (Exception) { s.BackupPosition = -1; }
                s.BackupTaken = true;
                try { s.Save(); } catch (Exception ex) { Log.Error("설정 저장", ex); }
            }

            else
            {
                // 백업한 뒤에 새로 꽂은 모니터의 원래 배경화면도 적어 둡니다(달력을 끌 때 되돌릴 수 있게).
                bool added = false;
                foreach (MonitorInfo m in monitors)
                {
                    if (m.Id.Length == 0 || s.BackupWallpapers.ContainsKey(m.Id)) continue;
                    try
                    {
                        string cur = dw.GetWallpaper(m.Id) ?? "";
                        if (!IsOurs(cur)) { s.BackupWallpapers[m.Id] = cur; added = true; }
                    }
                    catch (Exception ex) { Log.Error("원래 배경화면 읽기", ex); }
                }
                if (added)
                {
                    try { s.Save(); } catch (Exception ex) { Log.Error("설정 저장", ex); }
                }
            }

            List<MonitorInfo> targets = PickTargets(monitors, s);

            try { dw.Enable(true); } catch (Exception) { }

            List<string> keep = new List<string>();

            // 달력을 그리지 않는 모니터에 예전 달력 그림이 남아 있으면 원래 배경화면으로 되돌립니다.
            // (주 모니터가 바뀌거나 보여 줄 모니터를 바꾼 경우. 그대로 두면 그 그림 파일이 지워져 빈 화면이 됩니다.)
            foreach (MonitorInfo m in monitors)
            {
                if (targets.Contains(m)) continue;
                try
                {
                    string cur = dw.GetWallpaper(m.Id) ?? "";
                    if (!IsOurs(cur)) continue;
                    string back = BackupFor(s, m.Id);
                    if (back.Length > 0) dw.SetWallpaper(m.Id, back);
                    else keep.Add(cur);   // 되돌릴 그림이 없으면 지금 그림을 지우지 않고 둡니다.
                }
                catch (Exception ex) { Log.Error("달력을 안 그리는 모니터 되돌리기", ex); }
            }

            LogLayout(monitors, targets, s);

            int index = 0;
            foreach (MonitorInfo m in targets)
            {
                RenderRequest q = new RenderRequest();
                q.ImageSize = m.Bounds.Size;
                q.WorkArea = new Rectangle(m.WorkArea.Left - m.Bounds.Left, m.WorkArea.Top - m.Bounds.Top, m.WorkArea.Width, m.WorkArea.Height);
                q.Scale = m.Scale;
                q.Today = today;
                q.Events = events;
                q.S = s;
                q.Notice = notice;
                using (Bitmap bmp = Renderer.Render(q))
                {
                    string path = SaveImage(bmp, index);
                    dw.SetWallpaper(m.Id, path);
                    keep.Add(path);
                }
                index++;
            }

            // 그림을 화면 크기 그대로 그렸으므로 '바둑판식/스팬'일 때만 '채우기'로 바꿉니다.
            try
            {
                int pos = dw.GetPosition();
                if (pos == PositionTile || pos == PositionSpan) dw.SetPosition(PositionFill);
            }
            catch (Exception ex) { Log.Error("배경화면 맞춤 설정", ex); }

            CleanOld(keep);
        }

        // 그 모니터에 되돌릴 원래 그림. 그 모니터 것이 없으면 다른 모니터의 원래 그림을 씁니다. 없으면 "".
        static string BackupFor(Settings s, string monitorId)
        {
            string v;
            if (s.BackupWallpapers.TryGetValue(monitorId, out v) && !string.IsNullOrEmpty(v) && File.Exists(v)) return v;
            foreach (KeyValuePair<string, string> kv in s.BackupWallpapers)
                if (!string.IsNullOrEmpty(kv.Value) && File.Exists(kv.Value)) return kv.Value;
            return "";
        }

        // 어느 모니터에 그렸는지 기록에 한 줄 남깁니다. 구성이나 설정이 바뀌었을 때만 적습니다.
        static string lastLayoutLog = "";

        static void LogLayout(List<MonitorInfo> monitors, List<MonitorInfo> targets, Settings s)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("배경화면 적용: 모니터 ").Append(monitors.Count).Append("대");
                for (int i = 0; i < monitors.Count; i++)
                {
                    MonitorInfo m = monitors[i];
                    sb.Append(" [").Append(i + 1).Append(": ").Append(m.Bounds.Width).Append('x').Append(m.Bounds.Height)
                      .Append(" @(").Append(m.Bounds.Left).Append(',').Append(m.Bounds.Top).Append(")")
                      .Append(" 작업영역 ").Append(m.WorkArea.Width).Append('x').Append(m.WorkArea.Height)
                      .Append(" 배율 ").Append(m.Scale.ToString("0.00", CultureInfo.InvariantCulture))
                      .Append(m.Primary ? " 주" : "").Append(targets.Contains(m) ? " ←달력" : "").Append(']');
                }
                string want = s.AllMonitors ? "모든 모니터에" : (string.IsNullOrEmpty(s.MonitorId) ? "주 모니터에만" : "고른 모니터 하나에");
                bool missing = !s.AllMonitors && !string.IsNullOrEmpty(s.MonitorId)
                    && (targets.Count == 0 || !string.Equals(targets[0].Id, s.MonitorId, StringComparison.OrdinalIgnoreCase));
                sb.Append(" · 설정: ").Append(want);
                if (missing) sb.Append("(그 모니터가 연결돼 있지 않아 주 모니터에 그림)");
                sb.Append(" · 여백 ").Append(s.MarginLeft).Append('/').Append(s.MarginTop).Append('/').Append(s.MarginRight).Append('/').Append(s.MarginBottom);
                string line = sb.ToString();
                if (line == lastLayoutLog) return;
                lastLayoutLog = line;
                Log.Write(line);
            }
            catch (Exception) { }
        }

        // IDesktopWallpaper 를 못 쓸 때: 주 모니터 크기로 한 장을 그려 설정합니다.
        static void ApplyLegacy(Settings s, List<CalEvent> events, DateTime today, string notice)
        {
            Screen primary = Screen.PrimaryScreen;
            if (!s.BackupTaken)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                    {
                        string cur = key == null ? "" : Convert.ToString(key.GetValue("WallPaper", ""));
                        if (!IsOurs(cur)) s.BackupLegacyPath = cur;
                    }
                }
                catch (Exception ex) { Log.Error("원래 배경화면 읽기", ex); }
                s.BackupTaken = true;
                try { s.Save(); } catch (Exception ex) { Log.Error("설정 저장", ex); }
            }

            RenderRequest q = new RenderRequest();
            q.ImageSize = primary.Bounds.Size;
            Rectangle wa = primary.WorkingArea;
            q.WorkArea = new Rectangle(wa.Left - primary.Bounds.Left, wa.Top - primary.Bounds.Top, wa.Width, wa.Height);
            q.Scale = PrimaryScale();
            q.Today = today;
            q.Events = events;
            q.S = s;
            q.Notice = notice;
            using (Bitmap bmp = Renderer.Render(q))
            {
                string path = SaveImage(bmp, 0);
                if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
                    Log.Write("SystemParametersInfo 실패: " + Marshal.GetLastWin32Error());
                List<string> keep = new List<string>();
                keep.Add(path);
                CleanOld(keep);
            }
        }

        // 원래 배경화면으로 되돌립니다.
        public static bool Restore(Settings s)
        {
            if (!AppPaths.IsWindows || !s.BackupTaken) return true;
            bool ok = false;
            IDesktopWallpaper dw = TryCreate();
            try
            {
                bool restoredAny = false;
                if (dw != null && s.BackupWallpapers.Count > 0)
                {
                    bool allEmpty = true;
                    foreach (KeyValuePair<string, string> kv in s.BackupWallpapers)
                    {
                        if (string.IsNullOrEmpty(kv.Value)) continue;
                        allEmpty = false;
                        try
                        {
                            if (File.Exists(kv.Value))
                            {
                                dw.SetWallpaper(kv.Key, kv.Value);
                                restoredAny = true;
                            }
                        }
                        catch (Exception ex) { Log.Error("배경화면 되돌리기", ex); }
                    }
                    if (allEmpty)
                    {
                        // 원래 그림 없이 단색 배경이었던 경우
                        try { dw.Enable(false); restoredAny = true; } catch (Exception ex) { Log.Error("배경화면 끄기", ex); }
                    }
                    if (s.BackupPosition >= 0)
                    {
                        try { dw.SetPosition(s.BackupPosition); } catch (Exception) { }
                    }
                }
                if (!restoredAny && !string.IsNullOrEmpty(s.BackupLegacyPath) && File.Exists(s.BackupLegacyPath))
                {
                    SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, s.BackupLegacyPath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    restoredAny = true;
                }
                if (!restoredAny) Log.Write("되돌릴 원래 배경화면 그림을 찾지 못했습니다. 윈도우 설정 > 개인 설정 > 배경에서 직접 골라 주세요.");
                ok = restoredAny;
            }
            finally
            {
                Release(dw);
            }
            s.BackupTaken = false;
            s.BackupWallpapers.Clear();
            s.BackupLegacyPath = "";
            s.BackupPosition = -1;
            try { s.Save(); } catch (Exception ex) { Log.Error("설정 저장", ex); }
            return ok;
        }
    }
}
