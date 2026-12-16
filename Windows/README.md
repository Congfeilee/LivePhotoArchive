# LivePhotoArchive 0.6.1 · Windows 11 x64

[下载发行版](https://github.com/Congfeilee/LivePhotoArchive/releases) · [完整使用教程](https://github.com/Congfeilee/LivePhotoArchive#readme) · [测试记录](VALIDATION.md)

## 开始使用

- 便携版请先完整解压。自包含版自带 .NET 10，net48 版依赖系统的 .NET Framework 4.8 或 4.8.1。不同版本放在不同目录。
- 精简安装版需要 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。缺少时按提示从微软下载安装，再点「重新检测」。[HEIF](https://apps.microsoft.com/detail/9pmmsr1cgpwg?hl=zh-CN) 和 [HEVC](https://apps.microsoft.com/detail/9nmzlz57r3t7?hl=zh-CN) 支持取决于系统解码器，HEVC 扩展可能收费。
- 双击 `LivePhotoArchive.exe`。选择「归档为 .livepa」或「还原原片」，依次选择源文件夹、输出位置，核对路径后点「开始归档」或「开始还原」。源和输出目录必须独立。还原可选平铺或相机目录 `DCIM\100CANON`。
- 默认只扫描当前层。隔空投送每组一个目录时，选共同父目录，勾选「包含一级子文件夹」并点「重新扫描」。仅在同一目录内配对。搜索只影响显示，处理时会复制扫描范围内的其他普通文件。只写入 `.livepa` 归档。
- 拖入文件或按 `Ctrl+O` 单独查看。鼠标悬停在画面上点播放，视频循环。空格原位暂停或继续，点停止回到照片。报告保存在 `%LOCALAPPDATA%\LivePhotoArchive\Reports`。

## 读取第三方 LIVP

拖入 `.livp` 或按 `Ctrl+O` 查看；用「选择源文件夹」批量扫描，标记为「LIVP」表示通过 Windows 元数据验证。每包需要根目录恰好一张 JPEG/HEIC/HEIF 和一段 MOV/MP4，支持 STORE、DEFLATE。预览成功不等于配对通过。

- 「归档为 .livepa」使用外层文件主名，原片不转码，清单保留包内原名。不会改写或生成 `.livp`。
- 「还原原片」可直接拆包，不需先生成封面。平铺时自动整理重复后缀，相机模式使用相同编号的 `IMG_####.JPG` 和 `IMG_####.MOV` 等文件。
- 无法确认的包或无法生成封面的原包会原样保留，相机模式保存在所选目录的 `Preserved`。若扫描后源包发生变化，请重新扫描。请保留独立备份。

## 资源管理器集成

安装器默认勾选注册，便携版从主窗口底部「资源管理器集成…」启用。仅为当前用户的 `.livepa` 和 `.livp` 注册缩略图、预览窗格和打开方式，保留已有默认应用。重新打开资源管理器，在列表中看蓝圈，大图标中看带蓝圈的封面，按 `Alt+P` 查看静态预览。双击需要自行设置默认打开方式。已有第三方 LIVP 处理程序时保留对应注册项并提示。若注册失败，从主窗口重试并查看提示。

不要移动已注册的程序目录。更新时从新版启用集成即可切换路径。卸载时，在当前版本再次点击「资源管理器集成…」并确认移除，关闭相关窗口，再删除程序目录。此操作不会清空系统缩略图缓存。精简安装器不创建系统卸载项。

## 限制与构建

归档不重新编码。Windows 通过元数据检查实况配对，不能调用 PhotoKit。视频样本限制单边 8192 像素、总计 1700 万像素，支持常见直角旋转。查看或扫描时会创建临时视频或用于验证的原片副本（位于 `%TEMP%\LivePA-*`），正常结束后清理。意外终止时可能残留。资源管理器仅提取封面，桥接 DLL 将请求转给独立的 Shell 进程。

在 `Windows` 目录使用 .NET 10 SDK 和 x64 MSVC 开发者 PowerShell。也可将 `-Msvc` 换为 `-Tcc <x64 tcc.exe 路径>`。

```powershell
./publish.ps1 -Msvc -Output ./artifacts/net10
./publish.ps1 -Msvc -Framework48 -Output ./artifacts/net48
./publish.ps1 -Msvc -Lite -Output ./artifacts/lite
./Setup/run.ps1 -Output ./artifacts/lite
```

发行时仅分发 `lite` 中的 `LivePhotoArchive-0.6.1-Lite-Setup-x64.exe`，不要分发测试目录。另两个目录可分别完整压缩。应用测试需交互式 Windows 桌面和独立测试素材，扩展测试还需 FFmpeg。

```powershell
./Tests/run.ps1 -Fixtures <fixtures目录> -Extended
dotnet build LivePhotoArchive.slnx -c Release -p:Framework48=true
./Tests/bin/Release/net48/Tests.exe <fixtures目录> <扩展媒体目录>
./ShellTests/bin/Release/net48/ShellTests.exe <fixtures目录>/synthetic.livepa
```

LIVP 专项测试需要交接包的 `valid`、`keep` 和 `expected-sha256.txt`，可另传一个真实样本路径。测试在临时目录操作副本，不向 GitHub 发送任何样本。

```powershell
./Tests/bin/Release/net48/Tests.exe --livp-test <交接包解压目录> [可选样本.livp]
dotnet build LivePhotoArchive.slnx -c Release
dotnet ./Tests/bin/Release/net10.0-windows/Tests.dll --livp-test <交接包解压目录> [可选样本.livp]
```
