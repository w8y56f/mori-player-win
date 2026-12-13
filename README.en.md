# Mori Player for Windows

[简体中文](README.md) · English · [Mori Player for macOS](https://github.com/w8y56f/mori-player)

Mori Player is a local video and audio player built with WPF and LibVLC. The portable build targets Windows 11 x64. Windows 11 on ARM can run it through x64 emulation.

Download `MoriPlayer-Windows-x64.zip` from [GitHub Releases](https://github.com/w8y56f/mori-player-win/releases), extract the full archive, and run `MoriPlayer.exe`. The package includes the .NET desktop runtime and VLC engine.

The playback controls include variable speed, playback history, and a seekable audio waveform. The player can discover subtitle files with the same name as the video in the same folder. You can also select a subtitle file from the menu or drag it onto the video. External SRT subtitles support adjustable text size.

| Action | Shortcut |
| --- | --- |
| Open a file | Ctrl+O, or drag it into the player |
| Play or pause | Space, or click the video |
| Seek backward or forward | Left or Right arrow, five seconds by default |
| Adjust volume | Up or Down arrow |
| Adjust playback speed | A or S |
| Toggle fullscreen | F11. Press Esc to exit. |
| Open settings | Right-click the player and select Settings |

## Build

See [Windows update packaging](packaging/README.md) for installer builds, update signing, and feed publication.

Use Visual Studio with the .NET desktop development workload, or publish from PowerShell with the .NET SDK.

```powershell
dotnet publish .\MoriPlayer.csproj -c Release --artifacts-path "$env:LOCALAPPDATA\MoriPlayerBuild"
```
