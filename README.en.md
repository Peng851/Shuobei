<p align="center"><a href="README.md">简体中文</a> · <strong>English</strong></p>

<p align="center"><img src="docs/mark.svg" width="72" height="72" alt="Shuobei"></p>

<h1 align="center">Shuobei · 说呗</h1>
<p align="center"><strong>Dictate in Mandarin. Get an editable Chinese draft in the Windows app you're using.</strong></p>
<p align="center">
  <a href="#examples">Examples</a>　·　<a href="#quick-start">Quick start</a>　·　<a href="#data-and-privacy">Data and privacy</a>　·　<a href="docs/DEVELOPMENT.md#english">Development</a>
</p>

<p align="center"><img src="docs/dictation.png" width="840" alt="Shuobei recording screen with elapsed time, input level, cancel and finish buttons, and three example transcripts"></p>

Press <kbd>Right Alt</kbd> once to start and again to finish. **The focused field at the second press is the destination.** Start speaking while reading a document, switch to a chat, click the message field and finish there. Shuobei leaves the draft for you to review and send.

## Examples

Pause, change your mind or list several tasks aloud. These examples illustrate how the editor handles each case.

| Spoken Mandarin | Edited draft |
| :--- | :--- |
| 周四下午两点，等一下，周五下午两点去看场地，你能一起去吗 | 周五下午两点去看场地，你能一起去吗？ |
| 出门前有两件事，第一点把样机充好电，第二点，记得带转接头 | 出门前有两件事<br>1. 把样机充好电<br>2. 记得带转接头 |
| 取票的地方在楼下，就是一楼服务台旁边 | 取票的地方在一楼服务台旁边 |

Results vary with audio quality, context and model choice. Check names, dates and amounts before sending.

## Quick start

You'll need Windows 10 22H2 or Windows 11 **x64**, .NET Framework 4.8, a microphone and an API key with access to speech recognition and text generation. The interface is in Simplified Chinese. Speech recognition and editing both use metered cloud APIs.

**1. Build from source.** Download and extract this repository, then run these commands in PowerShell from the project root.

```powershell
.\build.ps1
.\说呗.exe
```

The build script downloads NAudio from NuGet and verifies its checksum. Keep `NAudio.dll` next to `说呗.exe` if you move the app.

**2. Choose a provider.** Open the cloud icon (云端设置), select a service and paste your API key. Search the presets under 整理模型 or type a model ID. Choose 测试连接 to send a short sample synthesized by Windows. Choose 保存设置 to save.

| Service | Audio upload | Default editor |
| :--- | :--- | :--- |
| Alibaba Cloud Model Studio (Beijing) | Live | `glm-5.2-fast-preview` |
| OpenAI | Live by default | `gpt-5.4-mini` |
| DeepSeek | After recording | `deepseek-flash` |
| Zhipu AI | After recording | `glm-4.7-flash` |
| SiliconFlow | After recording | `deepseek-ai/DeepSeek-V4-Flash` |
| Groq | After recording | `openai/gpt-oss-20b` |
| OpenRouter | After recording | `openai/gpt-5.4-mini` |

One provider handles both stages. Keys and models are stored separately for each provider. Presets are suggestions. Check your account for access. For 自定义 · OpenAI 兼容, supply an HTTPS base URL and both model IDs. The gateway must accept the same key for `/audio/transcriptions` and `/chat/completions`.

**3. Try it in Notepad.** Press <kbd>Right Alt</kbd>, say “周末一起去看展吗”, then press it again. Sessions last up to five minutes. Press <kbd>Esc</kbd> to cancel while recording. Closing the window leaves the shortcut active in the system tray.

## Everyday use

- **Rewrite a selection.** In a supported editor, select a passage and say “改写选区，语气客气一点” to replace it with a more polite version.
- **Keep names consistent.** Add terms under 词典 or import a single-column CSV. In supported text fields, correct a word in the inserted draft and click 记住 on the suggestion. The editor considers these terms in context.
- **Recover a draft.** If insertion is uncertain, check the field before copying the draft. Search history to find the original transcript or retry a failed edit. Optional audio storage enables playback.
- **Pause music.** Shuobei tries to pause players that support Windows media controls and resume them after recording.

<details>
<summary>View history and dark mode</summary>

![History with fictional transcripts](docs/history.png)

![Dark preferences screen with example settings that may differ from the defaults](docs/preferences.png)

</details>

## Data and privacy

| Scope | Behavior |
| :--- | :--- |
| Cloud | Audio goes to the selected service as shown above. Editing requests can include the transcript, application name and category, glossary and writing preferences. Selection edits also send the selected text. Cancelling cannot retract data already sent. |
| Device | Windows protects keys, settings, dictionary, history and optional audio under the current user account. New profiles live in `%LOCALAPPDATA%\Shuobei`. Other processes running as the same user may have access. |
| Retention | By default, the last 50 text entries are kept. Choose a retention period or disable history. Saving audio, learning per-app preferences and starting at sign-in are off by default. |
| Text field | Insertion may temporarily use the clipboard. To detect corrections, the app can observe the inserted range locally for up to 45 seconds. Optional per-app learning stores preference counts. |

Keep real keys, dictation, recordings and personal glossaries out of commits, screenshots and public issues. Use fictional examples when reporting a problem.

## Development and license

Built with C#, WPF and WinForms. See the [development guide](docs/DEVELOPMENT.md#english) for the code layout, local fixtures and regression tests.

Original code is available under the [MIT License](LICENSE). See the [third-party notices](THIRD_PARTY_NOTICES.md) for dependencies, artwork and services.
