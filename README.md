# TunePill

A small now-playing pill for the top of your Windows screen. It shows the cover, a live visualizer and playback buttons. Click it and it springs open into a full card with lyrics.

| Compact | Song change | Volume |
|---|---|---|
| ![Compact pill](docs/compact.png) | ![Song change](docs/peek.png) | ![Volume](docs/volume.png) |

![Opened card with synced lyrics](docs/lyrics.png)

## Features

- Works with any player that shows up in Windows' media controls
- Visualizer driven by the actual sound output, coloured to match the cover
- Synced lyrics, seeking, and gliding text for long titles
- Scroll over the pill to change the volume
- Follows every player, or only the one you pick under **Show music from** in the right-click menu
- Hides in fullscreen apps and slides away after 30 seconds of pause (2 seconds if you picked one player)

## Install

Needs 64-bit Windows 10 (version 2004 or newer) or Windows 11. Download [TunePill-Setup.exe](https://github.com/systemlukas/TunePill/releases/latest/download/TunePill-Setup.exe) and run it; it installs for the current user and needs no administrator rights. The installer is not code-signed, so Windows may warn about an unknown publisher.

## Use

| Action | Result |
|---|---|
| Click | Open or close the card |
| Scroll | Volume |
| Drag sideways | Move it (snaps to the middle) |
| Right-click | Settings and quit |
| Touch the top screen edge | Bring it back while paused |

## Privacy

- **Lyrics:** for every song, its title, artist, album and length are sent to [LRCLIB](https://lrclib.net). Turn off **Lyrics** in the right-click menu to stop this. TunePill makes no other network requests.
- **Sound:** the visualizer reads the sound your PC plays, never the microphone. Nothing is recorded or stored.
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
