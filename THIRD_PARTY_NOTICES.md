# 第三方说明

## NAudio 1.10.0

Copyright © Mark Heath 2020. Mark Heath & Contributors.

构建脚本从 [NuGet](https://www.nuget.org/packages/NAudio/1.10.0) 获取包中的 lib/net35/NAudio.dll。该版本采用 [Microsoft Public License](https://github.com/naudio/NAudio/blob/v1.10.0/license.txt)，仓库附带[许可全文](源码/NAudio-1.10.0-LICENSE.txt)。源码包不附带 DLL。分发包含 DLL 的程序时请一并附上该许可及署名。

## Libraries.dev

[voice-glow 0.5.0](https://www.npmjs.com/package/voice-glow/v/0.5.0) 与 [thinking-orbs 0.3.2](https://www.npmjs.com/package/thinking-orbs/v/0.3.2) 的版权归 Jakub Antalik 所有（Copyright (c) 2026 Jakub Antalik）。两者按 MIT 许可使用。项目用这两个组件在构建前分别绘制、裁切并拼接录音光带和整理动画，图片与[许可全文](源码/动效/Libraries.dev-LICENSE.txt)随程序一同嵌入。复制卡片的渐变描边使用 WPF 原生画刷实现。运行程序时不加载网页组件。

## 运行环境与服务

Windows、.NET Framework、系统字体、系统语音及桌面接口由操作系统提供。程序按需调用本机语音合成进行连接测试，仓库不分发系统语音、字体、个人录音或模型权重。阿里云百炼、OpenAI、DeepSeek、智谱 AI、硅基流动、Groq、OpenRouter 和自定义网关分别适用相应服务条款。文中提及的第三方产品名称仅用于标识接口及兼容场景。

## 项目素材

图标由 make_icon.py 根据五笔波形生成。浮标以 GDI+ 绘制，界面由 WPF 与 WinForms 构建。提示音目录仅包含两段由本项目合成的木琴音。文档截图使用自动化验证的虚构数据。Python aiohttp 是可选协议测试依赖，仓库不分发该库。
