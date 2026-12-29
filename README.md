# TunePill

A small now-playing pill for the top of your Windows screen. It shows the cover, a live visualizer and playback buttons. Click it and it springs open into a full card with lyrics.

| Compact | Song change | Volume |
|---|---|---|
| ![Compact pill](docs/compact.png) | ![Song change](docs/peek.png) | ![Volume](docs/volume.png) |

![Opened card with synced lyrics](docs/lyrics.png)

## Features

- Works with any player that shows up in Windows' media controls
- [Choose which apps may appear](#choose-apps), with a switch for each one
- Visualizer driven by the actual sound output, coloured to match the cover
- Synced lyrics, seeking, and gliding text for long titles
- Scroll over the pill to change the volume
- [Sits on any monitor](#choose-a-monitor): drag it there or pick one from a map
- Hides in fullscreen apps and slides away after 30 seconds of pause, or after 2 seconds with **Hide right after pausing**

## Install

Needs 64-bit Windows 10 (version 2004 or newer) or Windows 11. Download [TunePill-Setup.exe](https://github.com/systemlukas/TunePill/releases/latest/download/TunePill-Setup.exe) and run it; it installs for the current user and needs no administrator rights. The installer is not code-signed, so Windows may warn about an unknown publisher.

## Use

| Action | Result |
|---|---|
| Click | Open or close the card |
| Click anywhere else | Close the card or the menu |
| Scroll | Volume |
| Drag | Move it, also to another monitor (snaps to the middle) |
| Right-click | Choose apps, monitor, settings and quit |
| Touch the top screen edge | Bring it back while paused |

### Choose apps

<img src="docs/apps.png" alt="App picker with a switch for each app" width="404">

Right-click the pill or the tray icon and pick **Choose apps…**. Every app that makes sound is listed, and each switch takes effect right away.

- **Music and video apps** are on by default. Turn off **Show new players automatically** if you would rather switch on each new one yourself.
- **Apps without song info**, such as games or chat apps, are off by default. Switched on, they show their name and icon while they make sound.
- **App missing?** Start it and play something. Apps you have switched on or off stay listed while they are closed.

### Choose a monitor

Drag the pill onto another monitor, or right-click it, open **Move to monitor** and click one on the map. TunePill remembers the monitor. While that one is disconnected, the pill waits on your main monitor.

## Privacy

- **Lyrics:** for every song, its title, artist, album and length are sent to [LRCLIB](https://lrclib.net). Turn off **Lyrics** in the right-click menu to stop this. TunePill makes no other network requests.
- **Sound:** the visualizer reads the sound your PC plays, never the microphone. Nothing is recorded or stored.
- **Apps:** the picker checks which apps have sound output. This stays on your PC; only the apps you switch on or off are saved.
- **Settings** are kept in `%AppData%\TunePill`.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer.

```powershell
dotnet run                                    # run it
dotnet run -- --snapshot snapshots            # render all states to PNG and check the media, audio and lyrics hooks
powershell -ExecutionPolicy Bypass -File installer\build.ps1   # build dist\TunePill-Setup.exe
```

The installer script downloads Inno Setup as a NuGet package into `obj`; nothing is installed system-wide.

| File | What it does |
|---|---|
| `IslandWindow.cs` | The pill: layout, animation, input |
| `Controls.cs` | Springs, buttons, bars, lyrics view, cover colours |
| `MediaService.cs` | Follows Windows' media sessions |
| `SoundApps.cs` | Finds the apps that make sound |
| `AppPicker.cs` | The window with a switch per app |
| `Displays.cs` | Finds the monitors and draws the map to pick one |
| `AudioSpectrum.cs` | Turns the sound output into five bars |
| `VolumeService.cs` | Main volume |
| `LyricsService.cs` | Finds and parses synced lyrics |
| `Native.cs` | Win32 calls, fullscreen detection |
| `App.cs` | Start-up, tray menu, settings, snapshots |

## Credits

[NAudio](https://github.com/naudio/NAudio) (MIT) for audio, [LRCLIB](https://lrclib.net) for lyrics, [Inno Setup](https://jrsoftware.org/isinfo.php) for the installer.

TunePill is inspired by the iPhone's Dynamic Island. It is not affiliated with or endorsed by Apple.

## License

[MIT](LICENSE)
