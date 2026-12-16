using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace Lilt;

// Access UI Automation only on a worker thread. Never keep elements between polls.
internal static class Qobuz
{
    internal record Snapshot(string Title, bool? Playing = null, double Position = 0,
        double Duration = 0, bool Seekable = false, bool? Favorite = null,
        string Details = "No accessible playback controls", double? Fraction = null);

    static readonly Regex SeekName = new(@"\b(seek|scrub|playback|position|progress|timeline|track time)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static double? Seconds(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length is < 2 or > 3) return null;
        double total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is < 1 or > 3 || !parts[i].All(char.IsAsciiDigit)) return null;
            int value = int.Parse(parts[i]);
            if (i > 0 && (parts[i].Length != 2 || value > 59)) return null;
            total = total * 60 + value;
        }
        return total;
    }

    internal static double Target(double min, double max, double fraction) =>
        min + Math.Clamp(fraction, 0, 1) * (max - min);

    internal static bool? FavoriteState(string name) => name switch
    {
        "add to favorites" or "add track to favorites" or "add this track to favorites"
            or "add to my favorites" or "add to favourites" => false,
        "remove from favorites" or "remove track from favorites" or "remove this track from favorites"
            or "remove from my favorites" or "remove from favourites" => true,
        _ => null
    };

    internal static Snapshot Read(string expected = null, double? seek = null, bool add = false)
    {
        var processes = Process.GetProcessesByName("Qobuz");
        try
        {
            foreach (var p in processes)
            {
                try
                {
                    var title = p.MainWindowTitle.Trim();
                    if (title.Length == 0 || p.MainWindowHandle == IntPtr.Zero) continue;
                    if (expected != null && title != expected) continue;
                    try
                    {
                        var root = AutomationElement.FromHandle(p.MainWindowHandle);
                        return Inspect(root, title, seek, add);
                    }
                    catch (Exception ex)
                    {
                        return new Snapshot(title, Details: "Qobuz controls unavailable (" + ex.GetType().Name + ")");
                    }
                }
                catch (InvalidOperationException) { } // Process exited.
                catch (System.ComponentModel.Win32Exception) { }
            }
            return null;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    static Snapshot Inspect(AutomationElement root, string title, double? seek, bool add)
    {
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Top < -10000)
            return new Snapshot(title, Details: "Restore the Qobuz window to expose its controls.");

        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        var types = new[] { ControlType.Button, ControlType.Slider, ControlType.Text, ControlType.ProgressBar };
        var filter = new OrCondition(types.Select(t =>
            (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        AutomationElementCollection elements;
        using (cache.Activate()) elements = root.FindAll(TreeScope.Descendants, filter);

        // Restrict actions to the bottom player, excluding track lists and library buttons.
        var row = elements.Cast<AutomationElement>().Select(e => new
        {
            Element = e, Type = e.Cached.ControlType, Name = e.Cached.Name.Trim().ToLowerInvariant(),
            Box = e.Cached.BoundingRectangle
        }).Where(x => !x.Element.Cached.IsOffscreen && !x.Box.IsEmpty &&
            x.Box.Top >= window.Bottom - Math.Min(window.Height * .28, Math.Max(120, window.Width * .16))
            && x.Box.Bottom <= window.Bottom + 2).ToArray();

        var buttons = row.Where(x => x.Type == ControlType.Button).ToArray();
        var transport = buttons.Where(x => x.Name is "play" or "pause" or "resume" or "play track" or "pause track" or "play (space)" or "pause (space)")
            .OrderByDescending(x => x.Box.Top).FirstOrDefault();
        bool? playing = transport == null ? null : transport.Name.StartsWith("pause");
        var clocks = row.Where(x => x.Type == ControlType.Text && Seconds(x.Name.TrimStart('-', '−')) != null)
            .OrderBy(x => x.Box.Left).ToArray();

        var sliders = row.Where(x => (x.Type == ControlType.Slider || x.Type == ControlType.ProgressBar)
            && !x.Name.Contains("volume") && !x.Name.Contains("balance")
            && (SeekName.IsMatch(x.Name) || (x.Box.Width > window.Width * .25 && clocks.Length == 2
                && clocks[0].Box.Right <= x.Box.Left + 10 && clocks[1].Box.Left >= x.Box.Right - 10)))
            .ToArray();
        double duration = 0, position = 0;
        if (clocks.Length == 2 && Math.Abs(clocks[0].Box.Top - clocks[1].Box.Top) < 10)
        {
            position = Seconds(clocks[0].Name).GetValueOrDefault();
            var end = clocks[1].Name;
            duration = Seconds(end.TrimStart('-', '−')).Value;
            if (end.StartsWith('-') || end.StartsWith('−')) duration += position;
            if (position > duration) duration = position = 0;
        }

        bool seekable = false;
        double? fraction = null;
        if (sliders.Length == 1 && sliders[0].Element.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern))
        {
            var range = (RangeValuePattern)pattern;
            var r = range.Current;
            double min = r.Minimum, max = r.Maximum;
            if (max > min && double.IsFinite(max - min) && double.IsFinite(r.Value))
            {
                // A normalized or percentage range alone does not tell us the duration.
                if (duration == 0 && min == 0 && max > 1 && max != 100 && max != 1000)
                    duration = max >= 10000 ? max / 1000 : max;
                fraction = Math.Clamp((r.Value - min) / (max - min), 0, 1);
                position = duration * fraction.Value;
                seekable = !r.IsReadOnly && sliders[0].Element.Current.IsEnabled;
                if (seek.HasValue && seekable && root.Current.Name.Trim() == title)
                    range.SetValue(Target(min, max, seek.Value));
            }
        }

        bool? favorite = null;
        if (transport != null && (sliders.Length == 1 || clocks.Length == 2))
        {
            var hearts = buttons.Where(x => FavoriteState(x.Name).HasValue &&
                Math.Abs(x.Box.Top + x.Box.Height / 2 - transport.Box.Top - transport.Box.Height / 2) <
                Math.Max(18, transport.Box.Height * .65)).ToArray();
            if (hearts.Length == 1 && hearts[0].Element.Current.IsEnabled &&
                hearts[0].Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            {
                favorite = FavoriteState(hearts[0].Name);
                if (add && favorite == false && root.Current.Name.Trim() == title &&
                    FavoriteState(hearts[0].Element.Current.Name.Trim().ToLowerInvariant()) == false)
                    ((InvokePattern)invoke).Invoke();
            }
        }
        return new Snapshot(title, playing, position, duration, seekable, favorite,
            $"Qobuz • {clocks.Length} clocks, {sliders.Length} timeline candidates, {buttons.Length} buttons. " +
            (seekable ? "Seeking available." : "No writable timeline. Keep Qobuz restored."), fraction);
    }
}
