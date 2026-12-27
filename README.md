![FragTunes: your music and your crosshair, over any game](docs/banner.png)

<p align="center">
  <a href="../../releases/latest"><img src="https://img.shields.io/badge/Download-FragTunes.exe-FF5B4D?style=for-the-badge" alt="Download FragTunes.exe"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-141925?style=for-the-badge" alt="Windows 10 and 11">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-141925?style=for-the-badge" alt="MIT license"></a>
</p>

FragTunes shows the song you are playing on top of CS2 and other games, in the colors of the album cover. It also has a crosshair maker with the crosshairs of 64 pro players.

One small file, no installer, no account.

## Install

1. Download `FragTunes.exe` from the [latest release](../../releases/latest).
2. Run it. The settings open, and an icon appears in the system tray.
3. In your game, set the display mode to **Fullscreen Windowed**. Regular fullscreen can hide overlays.

It needs Windows 10 (1809 or newer) or Windows 11. The app is not code signed, so Windows SmartScreen may warn you the first time.

## Six styles

| Cover | Wave | Vinyl |
| :---: | :---: | :---: |
| ![Cover](docs/style-cover.png) | ![Wave](docs/style-wave.png) | ![Vinyl](docs/style-vinyl.png) |
| **Minimal** | **Ticker** | **Poster** |
| ![Minimal](docs/style-minimal.png) | ![Ticker](docs/style-ticker.png) | ![Poster](docs/style-poster.png) |

### Liquid glass

| Cover | Wave | Vinyl |
| :---: | :---: | :---: |
| ![Cover in glass](docs/style-cover-glass.png) | ![Wave in glass](docs/style-wave-glass.png) | ![Vinyl in glass](docs/style-vinyl-glass.png) |

Pick **Liquid glass** as the overlay background and the game shows through, with light bending along the edges. It works with every style that has a panel. The game behind it is not blurred, because that would cost fps. There is also a glass theme for the menu, where Windows 11 blurs your desktop behind it.

The bars show the real bass, mids and highs of your music player, not the sound of the game.

## Make it yours

![Settings](docs/settings.png)

Every change shows up right away on the overlay and is saved by itself.

| Color | Behavior |
| :---: | :---: |
| ![Color page](docs/settings-color.png) | ![Behavior page](docs/settings-behavior.png) |
| Nine app themes, or one that matches the album. The overlay has its own accent and background. | Show it the whole time or only when the song changes, in all games, only in CS2, or everywhere. |

| Position | Tray menu |
| :---: | :---: |
| ![Position page](docs/settings-position.png) | <img src="docs/tray-menu.png" width="300" alt="Tray menu"> |
| Pick one of nine spots, or unlock the overlay and drag it. Set its size and how round it is. | Skip, pause and switch styles without opening the settings. |

Close the settings window and FragTunes keeps running in the tray. Double-click its icon to open the settings again. They are kept in `%APPDATA%\FragTunes\settings.json`.

Not sure what you like? **Surprise me** on the Style page makes up a random look, and **Go back** returns to yours.

### Shortcuts

Turn on **Keyboard shortcuts** under **Behavior** to control FragTunes from inside a game.

| Keys | What it does |
| --- | --- |
| Ctrl + Alt + F9 | Show or hide the overlay |
| Ctrl + Alt + F10 | Previous song |
| Ctrl + Alt + F11 | Pause or play |
| Ctrl + Alt + F12 | Next song |

## Crosshairs

![Crosshair page](docs/settings-crosshair.png)

Start from the crosshair of one of 64 pro players, change the shape, size, gap and color, or use your own picture. The pro settings were taken from [prosettings.net](https://prosettings.net/) in December 2026 and may have changed since. FragTunes is not affiliated with the players or the site.

Crosshairs are drawn in whole pixels and fitted to the height of your screen, the way CS2 does it. Many pros stretch a 4:3 picture over a wide screen, which makes everything wider. Turn on **Stretched** to see their crosshair like that.

**Playing CS2?** Pick a pro and press the copy button to get the game's own crosshair code, then paste it under **Share or Import** in the CS2 crosshair settings. CS2 draws the crosshair itself, so it costs no fps. Your own crosses, T shapes and dots are copied as console commands instead.

For other games, turn on **Show crosshair in games**. Some games and leagues do not allow crosshair overlays, so check the rules first.

## Which games?

FragTunes treats an app as a game if Windows has recognized it as one, or if it fills the whole screen without a title bar. Browsers, video players and similar apps are left out. If a game is missed, add its app name under **Behavior**.

## Performance

Any window on top of a game can lower its fps, because Windows may have to combine the two pictures for every frame. This matters most at stretched resolutions. If you notice drops, try these:

- Set **When to show** to **On song change**. The overlay then pops up briefly and its window is gone the rest of the time.
- Leave the crosshair overlay off.
- The bars listen only while they are visible.
- The overlay is drawn without the GPU, at below normal priority and in Windows efficiency mode.
- **Light** motion moves the bars less often and keeps the record still.

## Which players work?

Any player that shows up in the Windows media controls (the panel next to the volume slider). It has been tested with Spotify. Browsers usually show up there too, and you can ignore them in the settings.

## Is it safe with anti-cheat?

FragTunes is a separate, click-through window. It does not inject into games, open their process or read their memory. It only asks Windows which app is active and how big its window is, so it knows when to show up. For the bars, Windows hands it the sound of the music player alone. That sound is never stored or sent anywhere, and the microphone is not used.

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
