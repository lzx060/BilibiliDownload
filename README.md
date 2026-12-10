# Bilidown Plus

Bilidown Plus 是橘枳开发的第三方 Windows 桌面工具。输入 B 站 UP 主的 UID，即可浏览其视频和图文动态，预览内容，并把选中的作品归档到本地。多分 P 视频可以逐 P 预览和勾选。

## 快速开始

1. 在本仓库的 Releases 页面选择 Windows x64 压缩包。V2.14 对应 `BilidownPlus-V2.14-win-x64.zip`。
2. 完整解压到同一文件夹，双击 `BilidownPlusV2.exe`，首次启动时阅读使用声明。请保留包内的 FFmpeg 和 DLL 文件。登录和预览功能需要 Microsoft Edge WebView2 Runtime。
3. 输入 UP 主的**数字 UID**，点击「获取作品」，选择保存目录。需要账号权益的内容，请通过「登录 B 站」登录自己的账号。可用规格和下载权限取决于账号权益及平台返回结果。
4. 在作品列表中勾选要保存的作品，点击「下载选中」。也可以先筛选「仅视频」或「仅图文」，再点击「下载全部」。
5. 在「下载队列」查看进度。选中失败任务可查看和复制完整错误，也可以单独重试勾选的失败项。

## 预览与下载设置

| 操作 | 用法 |
| --- | --- |
| 预览分 P | 点击视频，再点击右侧的分 P 标题即可切换播放器。展开规格摘要可查看该 P 的画质、编码、音质和字幕信息。 |
| 选择分 P | 默认全选。复选框决定下载范围，点击标题只切换预览。即使使用「下载全部」，也会遵循各视频的分 P 勾选结果。 |
| 调整媒体规格 | 在「下载设置」选择画质上限、AVC / AV1 / HEVC 编码及音质。音质选项包括自动、64k、132k、192k、杜比全景声及 Hi-Res 无损。 |
| 选择导出内容 | 可组合导出含音频的视频、无音频的视频、独立音频、JPG 封面和 SRT 字幕。字幕取自平台提供的字幕轨。 |
| 排序和命名 | 点击「发布时间」表头切换正序或倒序。在「下载设置 → 命名规则」中可用作品标题、UP 主昵称、发布日期、分 P 标题等变量组合文件名。 |

## 文件保存在哪里？

视频按「UP 主 / 视频 / 视频标题」归档，同一作品的视频、字幕、封面放在一起。图文动态保存在该 UP 主的「图文」目录。假设命名规则设为 `%title%`，一个单 P 视频的目录如下：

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

多分 P 视频共用作品文件夹，文件名通过分 P 标识区分。作品目录由你选择，登录会话、下载队列和本机设置另存于 `%LOCALAPPDATA%\BilidownPlus`。反馈问题时请勿上传账号会话文件或 Cookie。

## 从源码编译

项目使用 C#、Windows Forms 和 .NET Framework。以下命令在 Windows PowerShell 中运行，工作目录应包含 `Main.cs`、其余 C# 源文件以及两个 WebView2 托管 DLL。

```powershell
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = @(
    '/r:Microsoft.Web.WebView2.Core.dll'
    '/r:Microsoft.Web.WebView2.WinForms.dll'
    '/r:System.Net.Http.dll'
    '/r:System.Web.Extensions.dll'
)
& $csc /nologo /codepage:65001 /platform:x64 /target:winexe /win32icon:BilidownPlus.ico /out:BilidownPlusV2.exe @refs *.cs
```

运行时将 `ffmpeg.exe`、`WebView2Loader.dll` 和上述两个 WebView2 DLL 放在生成的 EXE 旁。FFmpeg 用于音视频合并、导出和校验。

## 使用声明与反馈

Bilidown Plus 免费提供，**仅限学习交流，禁止以任何付费方式分发本软件**。软件将所选内容保存在本地，不提供资源上传或在线分享服务。视频、音频、字幕、封面及图文作品的权利归各自权利人所有。请仅保存有权下载的内容，并遵守平台规则及权利人的授权范围。完整声明可在主界面顶部的「使用声明」中查看。

橘枳通过本 GitHub 项目和本人 B 站账号发布更新。如遇问题，欢迎在 Issues 中附上软件版本、操作步骤和队列中的错误信息。随包 FFmpeg 的许可文本见 [FFmpeg-GPL-3.0.txt](FFmpeg-GPL-3.0.txt)。
