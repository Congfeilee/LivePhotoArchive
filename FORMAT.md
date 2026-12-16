# LivePhotoArchive 格式草案 v1

唯一扩展名 `.livepa`（忽略大小写），Uniform Type Identifier 为 `cn.local.livephotoarchive.document`，MIME 为 `application/x-live-photo-archive`。这是项目自定容器，未声明为 Apple 或行业标准。

## ZIP 结构

标准单卷 ZIP，UTF-8 文件名，压缩方法 0（STORE）。每组一个包，原始资源字节完整保留。

```text
manifest.json
originals/photo.HEIC
originals/video.MOV
preview/poster.jpg
```

实际原片扩展名可不同。清单采用 UTF-8 JSON，实例结构如下。

```json
{
  "contentIdentifier" : "01234567-89AB-4CDE-8012-3456789ABCDE",
  "format" : "LivePhotoArchive",
  "posterEntry" : "preview/poster.jpg",
  "resources" : [
    {
      "byteCount" : 1872,
      "entry" : "originals/photo.HEIC",
      "originalName" : "TEST_001.HEIC",
      "originalRelativePath" : "sub/TEST_001.HEIC",
      "role" : "photo",
      "sha256" : "6da47f404f4ab049e217e51f0daeeabec9b9d6542daaf42b2deff63ee6200d2b"
    },
    {
      "byteCount" : 9999,
      "entry" : "originals/video.MOV",
      "originalName" : "clip.MOV",
      "originalRelativePath" : "clip.MOV",
      "role" : "video",
      "sha256" : "b1bfe90567e1812c615bd0e17c921915c93707d233d505af21ed0ad2c062e0fe"
    }
  ],
  "version" : 1
}
```

示例来自程序合成的测试素材。清单恰好两份原始资源，role 分别为 `photo` 和 `video`。`originalRelativePath` 只作来源记录，解包器不将它用作写入路径。

## 校验与兼容性

- 读取器验证 central directory、本地资源头、文件名、大小和 CRC32。
- 原始资源使用 SHA-256 再校验。
- 拒绝绝对路径、`..`、空路径片段、反斜线、冒号、NUL 和大小写不敏感的重名 entry。
- 拒绝加密、分卷、ZIP64 和非 STORE 压缩。
- manifest 最多读取 1 MiB，封面最多读取 16 MiB，central directory 最多读取 16 MiB。
- 本版本拒绝未登记 entry，避免反向操作时无提示丢弃未来版本数据。
- 创建完成后完整解包校验，通过后才在操作报告中记为成功。还原时再验证资源内容标识和 PhotoKit 资源可加载性。
- CRC 和 SHA 用于损坏检查，清单没有数字签名，不能证明文件来源可信。

JPEG 封面最长边 2048 像素，预览质量 0.9。生成封面时应用 ImageIO 方向变换。播放端读取原始 MOV，由系统解码并处理其变换矩阵。

## 后续 Windows 实现建议

Windows 客户端可以使用标准 ZIP 和 JSON 库解析相同结构，先呈现 `preview/poster.jpg`，播放原始 MOV。HEIC 原始文件保留供还原，封面可避免静态预览必须依赖 HEIC 解码器。MOV 内视频可能是 H.264、HEVC 或其他系统支持编码，应在 Windows 实现时单独验证解码能力。当前 Mac 版本没有为 Windows 制作转码副本。

## LIVP 读取兼容

从 0.6.1 起，macOS 和 Windows 均提供独立的第三方 `.livp` 读取器，不改变 LivePA v1。不能通过改后缀互转。以下为本项目实现范围，并非统一的 LIVP 标准。

- 仅识别单卷经典 ZIP，根目录恰好两个普通资源，文件名采用 UTF-8，按最后一段扩展名识别 JPEG/JPG/HEIC/HEIF 和 MOV/MP4，不依赖文件名匹配或排列顺序。支持 STORE 和原始 DEFLATE 流；不接受加密、数据描述符或 ZIP64。解压上限为照片 64 MiB、视频 512 MiB。
- 参考 [2livp 的 ZIP 注释生成实现](https://github.com/LetMeFly666/2livp/blob/9f7eb0d9380cb7428ca953403aada2ff7fa55662/livp_maker.py#L154-L184)，部分样本在 ZIP 注释中用十六进制表示类型、偏移、长度及结尾的 `1000LIVP`。允许没有注释，不使用注释里的偏移寻址。按 ZIP 中央目录和本地头读取，限制解压长度并验证 CRC32。缩略图只取照片。
- 原件关联独立验证：检查照片和视频的 Apple 内容标识，macOS 再用 [PHLivePhoto](https://developer.apple.com/documentation/photos/phlivephoto) 加载。Windows 验证 MakerNote 17、QuickTime 关联标识、视频轨道与 still-image-time 标记，不调用 PhotoKit。预览本身不证明可导回。通过验证才可直接还原或重新封装为带清单、SHA-256 和封面的 `.livepa`。清单记录包内原名，不保存临时解包路径。平铺导出时对 `IMG_0001.JPG.jpeg` 和 `IMG_0001.JPG.mov` 使用共同主名 `IMG_0001`。相机模式将 JPEG 用 `.JPG` 后缀写出。
- 包含额外资源或无法确认配对时，保留整个源包，不自动猜测配对或补写标识。即使转换成功，保留的也是两份媒体的原始字节，不是整个 LIVP 文件的字节。

## 版本与互操作

LivePA v1 的原生读写只使用 `.livepa`。识别时必须验证清单和实际资源。同后缀的其他格式应保留为普通文件。`.livephoto`、`.livp` 不属于本格式。

写入时请使用可回填的流，在本地文件头中填入最终 CRC32 和两项大小。不要依赖 data descriptor。无需额外创建目录条目。完整文件必须小于 4 GiB。资源顺序不限，以 `role` 为准。

欢迎任何个人和企业独立实现兼容的读写器，无需向本项目付费。使用项目源码时适用 [GPL-3.0-only](LICENSE)。
