# Working on Stutter Pro / 开发指南

## Build / 编译

Use a 64-bit Windows 10 or 11 desktop with Windows PowerShell and the .NET Framework 4.x compiler. The build script invokes `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` and compiles the bundled decoders locally. Open PowerShell in the repository root and run:

在 64 位 Windows 10 或 11 桌面环境中，从源码根目录打开 PowerShell，运行以下命令。脚本使用系统的 .NET Framework 编译器，音频解码源码随仓库提供。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
& '.\dist\Stutter Pro 2.0.exe'
```

The build also creates `dist\EngineTest.exe`. Use the verification runner below to exercise it in an isolated desktop with disposable project data.

## Follow an edit / 追踪一次编辑

| Start here | What to follow / 审查入口 |
|---|---|
| [Program.cs](src/Program.cs), [MainForm.Logic.cs](src/MainForm.Logic.cs) | Application entry, editor state and recomputation after an edit / 启动、编辑状态与重算 |
| [SheetModel.cs](src/SheetModel.cs), [SvEngine.cs](src/SvEngine.cs) | Pattern data and SV calculations / 图案数据和速度计算 |
| [MapRules.cs](src/MapRules.cs), [SvBatchGenerator.cs](src/SvBatchGenerator.cs) | How patterns are mapped or repeated across intervals / 图案映射和批量生成 |
| [SvCompositeEngine.cs](src/SvCompositeEngine.cs), [SvFinalCompositeRuntime.cs](src/SvFinalCompositeRuntime.cs) | How layers are folded into the final speed timeline / 图层合成为最终速度序列 |
| [BeatmapPreview.cs](src/BeatmapPreview.cs), [BeatmapAudio.cs](src/BeatmapAudio.cs) | Beatmap rendering and audio playback / 谱面预览和音频播放 |
| [OsuBeatmapExport.cs](src/OsuBeatmapExport.cs), [OsuPackage.cs](src/OsuPackage.cs) | Writing a difficulty and packaging an .osz / 输出难度和谱面包 |
| [Language.cs](src/Language.cs), [MainForm.Language.cs](src/MainForm.Language.cs) | UI strings and language switching / 界面翻译和切换 |

## Verify a change / 验证改动

From the repository root, choose a command based on the change. The runner rebuilds both binaries, opens and closes the real application, and records per-section results under `verification/runs/`. Use an interactive Windows desktop. The tests involving the clipboard create a separate window station.

在源码根目录按需执行。每次验证都会重新编译，隔离启动并关闭实际主窗。结果写在本次运行目录的 `summary.json`，可按段号找到日志。

```powershell
# Basic smoke test / 基础冒烟
powershell -NoProfile -ExecutionPolicy Bypass -File .\verification\Run.ps1
# Mapping plus the smoke tests / 映射和基础回归
powershell -NoProfile -ExecutionPolicy Bypass -File .\verification\Run.ps1 -Area mapping
# All sections that run with redistributable fixtures / 运行公开夹具支持的全部常规段
powershell -NoProfile -ExecutionPolicy Bypass -File .\verification\Run.ps1 -Mode Community
```

Use the [section catalog](verification/catalog.csv) to find a behavior and its test ID. Tests live in [verification/cases](verification/cases). Community mode uses a generated 4K chart and three regression projects. Sections 57, 58, 61 and 99 also use specific third-party songs and beatmaps. Those assets stay with the maintainer suite. Community mode lists the excluded sections and runs the others. Full release checks also include dedicated hardware and DPI runs.

公开测试使用合成的 4K 谱面和三份回归项目。57、58、61、99 段还需要指定的第三方歌曲和谱面，源码保留供审查，公开模式会列出这些段号。维护者的完整发行验收另含设备和 DPI 专项。

For a bug report, include the release or commit, Windows version, steps to reproduce, and expected and actual behavior. For a code change, fork the repository, run the affected tests and open a pull request with the test IDs and results.

反馈问题时请附版本、Windows 版本、复现步骤和预期／实际结果。提交修改时，在自己的 fork 中运行相关测试，再通过 Pull Request 附上改动说明、段号和结果。
