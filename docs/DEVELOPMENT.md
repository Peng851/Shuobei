# 开发指南

[返回中文首页](../README.md) · [English](#english)

## 从干净目录构建

在 Windows x64 上打开 PowerShell，进入仓库根目录。需要 .NET Framework 4.8 和系统自带的 Framework C# 编译器。源码采用 C# 5 语法。

```powershell
.\build.ps1
```

也可以使用本地依赖包。脚本会核对包和 DLL 的 SHA-256。

```powershell
.\build.ps1 -NAudioPackage C:\Downloads\naudio.1.10.0.nupkg
```

## 从按键到文字

| 环节 | 实现 |
| --- | --- |
| 快捷键、会话与目标输入框 | [Desktop.cs](../源码/Desktop.cs) · [Program.cs](../源码/Program.cs) |
| 麦克风、音频流与媒体暂停 | [Speech.cs](../源码/Speech.cs) · [MediaPause.cs](../源码/MediaPause.cs) |
| 识别、文字整理和结构校验 | [Cloud.cs](../源码/Cloud.cs) · [GlmDictation.cs](../源码/GlmDictation.cs) |
| 历史、词典和输入框改词 | [LibraryView.cs](../源码/LibraryView.cs) · [LibraryData.cs](../源码/LibraryData.cs) · [CorrectionCoach.cs](../源码/CorrectionCoach.cs) |

## 本地验证

构建后运行以下命令。协议测试需要 Python 3.10+ 和 `aiohttp`，仅连接回环地址上的模拟服务，不使用真实 Key。建议使用单独的 Python 虚拟环境。

```powershell
.\源码\验证\运行验证.ps1 -Daily
python -m pip install aiohttp
.\源码\验证\运行验证.ps1
```

以下测试适合在空闲的交互式桌面上逐项运行。将参数传给同一个验证脚本。

| 参数 | 覆盖范围 |
| --- | --- |
| `-Library` | 通过示例数据检查菜单、保留期限、历史搜索、词典和云端设置，并渲染截图 |
| `-Microphones` | 模拟设备断开、重连和默认输入变化 |
| `-Appearance` | 测试浮标在不同缩放比例下的绘制 |
| `-Hotkey` | 模拟丢失监听和按键释放，约 20 秒，期间请勿按右 Alt |
| `-LibraryFlow` | 在独立编辑框验证取消、回填、复制卡和重试，会使用焦点和剪贴板，需要 Windows 语音包 |

运行 `-Library` 生成的示例截图位于 `%TEMP%\shuobei-verification\library`。更新文档时分别将 `recording.png`、`history.png`、`options.png` 对应到 `docs/dictation.png`、`docs/history.png`、`docs/preferences.png`。请勿提交真实桌面截图。

项目内置动效素材。可选的 [make_icon.py](../make_icon.py) 使用 Python 标准库生成程序图标。[render.cjs](../源码/动效/render.cjs) 的文件头列出了重新渲染动效所需的开发依赖。正常构建无需 Node.js 或浏览器。

## English

[Back to the English README](../README.en.md)

Build on Windows x64 with .NET Framework 4.8 and the system C# compiler. Keep changes compatible with C# 5. Run `.\build.ps1` from the repository root or pass `-NAudioPackage` with a local NAudio 1.10.0 package. The script verifies package and DLL hashes.

Start with [Program.cs](../源码/Program.cs) for session transitions and [Desktop.cs](../源码/Desktop.cs) for keyboard and text insertion. [Cloud.cs](../源码/Cloud.cs) handles requests. [GlmDictation.cs](../源码/GlmDictation.cs) plans and validates editing output. The library view and data model live in [LibraryView.cs](../源码/LibraryView.cs) and [LibraryData.cs](../源码/LibraryData.cs).

After building, run the three commands in [本地验证](#本地验证). The protocol suite needs Python 3.10+ and `aiohttp`. It uses a loopback fixture and dummy keys. Run desktop tests separately in an idle session. Use `-Library` for menus and example screenshots, `-Microphones` for device changes, `-Appearance` for scaling and `-Hotkey` for listener recovery. Avoid Right Alt during the 20-second recovery test. The `-LibraryFlow` integration test uses focus, the clipboard and a Windows speech voice.

Use the generated sample screens under `%TEMP%\shuobei-verification\library` for documentation. Keep real recordings, keys, local profiles and private text out of the repository. Building uses the bundled artwork directly. Only regenerating the animation sprites requires the tools listed in [render.cjs](../源码/动效/render.cjs).
