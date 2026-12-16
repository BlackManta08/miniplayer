# Lilt

Run Lilt.exe on x64 Windows 10 version 2004 or later, including Windows 11. Start playback in an app that shares its media session with Windows. Lilt follows the current Windows session, which may include a browser video. Drag the title to move the player. Hover over clipped titles for the full text. Click or drag the progress bar to seek when available. Dashes indicate an unknown duration. Closing Lilt leaves the music playing.

Build with the .NET 8 SDK using dotnet publish -c Release. The self-contained executable is in bin/Release/net8.0-windows10.0.19041.0/win-x64/publish.

## Qobuz desktop

Lilt keeps an actively playing Windows session. If the current session is paused or missing, Lilt also looks for a playing Qobuz session. When Windows has no session and Qobuz.exe is running, Lilt displays the Qobuz window title and uses system media keys.

Right-click Lilt and check **Prefer Qobuz desktop** if another app stays selected. This preference lasts until you uncheck it or close Lilt. A Qobuz Windows session takes priority over the window fallback.

Keep Qobuz open in a restored window (it can sit behind other apps). Lilt checks Windows UI Automation for English playback controls in the bottom player. Hover over the progress bar to see which controls were detected.

- Click or drag to seek when Qobuz exposes a writable timeline. A read-only clock can show progress without allowing seeking. Some normalized sliders support seeking without reporting a duration.
- The center button shows Pause while playing and Play while paused. Lilt reads the Qobuz button label or infers playback from clock movement. Without either signal it assumes playback initially and follows clicks in Lilt. External changes may leave that estimate out of sync.
- An outline heart adds the track through Qobuz. A filled heart is disabled to prevent accidental removal. If Lilt cannot identify an accessible favorite action, the heart opens setup. This feature applies to desktop fallback mode only.

Previous, play/pause and next still send system media keys in desktop mode. Another player may receive them. If Qobuz hides its controls when minimized or exposes no compatible accessibility controls, restore its window. Bluetooth Tweaker settings are unchanged.

### When Qobuz has no writable slider or favorite button

1. Restore Qobuz, select a track **outside your favorites** and let it reach roughly the middle. Keep the bottom player visible and move Lilt away from it.
2. Right-click Lilt, select **Prefer Qobuz desktop** if needed, then **Set up Qobuz controls…**. Clicking an unavailable bar or unrecognized heart also starts setup.
3. On the overlay, mark the left and right ends of the playback bar and the center of the **empty** track heart. Press Esc to cancel. Setup clicks only mark locations.
4. Click or drag in Lilt to seek. Click the outline heart to add the current track. Verify the result in Qobuz. If Qobuz provides no favorite status, Lilt keeps the outline and checks the empty-heart appearance before each click.

Mapped controls use visible colors to estimate progress. Times may remain blank. Qobuz must stay restored. Lilt brings it forward and briefly moves the pointer to click. Leave the pointer still during the click. Keep the strip uncovered for live progress. Repeat setup after changing window size, display scaling, theme or layout. A misidentified heart can toggle a favorite off, so always calibrate with an empty heart.

Lilt saves the window dimensions, coordinates, bar colors and a small grid of heart color samples locally in `%LOCALAPPDATA%\Lilt\controls.json`. **Forget Qobuz controls** deletes this file and restores automatic detection.
