# Mori Player for Windows

基于 WPF 和 LibVLC 的本地视频、音频播放器。首版构建目标为 Windows 11 x64，Windows 11 ARM 也可通过 x64 仿真运行。

解压便携包后双击 `MoriPlayer.exe`。压缩包包含 .NET 桌面运行时和 VLC 内核。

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

设置可调整语言、主题、续播、初始音量和窗口行为。语言和主题默认跟随系统。外挂字幕后续实现。

## 构建

在 Visual Studio 中打开 `MoriPlayer.csproj`，使用 .NET 桌面开发工作负载。

### 日常人工测试

在项目目录运行以下命令。更新前先退出正在运行的 Debug 播放器，构建完成后双击 `C:\DevFolder\mori-player-win-debug\MoriPlayer.exe`。每次构建复用同一个目录，无需重新打 ZIP。

```powershell
$debugPath = 'C:\DevFolder\mori-player-win-debug'
dotnet build .\MoriPlayer.csproj -c Debug --artifacts-path "$debugPath\.build" --output "$debugPath"
```

### 发布

```powershell
dotnet publish .\MoriPlayer.csproj -c Release --artifacts-path "$env:LOCALAPPDATA\MoriPlayerBuild"
```

发布目录为 `%LOCALAPPDATA%\MoriPlayerBuild\publish\MoriPlayer\release_win-x64`。制作 ZIP 时压缩整个发布目录，保留 `libvlc\win-x64` 及其插件目录。
