中文 | [English](README.en.md)

# LivePhotoArchive · 实况照片归档

把 iPhone 导出的照片和 MOV 无损打包成一个 `.livepa`，双击就能看照片、播放动态。需要导回 iPhone 时，可以取回原来的两份文件。归档、还原和预览都在本机完成。

[**下载 0.6.1 · macOS 和 Windows**](https://github.com/Congfeilee/LivePhotoArchive/releases/tag/v0.6.1) · [格式规范 v1](FORMAT.md) · [GPL-3.0-only](LICENSE)

## 选哪个安装包

点击下表中的文件名直接下载，或在对应系统的发行页展开 **Assets**。`Source code` 是源码，不能直接运行。校验下载文件时，Windows 请用 `SHA256SUMS-Windows.txt`，Mac 请用 `SHA256SUMS.txt`。

| 系统与需求 | 下载文件 | 运行环境 |
| --- | --- | --- |
| Windows 11 x64，想安装并自动启用预览 | [`LivePhotoArchive-0.6.1-Lite-Setup-x64.exe`](https://github.com/Congfeilee/LivePhotoArchive/releases/download/v0.6.1/LivePhotoArchive-0.6.1-Lite-Setup-x64.exe) | 安装器会检测 .NET 10 桌面运行时 |
| Windows 11 x64，不想单独安装运行时 | [`LivePhotoArchive-0.6.1-Windows-x64.zip`](https://github.com/Congfeilee/LivePhotoArchive/releases/download/v0.6.1/LivePhotoArchive-0.6.1-Windows-x64.zip) | 自带 .NET 10，体积较大 |
| Windows 11 x64，想用系统已有的 .NET Framework | [`LivePhotoArchive-0.6.1-Windows-net48-x64.zip`](https://github.com/Congfeilee/LivePhotoArchive/releases/download/v0.6.1/LivePhotoArchive-0.6.1-Windows-net48-x64.zip) | .NET Framework 4.8 或 4.8.1，无需 .NET 10 |
| Mac，Apple 芯片，macOS 14 或更新版本 | [`LivePhotoArchive-0.6.1-macOS-arm64.dmg`](https://github.com/Congfeilee/LivePhotoArchive/releases/download/v0.6.1/LivePhotoArchive-0.6.1-macOS-arm64.dmg) | 无需安装 Xcode，不提供 Intel 版 |

**升级前请注意**　项目只写入 `.livepa`。旧后缀 `.lpa`、`.livephotoarchive` 不再作为归档打开或还原，建议先用旧版取回原片。两个平台从 0.6.1 起均可读取部分第三方 `.livp`，不生成 LIVP。请保留原始备份。

## Windows 安装与资源管理器预览

### 精简安装版

1. 运行下载的 EXE。此版本没有发布者签名，请确认来源和文件校验值。安装器本身使用 Windows 11 自带的 .NET Framework。
2. 如果缺少运行时，同意提示后浏览器会打开 [微软 .NET 10 下载页](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。找到 **.NET 桌面运行时 10.0 → Windows → x64**。装好后回到安装窗口点「重新检测」。只装基础运行时不能运行桌面程序，无需下载 SDK。
3. [HEIF 图像扩展](https://apps.microsoft.com/detail/9pmmsr1cgpwg?hl=zh-CN) 影响 HEIC 原片读取和封面生成，[HEVC 视频扩展](https://apps.microsoft.com/detail/9nmzlz57r3t7?hl=zh-CN) 影响部分 MOV 的播放。两者可跳过，HEVC 可能收费。已有其他解码器时可以先试用。三个 Windows 版本都依赖系统媒体解码能力。
4. 保留默认勾选的「注册 LivePA / LIVP 缩略图、预览窗格和打开方式」，点击「安装」。安装器会在写入程序后为当前用户注册预览，保留已有默认应用。安装完成点「打开安装目录」，双击 `LivePhotoArchive.exe`。

### 便携版或手动启用预览

1. 将 ZIP **全部解压**到固定位置。打开其中的 `LivePhotoArchive.exe`，保留同目录的 DLL 和配置文件。不同版本请分别解压。
2. 在主窗口底部点「资源管理器集成…」，确认启用。安装时跳过注册或注册失败，也可以在这里重试。如果提示已有其他程序占用，请先检查原有配置。
3. 重新打开存档所在的文件夹。**列表或小图标**使用蓝色实况圈，**大图标或超大图标**显示照片封面，右下角带透明蓝圈。标记只画在缩略图上，原片和存档内容不变。
4. 按 **Alt+P** 打开预览窗格，单击 `.livepa` 或 `.livp` 查看静态封面。需要播放时，用「打开方式」选择 `LivePhotoArchive.exe`。若希望双击直接进入查看器，可自行设为默认应用。打开后先显示静态照片。

如果只看到图标，在资源管理器的「… → 选项 → 查看」里取消「始终显示图标，从不显示缩略图」，勾选「在预览窗格中显示预览处理程序」。旧缩略图可能仍在缓存，可用新生成的归档检查。系统可能限制来自互联网的文件预览，请先核实文件来源。

**更新和卸载**　先关闭旧版，再从新版启用集成。多个版本共用一组注册信息，只有一个版本负责预览。移走或删除程序前，在当前已启用的版本中再次点击「资源管理器集成…」并确认移除，关闭相关窗口，然后删除程序目录。精简版默认安装在 `%LOCALAPPDATA%\Programs\LivePhotoArchive Lite 0.6.1`，不会创建系统卸载项。请勿删除存放原片的目录。

## macOS 安装与访达预览

1. 打开 DMG，将 `LivePhotoArchive.app` 拖到「应用程序」。更新时先退出旧版，再确认替换。推出磁盘镜像，从「应用程序」打开一次新版。
2. 发行包采用本地临时签名，尚无 Developer ID 签名和 Apple 公证。首次打开若仅提示「无法验证开发者」或「Apple 无法检查其是否包含恶意软件」，先取消，再核对发行页和 DMG 的 SHA-256。若明确提示文件已损坏或含有恶意软件，直接看第 4 步。
3. **仅在确认下载来源可信后**，打开苹果菜单 →「系统设置」→「隐私与安全性」，向下滚到「安全性」，找到刚刚被阻止的 LivePhotoArchive，点「仍要打开」。按提示输入密码或用触控 ID 验证，在再次出现的警告里点「打开」或「仍要打开」。不同系统版本的文字略有区别。若没有该按钮，先重新尝试打开一次 App，再回到此页。
4. 如果系统明确报告恶意软件或文件损坏，请停止安装，重新核实来源。无需关闭系统安全保护。参见 [Apple 官方说明](https://support.apple.com/zh-cn/102445)。

**识别当前副本**　从「应用程序」启动后，右键点按程序坞图标，选择「选项」→「在程序坞中保留」。如在搜索中看到多个版本，可按住 ⌘ 查看路径。旧版建议只保留 DMG 或 ZIP，避免多个解压的 App 同时提供扩展。

**从 Mac 0.5.1 起**　安装到「应用程序」后，首次启动新版会刷新 `.livepa` 文件关联。点右下角版本菜单 →「检查访达预览…」，可以重新登记当前应用，查看路径和两个扩展的登记状态。登记成功后，用一个 `.livepa` 文件验证。`.lpa` 等旧后缀没有预览是预期行为。

**访达缩略图和快速查看**　两个扩展随 App 一起复制，macOS 在识别应用时发现它们，无需另外安装插件。若系统要求批准，需由用户确认。选中 `.livepa`，按空格打开「快速查看」，移到照片上点播放。若没有缩略图，按 `⌘J` 勾选「显示图标预览」。若仍无预览，在「系统设置」搜索「扩展」或「快速查看」，检查 LivePhotoArchive 的预览和缩略图扩展是否启用。退出旧版、推出旧镜像，重新打开「应用程序」里的新版再试。

## 读取第三方 LIVP（macOS 和 Windows 0.6.1 起）

本项目独立实现了部分 `.livp` 文件的读取功能。LIVP 仅用于说明文件兼容性，不代表与相关软件或服务提供方存在合作、授权或认证关系。

- **查看**：用「打开方式」选择 LivePhotoArchive，也可以拖入应用，或按 Windows `Ctrl+O`、Mac `⌘O`。Windows 从旧版升级时，请用新版安装器注册预览，或在新版中启用「资源管理器集成…」。如已有其他软件的 LIVP 处理程序，新版会保留相应注册项并提示。已安装的两个访达扩展也支持 `.livp` 的缩略图与空格预览。如果系统为该后缀选择了其他类型，访达预览可能由其他应用提供。
- **转换**：选择包含 `.livp` 的文件夹。标记为「LIVP」的项目可以直接「归档为 .livepa」，沿用外层文件名，原始图片和视频不转码。转换不保留 ZIP 注释等容器信息，不生成新的 `.livp`。
- **还原**：也可以跳过转换，直接「还原原片」，选平铺或相机目录。相机模式生成同编号的照片和视频，例如 `IMG_0001.JPG`、`IMG_0001.MOV`。平铺时会去掉成对的重复图片后缀，例如 `IMG_0001.JPG.jpeg` 和 `IMG_0001.JPG.mov` 还原为 `IMG_0001.jpeg` 和 `IMG_0001.mov`。直接还原不需要先生成图片封面。
- **查看不等于验证成功**：支持的容器结构为根目录一张 JPEG/HEIC/HEIF 和一个 MOV/MP4。两端都检查 Apple 关联标识。Mac 还用 PhotoKit 验证；Windows 检查视频轨道和实况定帧元数据，不能替代 PhotoKit，也不保证 iPhone 能导入或编辑主要照片。缺件、额外文件、校验失败或不支持的变体会提示并原样复制，相机模式下放在所选位置的 `Preserved`。如果扫描后源包发生变化，该项会停止，请重新扫描。Windows 缺少 HEIF 解码器导致无法生成封面时会保留原包，可尝试直接还原。详见[兼容边界](FORMAT.md#livp-读取兼容)。

## 归档照片和 MOV

1. 从 iPhone「照片」导出未修改的原片，或隔空投送时选择「所有照片数据」。每组照片和 MOV 放在同一个文件夹中，文件名可以不同。
2. 选「归档为 .livepa」，点「选择源文件夹」或拖入目录。默认只扫描该目录。如果隔空投送生成了多个一组一文件夹的目录，选共同的上级目录，勾选「包含一级子文件夹」。Windows 点「重新扫描」，Mac 自动刷新。更深的目录不会读取，各目录独立配对。
3. 检查左侧扫描结果，选中项目可在右侧查看照片、配对说明和输出预览。只有关联标识唯一匹配且通过检查的组合才会归档。Mac 还会用 PhotoKit 验证。缺件、重复标识或无法确认的文件分开保留。
4. 点「选择输出位置」，核对两行路径，再点「开始归档」。建议选专用空目录，源和输出不能相同或互相包含。完成后从底栏打开输出文件夹或查看操作记录。

**搜索只筛选列表，开始按钮会处理扫描范围内的所有文件。** 每组实况照片生成一个 `.livepa`，普通照片、视频、AAE、XMP 和其他文件会一并复制，跳过已知系统辅助文件。程序不删除源文件，遇到重名会避让。请避免把包含无关资料的整个桌面作为输入。

## 播放、暂停和停止

用 LivePhotoArchive 双击打开 `.livepa` 或 `.livp`，或在主窗口选中一组实况照片。也可以把文件拖入窗口，或按 Windows `Ctrl+O`、Mac `⌘O`。Mac 独立看图时按 `⌘N` 回到归档工具。

- 鼠标移到画面上，下方浮现 **▶**。点一下循环播放，移出画面后按钮隐藏。
- 播放时按 **空格** 停在当前帧，再按一次从原处继续。
- 播放或暂停时点击 **■** 停止，回到静态照片。下次播放从头开始。

访达「快速查看」可能用空格关闭预览。要使用原位暂停，请在应用的独立查看窗口操作。看到封面不代表两份原片已通过完整性校验。

## 还原原片和导回 iPhone

1. 切到「还原原片」，选择包含 `.livepa` 或 `.livp` 的源文件夹。确认扫描结果后选择输出布局。
2. **平铺原始文件**会把每组照片和视频以相同基名写入目标目录，保留各自扩展名。**相机目录 DCIM/100CANON** 适合 U 盘，可选盘根目录、`DCIM` 或 `100CANON`，程序会识别层级并跳过已有编号。例如 `IMG_0001.HEIC` 和 `IMG_0001.MOV`，其他非媒体文件放在 `Preserved/`。
3. 点「选择输出位置」→「开始还原」。核对报告和文件后再安全推出 U 盘。连接 iPhone，在「照片」里查看导入选项。iPhone 无法直接导入 `.livepa`。

先用少量样本确认导入、动态播放和更换主要照片。实际效果受原片、介质、转接器和系统影响。Windows 上的配对检查不能保证 Apple「照片」认可。还原不重建相册、编辑历史、原目录结构或访达标签，附属文件请随完整输出目录保存。

## 格式、隐私和更新

- `.livepa` 使用本项目的[开放容器格式](FORMAT.md)，采用 ZIP STORE，不重新编码原片。v1 单包小于 4 GiB，不支持 ZIP64、加密或分卷。应急时可用 ZIP 工具从**副本**的 `originals/` 取出文件。CRC32 和 SHA-256 用于检查内容完整性，不能证明来源可信。
- 无需账户或上传照片。存档保留原有 EXIF 和可能存在的地点信息。操作记录含文件名、路径和处理结果，反馈前请脱敏。Windows 保存在 `%LOCALAPPDATA%\LivePhotoArchive\Reports`，Mac 保存在 `~/Library/Application Support/LivePhotoArchive/Reports/`。
- Mac 打开归档工具时默认每天检查 GitHub Releases，独立看图和快速查看不会触发自动检查。可在右下角版本菜单关闭或手动检查。Windows 请从发行页下载新版。
- 自 Mac 0.6.0 起，从「应用程序」启动后可在应用内安装有签名更新清单的新版本。默认仅自动检查正式版；可另行开启「自动下载正式版并在退出时安装」，或选择手动检查预发布版。扫描、归档和还原期间不会因更新提前重启。从 0.5.1 或更早版本升级需手动安装一次。
- 更新清单和 DMG 由 Sparkle 校验 Ed25519 签名，不能替代 Apple 的 Developer ID 签名或公证。没有更新清单的版本只能去发布页手动安装。

## 源码和测试

- macOS 在 Apple 芯片 Mac 上安装完整 Xcode。直接打开 Xcode 工程前先运行 `./scripts/sparkle.sh`，下载并校验固定版本的 Sparkle；命令行构建脚本会自动完成这一步。运行 `./scripts/test.sh` 生成合成素材并验证往返、损坏包、扫描和更新检查。`./scripts/build.sh` 使用支持仓库工程格式的 Xcode 构建。发行工作流使用 `scripts/package-macos.sh` 和 XcodeGen，兼容较早的 Xcode。打包时需在 Python 虚拟环境安装 `dmgbuild==1.6.5`。脚本会校验 DMG 的访达布局、扩展声明和签名，自动清理临时构建。GPL 许可随应用保存在 `Contents/Resources/LICENSE.txt`。
- Windows 见[构建说明](Windows/README.md)和[测试记录](Windows/VALIDATION.md)。自动测试不涵盖所有系统、设备或 iPhone 导入。

源码采用 [GNU GPL v3.0 only](LICENSE)。欢迎根据格式规范独立实现兼容的读写工具。复用本仓库代码时请遵守许可证。


### 发布 macOS 应用内更新（维护者）

1. 主应用和两个扩展同步递增版本号与构建号（原生工程及 `scripts/macos.yml`）。Sparkle 按构建号判断新旧。
2. 在本机或 CI 生成最终 DMG，在持有项目签名密钥的 Mac 上执行 `./scripts/sign-macos-update.sh 路径/LivePhotoArchive-X.Y.Z-macOS-arm64.dmg`。脚本从本机钥匙串读取该 App 专用签名身份，校验应用公钥、镜像及版本，为 DMG 和清单签名；不要将私钥提交到仓库。
3. 将同一目录的原始 DMG、`macOS-arm64.xml` 和 `SHA256SUMS.txt` 一起上传至 `vX.Y.Z` 的 GitHub Release。先检查草稿再发布。不要在签名后重打包或改写 XML。单独上传 DMG 不会启用应用内安装。
