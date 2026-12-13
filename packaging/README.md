# Windows 应用内更新

Windows 安装版使用 Inno Setup 按用户安装。更新器通过 NetSparkle 的 Ed25519 验签器校验 appcast 和安装包。应用使用 WPF 更新窗口并管理检查间隔、跳过状态、下载取消和安装确认。在「安装并重启」后，安装程序等待播放器退出，验证目标安装与版本，再覆盖安装并启动新版。安装器出错时会保留 Inno Setup 日志，文件名为 `%TEMP%\Setup Log *`。

现有 ZIP 和 `mp.sa` 继续用于手动分发。旧用户退出 ZIP 版和托盘实例后，手动运行一次 `MoriPlayer-Windows-x64-<version>-Setup.exe`，以后使用开始菜单里的 Mori Player。播放器设置和播放历史继续读取 `%LOCALAPPDATA%\MoriPlayer`。若已有文件关联指向旧解压目录，在安装版的「设置 → 文件关联」重新登记所用扩展名。

## 本地构建和验收

安装 .NET SDK、Inno Setup 6.7 和 NetSparkle 签名工具。以下命令使用独立测试密钥和 URL。生产密钥只能放在受保护的签名环境。

```powershell
dotnet tool install --global NetSparkleUpdater.Tools.AppCastGenerator --version 2.9.0
netsparkle-generate-appcast --generate-keys --key-path $testKeys
$publicKey = (Get-Content -Raw (Join-Path $testKeys 'NetSparkle_Ed25519.pub')).Trim()
$url = 'http://127.0.0.1:18768'
./packaging/Build-Installer.ps1 -Output $output -Test -Version 0.9.1 -Feed "$url/appcast.xml" -PublicKey $publicKey
./packaging/Build-Installer.ps1 -Output $output -Test -Version 0.9.2 -Feed "$url/appcast.xml" -PublicKey $publicKey
./packaging/New-UpdateFeed.ps1 -Test -Installer $newSetup -DownloadUrl "$url/MoriPlayerUpdateTest-Windows-x64-0.9.2-Setup.exe" `
    -EnglishNotes $english -ChineseNotes $chinese -Output $feedDirectory -KeyDirectory $testKeys
Copy-Item -LiteralPath $newSetup -Destination $feedDirectory
python -m http.server 18768 --bind 127.0.0.1 --directory $feedDirectory
```

`$newSetup` 是第二次构建返回的安装包。`$english` 和 `$chinese` 分别是两份 UTF-8 纯文本说明。`-Iscc` 可指定编译器路径。测试安装版使用独立的安装路径、注册表标识和 `%LOCALAPPDATA%\MoriPlayerUpdateTest` 设置目录。先装较旧版本，再用「关于 → 立即检查」完成更新，并确认新进程版本及原设置。测试最低系统版本时用 `-MinimumWindows` 生成要求更高系统版本的已签名清单。测试安装包验签时，可用原签名提供一个长度相同、字节不同的下载文件。

## 正式发行

1. 在 GitHub 新建一次独立的 `windows-update-feed` Release，并将其设为非 Latest。该 Release 的资产必须允许替换。固定更新地址为 `https://github.com/w8y56f/mori-player-win/releases/download/windows-update-feed/appcast.xml`，版本对应的安装器放在正式版本 Release。
2. 把 `MoriPlayer.csproj` 的 `Version` 更新为用户明确指定且递增的版本。调用 `Build-Installer.ps1 -Output $output`，使用项目内置的正式更新地址和公钥。从同一构建返回目录下的 `publish` 生成 ZIP。如果使用 Authenticode，用发布证书签署 Setup 后再执行下一步。
3. 调用 `New-UpdateFeed.ps1`，传入最终的 Setup、其正式 GitHub 下载 URL、双语说明和输出目录。用 `-KeyDirectory` 指定受保护的 NetSparkle 密钥目录，或通过签名工具支持的 `SPARKLE_PUBLIC_KEY` 和 `SPARKLE_PRIVATE_KEY` 环境变量提供密钥。上传 Setup 及现有分发归档到该版本的 GitHub Release。
4. 执行 `Publish-UpdateFeed.ps1 -Version $version -Installer $setup -FeedDirectory $signedFeed`。脚本先验证本地签名并重新下载 GitHub 安装器比对 SHA-256，再上传 appcast 和独立签名，并轮询应用实际使用的公开地址。上传失败时可用同一组已签名文件单独重试。

常规 Debug 构建需要单独配置测试更新源和公钥。Release 构建使用项目内置的正式更新源和公钥。后续发行需要继续使用与项目公钥匹配的私钥。
