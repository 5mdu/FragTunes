# FragTunes

A now playing overlay for CS2. It shows the song, artist, album art and progress over your game, and takes its colors from the album cover.

![Cover style](docs/style-cover.png)

## Install

1. Download `FragTunes.exe` from the Releases page.
2. Run it. The settings open, and an icon appears in the system tray.
3. In CS2, set the display mode to **Fullscreen Windowed**. Regular fullscreen can hide overlays.

It needs Windows 10 (1809 or newer) or Windows 11, and nothing else. The app is not code signed, so Windows SmartScreen may warn you the first time.

## Styles

| Vinyl | Minimal | Ticker |
| --- | --- | --- |
| ![Vinyl](docs/style-vinyl.png) | ![Minimal](docs/style-minimal.png) | ![Ticker](docs/style-ticker.png) |

## Customize

![Settings](docs/settings.png)

- Nine positions, with adjustable distance from the edges
- Accent color matched to the album art, or any color you like
- Album colors, dark or no background
- Size, opacity, corner radius and any installed font
- Turn album art, progress, time, bars and animations on or off
- Show it all the time, or only for a few seconds when the song changes
- Start with Windows

Close the settings window and FragTunes keeps running in the tray. Double-click the icon to open the settings again. They are saved in `%APPDATA%\FragTunes\settings.json`.

## Which players work?

Any player that shows up in the Windows media controls (the panel next to the volume slider). It has been tested with Spotify. Browsers usually show up there too, and you can ignore them in the settings.

## Is it safe with anti-cheat?

FragTunes is a separate, click-through window. It does not inject into CS2, open its process or read its memory. It only asks Windows which app is active, so it knows when to show up.

That said, no overlay author can promise how VAC, FACEIT or any other anti-cheat will treat third-party software. Use it at your own risk.

## Build it yourself

Windows already includes the compiler, so there is nothing to install:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The result is `dist\FragTunes.exe`.

- `src` has the C# code
- `ui/styles` has one XAML file per overlay style
- `FragTunes.exe --render docs` redraws the images in this README

To publish a release, push a tag such as `v1.0.0`. GitHub Actions builds the app and attaches it.

## License

[MIT](LICENSE). FragTunes is not affiliated with Valve or Spotify.
