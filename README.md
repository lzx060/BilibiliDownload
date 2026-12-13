# Bilibili Down V1.00

Bilibili Down（原 Bilidown Plus）是橘枳开发的 Windows x64 桌面归档工具。输入 UP 主的 UID 可以批量整理视频和图文动态，也可以粘贴 BV 号或作品链接，只保存指定作品。多分 P 视频支持逐 P 预览和勾选。

[查看发布版本](https://github.com/lzx060/BilibiliDownload/releases) · [反馈问题](https://github.com/lzx060/BilibiliDownload/issues)

## 下载与启动

在发布页查找 **Bilibili-Down-V1.00-win-x64.zip**。如果页面仅显示 Bilidown Plus V2.14，说明 V1.00 便携包尚未在此发布。GitHub 自动生成的 `Source code` 压缩包供开发者查看源码。

1. 将便携包完整解压到同一个文件夹，保留随包的 `ffmpeg.exe` 和 DLL 文件。
2. 双击 **`Bilibili Down.exe`**，首次启动时阅读使用声明。登录和预览需要 Microsoft Edge WebView2 Runtime。
3. 选择保存目录。需要账号权益时，点击「登录 B 站」并使用自己的账号。可用画质、音轨、字幕及下载权限以平台返回结果为准。

## 按需保存作品

| 想做什么 | 操作 |
| --- | --- |
| 保存单个作品 | 在「UID / 链接」输入 BV 号、视频完整链接或动态完整链接，点击「获取作品」，确认作品后点击「下载选中」。 |
| 批量保存 | 输入 UP 主的数字 UID，点击「获取作品」。按作品类型、关键词、日期和归档状态筛选，勾选后下载，或点击「下载全部」保存筛选结果。 |
| 只下载部分分 P | 选中视频，在右侧点击分 P 标题切换预览，展开规格摘要查看可用选项。分 P 默认全选，取消勾选即可排除。即使点击「下载全部」，也只下载勾选的分 P。 |
| 补齐本地归档 | 填写数字 UID，选择原保存目录，点击「下载新增」。扫描完成后，软件会把当前列表中新增或需要补全的作品加入队列。 |
| 查看多个 UP 主的更新 | 在「收藏与历史」中收藏常看的 UP 主，点击「检查全部收藏更新」。 |

## 下载与归档设置

- **视频与音频**　可设置画质上限，选择 AVC、AV1 或 HEVC 编码。音质支持自动、64k、132k、192k、杜比全景声和 Hi-Res 无损。
- **导出内容**　按需组合含音频的视频、无音频的视频、独立音频、封面和字幕。平台提供字幕轨时，可在「归档设置」中选择 SRT、TXT、Markdown 或 JSON 格式。
- **文件和目录命名**　「命名规则」控制文件名，「归档设置」控制视频文件夹、图文文件夹和分 P 子目录。例如，`%pd:YYYYMMDD% - %title%` 可将发布日期放在标题前。

默认情况下，多分 P 视频共用一个作品文件夹。将文件名设为 `%title%`，并选择视频、SRT 字幕和 JPG 封面后，单 P 视频的归档示例如下。

```text
保存目录/
└── 示例 UP 主/
    ├── 视频/
    │   └── 周末复盘/
    │       ├── 周末复盘.mp4
    │       ├── 周末复盘.srt
    │       └── 周末复盘.jpg
    └── 图文/
```

## 管理下载与排查问题

- 在「下载队列」中查看传输速度和预计剩余时间，暂停或继续单个任务或全部任务。选中失败任务可查看完整错误，勾选后可以单独重试。
- 在「下载历史」中双击记录可打开对应的归档文件夹。
- 反馈问题时，请附上版本号、复现步骤和错误信息。可使用「导出脱敏日志」收集诊断信息。登录会话、队列和设置保存在 `%LOCALAPPDATA%\BilidownPlus`，请勿公开该目录或 Cookie。

## 从源码编译

项目使用 C#、Windows Forms 和 .NET Framework。请使用与目标版本匹配的源码。将下方命令引用的两个 WebView2 托管 DLL 放入含有 `Main.cs` 和 `BilidownPlus.ico` 的源码目录，在该目录中打开 PowerShell 并运行以下命令。

```powershell
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = @(
    '/r:Microsoft.Web.WebView2.Core.dll'
    '/r:Microsoft.Web.WebView2.WinForms.dll'
    '/r:System.Net.Http.dll'
    '/r:System.Web.Extensions.dll'
)
& $csc /nologo /codepage:65001 /platform:x64 /target:winexe /win32icon:BilidownPlus.ico '/out:Bilibili Down.exe' @refs *.cs
```

运行时将 `ffmpeg.exe`、`WebView2Loader.dll` 和上述两个 WebView2 DLL 放在生成的 EXE 旁。FFmpeg 用于音视频合并、导出和校验。

## 使用声明

Bilibili Down 免费提供，**仅限学习交流，禁止以任何付费方式分发本软件**。软件将所选内容保存在本地，不提供资源上传或在线分享服务。视频、音频、字幕、封面及图文作品的权利归各自权利人所有。请仅保存有权下载的内容，并遵守平台规则及权利人的授权范围。

橘枳通过本 GitHub 项目和本人 B 站账号发布更新。完整声明可在软件的「使用声明」中查看。随包 FFmpeg 的许可文本见 [FFmpeg-GPL-3.0.txt](FFmpeg-GPL-3.0.txt)。
