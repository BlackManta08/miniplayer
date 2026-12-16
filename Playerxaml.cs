using System;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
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
    QobuzMap map = QobuzMap.Load();
    bool mediaKeys;

    async Task Configure()
    {
        if (acting || desktop == null || !mediaKeys) return;
        acting = true;
        try
        {
            var result = await QobuzMap.Setup(this, desktop.Title);
            if (result != null)
            {
                QobuzMap.Save(result);
                map = result;
                preferQobuz.IsChecked = true;
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Qobuz setup"); }
        finally { acting = false; nextProbe = 0; UpdatePlayer(); }
    }
    long nextProbe, lastAdvance;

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

    Qobuz.Snapshot desktop;
    bool dragging, acting;
    double lastPosition;
    string dragTitle;
    Session dragSession;

    void SetPlaying(bool value)
    {
        playing = value;
        Toggle.ToolTip = playing ? "Pause" : "Play";
        System.Windows.Automation.AutomationProperties.SetName(Toggle, (string)Toggle.ToolTip);
        Symbol.Data = Geometry.Parse(playing ? "M0,0H5V16H0Z M9,0H14V16H9Z" : "M1,0L14,8L1,16Z");
    }

    async Task<bool> ShowQobuz()
    {
        if (Environment.TickCount64 >= nextProbe)
        {
            var previous = desktop;
            desktop = await Task.Run(() => Qobuz.Read());
            if (desktop != null && map != null)
            {
                var title = desktop.Title;
                var saved = map;
                var fraction = await Task.Run(() => saved.Progress(title));
                if (fraction.HasValue)
                    desktop = desktop with { Fraction = fraction, Position = fraction.Value * desktop.Duration };
            }
            if (desktop != null && desktop.Playing == null)
            {
                // Some players expose the clock but give the toggle a static label.
                var now = Environment.TickCount64;
                if (previous?.Title != desktop.Title || !mediaKeys)
                    lastAdvance = now;
                else if (previous.Position != desktop.Position || previous.Fraction != desktop.Fraction)
                {
                    lastAdvance = now;
                    SetPlaying(true);
                }
                else if ((desktop.Duration > 0 || desktop.Fraction.HasValue) && now - lastAdvance > 2200)
                    SetPlaying(false);
            }
            nextProbe = Environment.TickCount64 + 450;
        }
        var q = desktop;
        if (q == null) return false;
        bool changed = !mediaKeys || Song.Text != q.Title;
        session = null;
        refresh = default;
        mediaKeys = true;
        Song.Text = q.Title;
        Song.ToolTip = q.Title;
        Artist.Text = map != null ? "Qobuz · Mapped controls" : q.Seekable ? "Qobuz" : "Qobuz · System media keys";
        Artist.ToolTip = Rail.ToolTip = map != null ? "Click or drag to seek in Qobuz. Keep its bar visible for live progress."
            : q.Details + " Right-click Lilt to set up Qobuz controls.";
        Controls.IsEnabled = Previous.IsEnabled = Toggle.IsEnabled = Next.IsEnabled = true;
        SetPlaying(q.Playing ?? (changed || playing));
        Favorite.Visibility = Visibility.Visible;
        Favorite.IsEnabled = q.Favorite != true && !acting;
        Favorite.Content = q.Favorite == true ? "♥" : "♡";
        Favorite.ToolTip = map == null && q.Favorite == null ? "Set up Qobuz controls" :
            q.Favorite == true ? "Already in Qobuz favorites" : "Add to Qobuz favorites";
        System.Windows.Automation.AutomationProperties.SetName(Favorite, (string)Favorite.ToolTip);
        length = q.Duration;
        Timeline(q.Position, q.Seekable || map != null, q.Fraction);
        return true;
    }

    async Task DesktopAction(double? seek = null)
    {
        if (acting || !mediaKeys || desktop == null) return;
        acting = true;
        Favorite.IsEnabled = false;
        string title = desktop.Title;
        try
        {
            if (map != null) await map.Click(title, seek);
            else await Task.Run(() => Qobuz.Read(title, seek, add: seek == null));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Qobuz controls"); }
        finally
        {
            acting = false;
            nextProbe = 0;
            UpdatePlayer();
        }
    }

    async void AddFavorite(object sender, RoutedEventArgs e)
    {
        if (desktop?.Favorite == null && map == null) await Configure();
        else await DesktopAction();
    }

    Manager manager;
    Session session;
    bool busy, playing, seekable;
    double start, length;
    DateTime refresh;

    public Player()
    {
        InitializeComponent();
        var setup = new MenuItem { Header = "Set up Qobuz controls…" };
        var forget = new MenuItem { Header = "Forget Qobuz controls" };
        setup.Click += async (_, _) => await Configure();
        forget.Click += (_, _) =>
        {
            try { QobuzMap.Save(null); map = null; nextProbe = 0; }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Lilt"); }
        };
        ContextMenu = new ContextMenu { Items = { preferQobuz, setup, forget } };
        ContextMenu.Opened += (_, _) =>
        {
            setup.IsEnabled = mediaKeys && !acting;
            forget.IsEnabled = map != null && !acting;
        };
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

    void Timeline(double position, bool enabled, double? fraction = null)
    {
        seekable = enabled && (length > 0 || fraction.HasValue || (mediaKeys && map != null));
        lastPosition = position;
        if (dragging) return;
        Rail.Cursor = seekable ? Cursors.Hand : Cursors.Arrow;
        position = Math.Clamp(position, 0, Math.Max(0, length));
        Progress.Width = Rail.Width * (fraction ?? (length > 0 ? position / length : 0));
        Elapsed.Text = length > 0 ? Clock(position) : "--:--";
        Duration.Text = length > 0 ? Clock(length) : "--:--";
    }

    void Idle(string hint)
    {
        mediaKeys = false;
        session = null;
        Favorite.Visibility = Visibility.Collapsed;
        refresh = default;
        Rail.ToolTip = null;
        Controls.IsEnabled = false;
        Song.Text = "Lilt";
        Artist.Text = hint;
        Song.ToolTip = Artist.ToolTip = null;
        length = 0;
        Timeline(0, false);
    }

    async void UpdatePlayer()
    {
        if (busy || acting || dragging) return;
        busy = true;
        try
        {
            manager ??= await Manager.RequestAsync();
            var current = SelectSession();
            if (current == null && await ShowQobuz()) return;
            current ??= manager.GetCurrentSession();
            Favorite.Visibility = Visibility.Collapsed;
            Rail.ToolTip = null;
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
            SetPlaying(playing);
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
        }
        catch (Exception) { manager = null; Idle("Reconnecting…"); }
        finally { busy = false; }
    }

    async void Command(object sender, RoutedEventArgs e)
    {
        if (mediaKeys)
        {
            if (acting || desktop == null) return;
            // VK_MEDIA_PREV_TRACK, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PLAY_PAUSE
            ushort keyCode = (ushort)(sender == Previous ? 0xB1 : sender == Next ? 0xB0 : 0xB3);
            var inputs = new[]
            {
                new Input { Type = 1, Key = keyCode, Flags = 1 }, // extended key
                new Input { Type = 1, Key = keyCode, Flags = 3 }  // extended key up
            };
            if (SendInput(2, inputs, Marshal.SizeOf<Input>()) != 2)
                MessageBox.Show(this, "Windows blocked the media key.", "Lilt");
            else if (sender == Toggle && desktop.Playing == null)
            {
                lastAdvance = Environment.TickCount64;
                SetPlaying(!playing);
            }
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

    double Fraction(MouseEventArgs e) => Math.Clamp(e.GetPosition(Rail).X / Rail.Width, 0, 1);

    void BeginSeek(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!seekable && mediaKeys && map == null) { _ = Configure(); return; }
        if (!seekable || acting || !Rail.CaptureMouse()) return;
        dragging = true;
        dragTitle = Song.Text;
        dragSession = session;
        PreviewSeek(sender, e);
    }

    void PreviewSeek(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        Progress.Width = Rail.Width * Fraction(e);
        if (length > 0) Elapsed.Text = Clock(length * Fraction(e));
    }

    void EndSeek(object sender, MouseEventArgs e)
    {
        dragging = false;
        Timeline(lastPosition, seekable, mediaKeys ? desktop?.Fraction : null);
    }

    async void Seek(object sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        e.Handled = true;
        double fraction = Fraction(e);
        Rail.ReleaseMouseCapture();
        if (!seekable || dragTitle != Song.Text || dragSession != session) return;
        if (mediaKeys) { await DesktopAction(fraction); return; }
        if (session == null) return;
        var target = start + length * fraction;
        try { await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(target).Ticks); }
        catch (Exception) { UpdatePlayer(); }
    }
}
