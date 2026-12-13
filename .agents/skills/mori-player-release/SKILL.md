---
name: mori-player-release
description: Package the Mori Player Windows x64 build and publish it to GitHub Releases. Use for requests to create the Windows release archives or publish a version of this repository to GitHub Releases.
---

# Mori Player Windows 发布

需要发行支持应用内更新的安装版时，按 [Windows 应用内更新](../../../packaging/README.md) 构建并签署 Setup，同时上传本技能规定的两个分发归档。正式版本 Release 上传完成后单独发布并验证签名清单。`windows-update-feed` 是独立的清单 Release，正式版本继续标为 Latest。

只要求打包时，生成并验证两个本地产物。收到明确的 GitHub Release 发布请求后，按以下顺序执行完整流程。

## 1. 确认发布源码已推送

- 从仓库根目录检查 `git status --short --branch`、当前分支、上游和远程地址。刷新实际发布远程的 refs，确认当前分支的 `HEAD` 与对应远程分支指向同一个提交。检查范围包括未跟踪文件、暂存和未暂存的改动。
- 有未提交改动、未推送提交或尚未建立上游时，先向用户列出待处理内容，并询问是否提交并推送，或是否仅推送已有提交。等到明确答复后再做对应操作。远程分支领先或分叉时，先和用户确认要发布的提交以及如何同步。
- 再次检查工作区干净且远程分支与本地 `HEAD` 一致，记录完整提交 SHA。用 `MoriPlayer.csproj` 中的 `Version` 作为 tag 的完整名称，例如 `0.9.0`。用户指定另一版本时，先解决项目版本与请求版本的差异，再重新检查提交和推送状态。

- 确定版本和提交 SHA 后，在打包前检查实际发布仓库中是否已有同名 GitHub Release（包括草稿和预发布），以及远程 tag 指向哪个提交。查询出错时先查明原因，再判断是否存在冲突。
- 已有同名 Release，或同名远程 tag 指向不同提交时，先暂停发布。向用户说明已有 Release 的链接和状态（如适用）、远程 tag 指向的提交及待发布提交，再询问是覆盖现有 Release、改用新版本，还是取消发布。只有 tag 冲突时，说明覆盖需要移动远程 tag。等用户明确选择后再执行。若用户已明确授权当前冲突的具体处理方式，按授权继续。

## 2. 构建并验证产物

- 按仓库 `README.md` 的方式运行 `dotnet publish .\MoriPlayer.csproj -c Release --artifacts-path <独立构建目录>`，使用 Windows x64 自包含的发布输出。将 ZIP 命名为 `MoriPlayer-Widows-x64-<版本号>.zip`，版本号取自 `MoriPlayer.csproj` 的 `Version`，例如 `MoriPlayer-Widows-x64-0.9.0.zip`。在 ZIP 内先创建 `MoriPlayer-Windows-x64/` 顶层目录，再把发布目录中的所有内容放入该目录。解压 ZIP 后应只看到这个文件夹。确保其中包含 `MoriPlayer.exe` 和完整的 `libvlc\win-x64` 插件目录。
- 用 7-Zip 创建真正的 7z 格式归档，唯一的归档成员是上一步的 ZIP。将产物从 `mp.7z` 重命名为 `mp.sa`。在 PowerShell 中从 ZIP 所在目录运行，密码参数使用单引号保护星号。

  ```powershell
  $zipName = "MoriPlayer-Widows-x64-$version.zip"
  & $sevenZip a -t7z '-pAbc*123' -mhe=on mp.7z $zipName
  if ($LASTEXITCODE -ne 0) { throw "7-Zip archive creation failed" }
  Rename-Item -LiteralPath mp.7z -NewName mp.sa
  & $sevenZip t -t7z '-pAbc*123' mp.sa
  if ($LASTEXITCODE -ne 0) { throw "7-Zip archive verification failed" }
  ```

- `$sevenZip` 指向已安装的 `7z.exe`，`$version` 为项目版本号。每次在独立的暂存目录生成归档。核对 `mp.sa` 只包含该 ZIP，并验证解出的内层 ZIP 与独立 ZIP 的 SHA-256 一致。使用固定密码是本项目的分发约定。

## 3. 先建 tag，再发布 Release

- 在修改远程 tag 或 Release 前复查远端状态。发现变化时，按第 1 节处理冲突。远程 tag 已指向待发布提交时复用该 tag。用户确认覆盖现有 Release 后，更新该 Release 并替换同名附件。若覆盖还需要移动远程 tag 或删除并重建 Release，先说明影响并获得针对该操作的明确授权。改用新版本时从第 1 节重新检查。
- 仅在远程尚无该 tag 时，在确认的提交上创建版本 tag 并推送到 GitHub。验证 GitHub 上的 tag 对应已打包的提交，若 Release 尚不存在，再使用 `gh release create <版本号> --verify-tag --latest`，上传 `MoriPlayer-Widows-x64-<版本号>.zip` 和 `mp.sa`。使用用户提供的发布说明，或根据已推送的提交生成准确的说明。
- 每次发布都明确将 Release label 设为 **Latest**。替换已有 Release 的附件后，运行 `gh release edit <版本号> --draft=false --prerelease=false --latest`。
- 发版说明先写完整的「简体中文」部分，再写完整的「English」部分。使用分开的标题和段落，不能在同一条目或句子中混排中英文。两种语言各自描述版本内容，并分别加入对应链接：
  - 中文：下载 macOS 版请访问 [Mori Player for macOS](https://github.com/w8y56f/mori-player)。下载 Windows 版请访问 [Windows Releases](https://github.com/w8y56f/mori-player-win/releases)。
  - English: For macOS downloads, visit [Mori Player for macOS](https://github.com/w8y56f/mori-player). For Windows downloads, visit [Windows Releases](https://github.com/w8y56f/mori-player-win/releases).
- 确认 GitHub Release 已关联正确的 tag，且页面列出两个上传的附件。使用 `gh api repos/<所有者>/<仓库>/releases/latest --jq .tag_name` 验证该版本已标为 Latest。回报 Release 链接。如果发布失败，检查远端是否已经创建了 tag 或草稿，依照实际状态继续，避免重复创建。
