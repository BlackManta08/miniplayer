using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Lilt;
public partial class Player : Window
{
    [STAThread]
    public static void Main() => new Application().Run(new Player());
    readonly MenuItem preferQobuz = new() { Header = "Prefer Qobuz desktop", IsCheckable = true };
    bool mediaKeys;
    string qobuzTitle;
    long nextProbe;

    // This project targets win-x64. INPUT contains an aligned union sized for MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")]
    static extern uint SendInput(uint count, Input[] inputs, int size);

    static string ReadQobuzTitle()
    {
        var processes = Process.GetProcessesByName("Qobuz");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var title = process.MainWindowTitle.Trim();
                    if (title.Length > 0) return title;
                }
                catch (InvalidOperationException) { } // Process exited during enumeration.
                catch (System.ComponentModel.Win32Exception) { }
            }
            return processes.Length > 0 ? "Qobuz" : null;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    Session SelectSession()
    {
        var current = manager.GetCurrentSession();
        if (preferQobuz.IsChecked != true && current?.GetPlaybackInfo().PlaybackStatus == Status.Playing)
            return current;

        Session paused = null;
        foreach (var candidate in manager.GetSessions())
        {
            if (!candidate.SourceAppUserModelId.Contains("Qobuz", StringComparison.OrdinalIgnoreCase))
                continue;
            if (candidate.GetPlaybackInfo().PlaybackStatus == Status.Playing) return candidate;
            paused ??= candidate;
        }
        if (preferQobuz.IsChecked || current == null) return paused;
        return current;
    }

    bool ShowQobuz()
    {
        if (Environment.TickCount64 >= nextProbe)
        {
            qobuzTitle = ReadQobuzTitle();
            nextProbe = Environment.TickCount64 + 1000;
        }
        if (qobuzTitle == null) return false;
        Idle("Qobuz · System media keys");
        mediaKeys = true;
        Song.Text = qobuzTitle;
        Song.ToolTip = qobuzTitle;
        Artist.ToolTip = "Media keys may control another app. Right-click for source preference.";
        Controls.IsEnabled = Previous.IsEnabled = Toggle.IsEnabled = Next.IsEnabled = true;
        Toggle.ToolTip = "Play / pause (system media key)";
        System.Windows.Automation.AutomationProperties.SetName(Toggle, (string)Toggle.ToolTip);
        Symbol.Data = Geometry.Parse("M0,0L9,8L0,16Z M11,0H14V16H11Z M16,0H19V16H16Z");
        return true;
    }

    Manager manager;
    Session session;
    bool busy, playing, seekable;
    double start, length;
    string key;
    DateTime refresh;

    public Player()
    {
        InitializeComponent();
        ContextMenu = new ContextMenu { Items = { preferQobuz } };
        preferQobuz.Click += (_, _) => { nextProbe = 0; UpdatePlayer(); };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => UpdatePlayer();
        Loaded += (_, _) => { timer.Start(); UpdatePlayer(); };
        Closed += (_, _) => timer.Stop();
    }

    void MovePlayer(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    void Quit(object sender, RoutedEventArgs e) => Close();
    static string Clock(double seconds) => $"{(int)(seconds/60)}:{(int)(seconds%60):00}";

    void Timeline(double position, bool enabled)
    {
        seekable = enabled && length > 0;
        Rail.Cursor = seekable ? Cursors.Hand : Cursors.Arrow;
        position = Math.Clamp(position, 0, Math.Max(0, length));
        Progress.Width = length > 0 ? Rail.Width * position / length : 0;
        Elapsed.Text = length > 0 ? Clock(position) : "--:--";
        Duration.Text = length > 0 ? Clock(length) : "--:--";
    }

    void Idle(string hint)
    {
        mediaKeys = false;
        session = null;
        key = null;
        refresh = default;
        Art.Source = null;
        Controls.IsEnabled = false;
        Song.Text = "Lilt";
        Artist.Text = hint;
        Song.ToolTip = Artist.ToolTip = null;
        length = 0;
        Timeline(0, false);
    }

    async void UpdatePlayer()
    {
        if (busy) return;
        busy = true;
        try
        {
            manager ??= await Manager.RequestAsync();
            var current = SelectSession();
            if (current == null && ShowQobuz()) return;
            current ??= manager.GetCurrentSession();
            mediaKeys = false;
            if (current == null) { Idle("Play music to begin"); return; }
            if (session?.SourceAppUserModelId != current.SourceAppUserModelId) refresh = default;
            session = current;
            var info = current.GetPlaybackInfo();
            playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Controls.IsEnabled = true;
            var c = info.Controls;
            Toggle.IsEnabled = c.IsPlayPauseToggleEnabled || (playing ? c.IsPauseEnabled : c.IsPlayEnabled);
            Previous.IsEnabled = c.IsPreviousEnabled;
            Next.IsEnabled = c.IsNextEnabled;
            Toggle.ToolTip = playing ? "Pause" : "Play";
            System.Windows.Automation.AutomationProperties.SetName(Toggle, (string)Toggle.ToolTip);
            Symbol.Data = Geometry.Parse(playing ? "M0,0H5V16H0Z M9,0H14V16H9Z" : "M1,0L14,8L1,16Z");
            var t = current.GetTimelineProperties();
            start = t.StartTime.TotalSeconds;
            length = (t.EndTime - t.StartTime).TotalSeconds;
            double pos = t.Position.TotalSeconds - start;
            var age = (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds;
            if (playing && age > 0 && age < 86400) pos += age * (info.PlaybackRate ?? 1);
            Timeline(pos, c.IsPlaybackPositionEnabled);
            if (DateTime.UtcNow < refresh) return;
            refresh = DateTime.UtcNow.AddSeconds(1);
            var media = await current.TryGetMediaPropertiesAsync();
            Song.Text = string.IsNullOrWhiteSpace(media.Title) ? "Untitled" : media.Title;
            Artist.Text = string.IsNullOrWhiteSpace(media.Artist) ? media.AlbumTitle : media.Artist;
            Song.ToolTip = Song.Text;
            Artist.ToolTip = Artist.Text;
            var id = string.Join("\n", current.SourceAppUserModelId, media.Title, media.Artist, media.AlbumTitle);
            if (id == key) return;
            Art.Source = null;
            if (media.Thumbnail == null) return;
            try
            {
                using var stream = await media.Thumbnail.OpenReadAsync();
                using var input = stream.AsStreamForRead();
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 200;
                bitmap.StreamSource = input;
                bitmap.EndInit();
                Art.Source = bitmap;
                key = id;
            }
            catch (Exception) { /* Keep the music glyph for unsupported artwork. */ }
        }
        catch (Exception) { manager = null; Idle("Reconnecting…"); }
        finally { busy = false; }
    }

    async void Command(object sender, RoutedEventArgs e)
    {
        if (mediaKeys)
        {
            if (ReadQobuzTitle() == null) { nextProbe = 0; UpdatePlayer(); return; }
            // VK_MEDIA_PREV_TRACK, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PLAY_PAUSE
            ushort keyCode = (ushort)(sender == Previous ? 0xB1 : sender == Next ? 0xB0 : 0xB3);
            var inputs = new[]
            {
                new Input { Type = 1, Key = keyCode, Flags = 1 }, // extended key
                new Input { Type = 1, Key = keyCode, Flags = 3 }  // extended key up
            };
            if (SendInput(2, inputs, Marshal.SizeOf<Input>()) != 2)
                MessageBox.Show(this, "Windows blocked the media key.", "Lilt");
            nextProbe = 0;
            return;
        }
        var s = session;
        if (s == null) return;
        try
        {
            if (sender == Previous) await s.TrySkipPreviousAsync();
            else if (sender == Next) await s.TrySkipNextAsync();
            else if (s.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled) await s.TryTogglePlayPauseAsync();
            else if (playing) await s.TryPauseAsync();
            else await s.TryPlayAsync();
            refresh = default;
            UpdatePlayer();
        }
        catch (Exception) { UpdatePlayer(); }
    }

    async void Seek(object sender, MouseButtonEventArgs e)
    {
        if (!seekable || session == null) return;
        e.Handled = true;
        var target = start + length * Math.Clamp(e.GetPosition(Rail).X / Rail.Width, 0, 1);
        try { await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(target).Ticks); }
        catch (Exception) { UpdatePlayer(); }
    }
}
