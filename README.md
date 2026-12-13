# Mori Player for Windows

简体中文 · [English](README.en.md) · [macOS 版 Mori Player](https://github.com/w8y56f/mori-player)

基于 WPF 和 LibVLC 的本地视频、音频播放器。首版构建目标为 Windows 11 x64，Windows 11 ARM 也可通过 x64 仿真运行。

从 [GitHub Releases](https://github.com/w8y56f/mori-player-win/releases) 下载 `MoriPlayer-Windows-x64.zip`，完整解压后双击 `MoriPlayer.exe`。压缩包包含 .NET 桌面运行时和 VLC 内核。

| 操作 | 快捷键 |
| --- | --- |
| 打开文件 | Ctrl+O，也可将文件拖进窗口 |
| 播放／暂停 | 空格，也可单击画面 |
| 快退／快进 | ←／→，默认 5 秒 |
| 调整音量 | ↑／↓ |
| 调整倍速 | A／S |
| 最大化／还原 | 双击画面 |
| 进入／退出全屏 | F11，Esc 退出 |
| 设置 | 右键点击播放器，选择「设置」 |
| 新建播放窗口 | Ctrl+N，需先在通用设置中开启多窗口 |

控制栏支持播放历史、音频波形和字幕。波形可以查看音量变化并跳转到指定时间。播放器会尝试自动加载视频旁的同名字幕，也可通过菜单选择或直接拖入字幕文件。外挂 SRT 支持调整字号。

设置可调整语言、主题、播放历史与续播、初始音量和窗口行为。语言和主题默认跟随系统。

## 构建

在 Visual Studio 中打开 `MoriPlayer.csproj`，使用 .NET 桌面开发工作负载。

### 日常人工测试

在项目目录运行以下命令。更新前先退出正在运行的 Debug 播放器，构建完成后双击 `C:\DevFolder\mori-player-win-debug\MoriPlayer.exe`。每次构建复用同一个目录，无需重新打 ZIP。

```powershell
$debugPath = 'C:\DevFolder\mori-player-win-debug'
dotnet build .\MoriPlayer.csproj -c Debug --artifacts-path "$debugPath\.build" --output "$debugPath"
```

### 发布

Windows 安装包、签名清单和应用内更新的构建及发布步骤见 [Windows 应用内更新](packaging/README.md)。

```powershell
dotnet publish .\MoriPlayer.csproj -c Release --artifacts-path "$env:LOCALAPPDATA\MoriPlayerBuild"
```

发布目录为 `%LOCALAPPDATA%\MoriPlayerBuild\publish\MoriPlayer\release_win-x64`。制作 ZIP 时压缩整个发布目录，保留 `libvlc\win-x64` 及其插件目录。
