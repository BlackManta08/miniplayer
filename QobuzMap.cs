using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lilt;

// Coordinates refer to the client area, so moving the window does not invalidate them.
internal record QobuzMap(int Width, int Height, uint Dpi, int Left, int Right, int Y,
    int HeartX, int HeartY, int[] EmptyHeart, int Played, int Remaining)
{
    static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lilt", "controls.json");

    internal static QobuzMap Load()
    {
        try { return JsonSerializer.Deserialize<QobuzMap>(File.ReadAllText(FileName)); }
        catch (Exception) { return null; }
    }

    internal static void Save(QobuzMap map)
    {
        if (map == null) { File.Delete(FileName); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(FileName));
        File.WriteAllText(FileName, JsonSerializer.Serialize(map));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Pixel { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Bounds b);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Pixel p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref Pixel p);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pixel p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pixel p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Mouse[] data, int size);
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Mouse { [FieldOffset(20)] public uint Flags; }

    [DllImport("gdi32.dll")] static extern bool SetViewportOrgEx(IntPtr dc, int x, int y, IntPtr old);

    // Read the composed screen, including GPU-rendered content, in client coordinates.
    static IntPtr ScreenDC(IntPtr h)
    {
        var origin = new Pixel();
        if (!ClientToScreen(h, ref origin)) throw new InvalidOperationException("Qobuz moved.");
        var dc = GetDC(IntPtr.Zero);
        if (dc != IntPtr.Zero && SetViewportOrgEx(dc, origin.X, origin.Y, IntPtr.Zero)) return dc;
        if (dc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, dc);
        throw new InvalidOperationException("Could not read the Qobuz controls.");
    }

    static IntPtr WindowFor(string title)
    {
        var processes = Process.GetProcessesByName("Qobuz");
        try
        {
            foreach (var p in processes)
                if (p.MainWindowHandle != IntPtr.Zero && !IsIconic(p.MainWindowHandle)
                    && p.MainWindowTitle.Trim() == title) return p.MainWindowHandle;
            return IntPtr.Zero;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    static bool Visible(IntPtr h, int x, int y)
    {
        var p = new Pixel { X = x, Y = y };
        return ClientToScreen(h, ref p) && GetAncestor(WindowFromPoint(p), 2) == h;
    }

    internal static async Task<QobuzMap> Setup(Window owner, string title)
    {
        var h = WindowFor(title);
        if (h == IntPtr.Zero || !GetClientRect(h, out var b))
            throw new InvalidOperationException("Restore Qobuz and start a track first.");
        SetForegroundWindow(h);
        await Task.Delay(250);
        var origin = new Pixel();
        if (!ClientToScreen(h, ref origin)) return null;
        var prompt = new TextBlock { Foreground = Brushes.White, Background = Brushes.Black,
            FontSize = 17, Padding = new Thickness(14), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        var overlay = new Window { Owner = owner, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Topmost = true,
            Background = new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)), Cursor = Cursors.Cross,
            ShowInTaskbar = false, Content = prompt, Width = 1, Height = 1 };
        overlay.Loaded += (_, _) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
            SetWindowPos(handle, new IntPtr(-1), origin.X, origin.Y, b.Right, b.Bottom, 0);
        };
        string[] steps = { "Click the LEFT end of the Qobuz progress bar",
            "Click the RIGHT end of the same bar", "Click the center of the EMPTY track heart" };
        var points = new Pixel[3];
        int step = 0;
        void ShowStep() => prompt.Text = $"{step+1}/3   {steps[step]}\nUse a partly played track outside Favorites. Esc cancels.";
        ShowStep();
        overlay.KeyDown += (_, e) => { if (e.Key == Key.Escape) overlay.Close(); };
        overlay.MouseLeftButtonUp += (_, _) =>
        {
            if (!GetCursorPos(out var point) || !ScreenToClient(h, ref point)) return;
            if (step == 1 && (point.X - points[0].X < 80 || Math.Abs(point.Y - points[0].Y) > 10))
            {
                prompt.Text = "Choose the other end of the same horizontal bar. Esc cancels.";
                return;
            }
            points[step++] = point;
            if (step == 3) overlay.DialogResult = true;
            else ShowStep();
        };
        if (overlay.ShowDialog() != true) return null;
        var heart = points[2];
        // Move away from the heart so that its normal appearance is sampled.
        SetCursorPos(origin.X + b.Right / 2, origin.Y + b.Bottom / 2);
        await Task.Delay(450);
        var map = new QobuzMap(b.Right, b.Bottom, GetDpiForWindow(h), points[0].X, points[1].X,
            (points[0].Y + points[1].Y) / 2, heart.X, heart.Y, null, 0, 0);
        if (!map.Valid(h) || !Visible(h, heart.X, heart.Y) || !map.BarVisible(h))
            throw new InvalidOperationException("Uncover the entire Qobuz player strip and try again.");
        var dc = ScreenDC(h);
        try
        {
            var icon = map.Icon(dc);
            if (icon.Any(c => c < 0) || icon.Max(c => Distance(c, icon[0])) < 60)
                throw new InvalidOperationException("Empty heart was unclear. Mark its center and try again.");
            // Pick the highest-contrast scan line near the marked ends.
            var best = Enumerable.Range(map.Y - 3, 7).Select(y =>
                (y, a: GetPixel(dc, map.Left + 8, y), z: GetPixel(dc, map.Right - 8, y)))
                .OrderByDescending(t => Distance(t.a, t.z)).First();
            if (best.a < 0 || best.z < 0 || Distance(best.a, best.z) < 45)
                throw new InvalidOperationException("Play to the middle of a track and mark the bar again.");
            var result = map with { EmptyHeart = icon, Played = best.a, Remaining = best.z, Y = best.y };
            var progress = result.Progress(title);
            if (progress == null || progress < .03 || progress > .97)
                throw new InvalidOperationException("Could not see both parts of the bar. Use a partly played track and try again.");
            return result;
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

    bool Valid(IntPtr h) => h != IntPtr.Zero && GetClientRect(h, out var b) &&
        b.Right == Width && b.Bottom == Height && GetDpiForWindow(h) == Dpi &&
        Left >= 0 && Right < Width && Right - Left >= 80 && Y >= 4 && Y < Height - 4 &&
        HeartX >= 8 && HeartX < Width - 8 && HeartY >= 8 && HeartY < Height - 8;

    bool BarVisible(IntPtr h) => Enumerable.Range(0, 9).All(i => Visible(h, Left + (Right - Left) * i / 8, Y));

    int[] Icon(IntPtr dc) => Enumerable.Range(0, 81)
        .Select(i => GetPixel(dc, HeartX + 2 * (i % 9 - 4), HeartY + 2 * (i / 9 - 4))).ToArray();

    internal static int Distance(int a, int b) => Math.Abs((a & 255) - (b & 255)) +
        Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) + Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255));

    internal double? Estimate(int[] colors)
    {
        int played = 0, remaining = 0, reversed = 0;
        int tolerance = Math.Min(60, Distance(Played, Remaining) / 3);
        foreach (int c in colors)
        {
            if (Distance(c, Played) <= tolerance)
            {
                played++;
                if (remaining > 2) reversed++;
            }
            else if (Distance(c, Remaining) <= tolerance) remaining++;
        }
        if (colors.Length == 0 || played + remaining < colors.Length * .8 || reversed > 3) return null;
        return (double)played / (played + remaining);
    }

    internal double? Progress(string title)
    {
        var h = WindowFor(title);
        if (!Valid(h) || !BarVisible(h)) return null;
        var dc = ScreenDC(h);
        try { return Estimate(Enumerable.Range(0, 101).Select(i =>
            GetPixel(dc, Left + (Right - Left) * i / 100, Y)).ToArray()); }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    internal async Task Click(string title, double? fraction)
    {
        var h = WindowFor(title);
        if (!Valid(h)) throw new InvalidOperationException("Restore the original Qobuz window size or set up the controls again.");
        SetForegroundWindow(h);
        await Task.Delay(200);
        int x = fraction.HasValue ? (int)Math.Round(Qobuz.Target(Left, Right, fraction.Value)) : HeartX;
        int y = fraction.HasValue ? Y : HeartY;
        if (!Visible(h, x, y) || Progress(title) == null)
            throw new InvalidOperationException("Uncover the Qobuz player strip or repeat setup.");
        if (fraction == null)
        {
            var dc = ScreenDC(h);
            try
            {
                if (EmptyHeart?.Length != 81 || Icon(dc).Zip(EmptyHeart, Distance).Count(d => d > 35) > 3)
                    throw new InvalidOperationException("The heart no longer matches the empty heart. Check whether this track is already saved.");
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }
        var target = new Pixel { X = x, Y = y };
        if (!ClientToScreen(h, ref target) || !GetCursorPos(out var old) ||
            !SetCursorPos(target.X, target.Y)) throw new InvalidOperationException("Could not reach Qobuz.");
        try
        {
            var check = new Pixel { X = x, Y = y };
            if (WindowFor(title) != h || !Valid(h) || !ClientToScreen(h, ref check) ||
                check.X != target.X || check.Y != target.Y || !GetCursorPos(out var current) ||
                current.X != target.X || current.Y != target.Y || GetAncestor(WindowFromPoint(current), 2) != h)
                throw new InvalidOperationException("Qobuz changed. Try again.");
            if (SendInput(2, new[] { new Mouse { Flags = 2 }, new Mouse { Flags = 4 } }, 40) != 2)
                throw new InvalidOperationException("Windows blocked the Qobuz click.");
            await Task.Delay(70);
        }
        finally
        {
            if (GetCursorPos(out var p) && p.X == target.X && p.Y == target.Y) SetCursorPos(old.X, old.Y);
        }
    }
}
