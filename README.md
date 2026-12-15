#Lilt#

Run Lilt.exe on x64 Windows 10 version 2004 or later, including Windows 11. Start playback in an app that shares its media session with Windows. Lilt follows the current Windows session, which may include a browser video. Drag the title or artwork to move the player. Hover over clipped titles for the full text. Click the progress bar to seek when available. Dashes indicate an unknown duration. Closing Lilt leaves the music playing.

Build with the .NET 8 SDK using dotnet publish -c Release. The self-contained executable is in bin/Release/net8.0-windows10.0.19041.0/win-x64/publish.

## Qobuz desktop

Lilt keeps an actively playing Windows session. If the current session is paused or missing, Lilt also looks for a playing Qobuz session. When Windows has no session and Qobuz.exe is running, Lilt displays the Qobuz window title and uses system media keys.

Right-click Lilt and check **Prefer Qobuz desktop** if another app stays selected. This preference lasts until you uncheck it or close Lilt. A Qobuz Windows session takes priority over the window fallback.

In **System media keys** mode, Qobuz may show only its app name. Artwork, playback state, timing and seeking are unavailable. Play/pause, previous and next work only if Qobuz responds to keyboard media keys. Another app can receive them. Close competing players when testing. Bluetooth Tweaker can stay enabled for the first test. Compare a physical keyboard media key with the same Lilt button to check routing.
