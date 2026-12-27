# Third-Party Notices

DEX-X uses or integrates with the following third-party software. Review each upstream license before redistributing binaries.

## Bundled / Referenced NuGet Dependencies

| Package | Version | License | Purpose |
| --- | --- | --- | --- |
| `NAudio` | `2.2.1` | MIT | Windows `WaveOutEvent` audio playback sink in `DexX.App`. |
| `Microsoft.NET.Test.Sdk` | `17.11.1` | MIT | Test runner host (test projects only). |
| `xunit` | `2.9.2` | Apache-2.0 | Automated unit & integration test framework (test projects only). |
| `xunit.runner.visualstudio` | `2.8.2` | Apache-2.0 | VSTest adapter for xUnit (test projects only). |

## External Runtime Tools (Downloaded Separately by User / `fetch-runtime-tools.ps1`)

DEX-X does **not** commit or statically link these binaries into `DexX.App.exe`. Users supply or fetch them separately:

| Tool | Pinned / Target | License | Upstream |
| --- | --- | --- | --- |
| Android SDK Platform-Tools (`adb.exe`) | Latest official Google release | Apache-2.0 / Android SDK License Terms | https://developer.android.com/tools/releases/platform-tools |
| `scrcpy-server` | `v3.1` | Apache-2.0 | https://github.com/Genymobile/scrcpy |
| FFmpeg (`ffmpeg.exe`) | Release essentials | LGPL v2.1+ / GPL v2+ (depends on build flags; gyan.dev essentials is GPL v3) | https://ffmpeg.org/ / https://www.gyan.dev/ffmpeg/builds/ |

## Build & Installer Tooling

| Tool | Version | License |
| --- | --- | --- |
| .NET 8 SDK / WPF Runtime | `8.0.x` | MIT |
| WiX Toolset SDK | `4.0.5` | MS-RL |
