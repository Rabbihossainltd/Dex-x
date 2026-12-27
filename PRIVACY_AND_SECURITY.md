# Privacy, Security & Device Safety

## Official Android Security Model
- DEX-X uses official **Android USB debugging (ADB)** and requires the user to manually approve the RSA authorization prompt on the phone.
- DEX-X never bypasses authorization, never requests root, never unlocks bootloaders, never flashes firmware, and never modifies Android OS partitions.
- **Important security note:** USB debugging grants powerful control over a phone. Only authorize PCs you personally trust, and revoke authorizations in Android Developer Options if you stop using a PC.

## Local-Only Operation
- DEX-X collects **no telemetry, analytics, or crash uploads**.
- All settings, control profiles, screenshots, recordings, and logs remain strictly on your local PC under `%LOCALAPPDATA%\DEX-X\` (or your selected save directories).

## Capture & Clipboard Privacy
- Screen streaming and audio capture begin only when you explicitly click **Connect & Stream**.
- Clipboard synchronization is **opt-in and disabled by default**. DEX-X never reads or copies clipboard data automatically without your explicit setting.
- File transfers are strictly user-initiated, visible, and never silently overwrite existing files.

## Logs & Diagnostic Exports
- ADB private keys (`adbkey`) and Android authorization tokens are never stored in DEX-X settings or exported bundles.
- Exported support bundles (`DEX-X-diagnostics-*.zip`) **redact Android serial numbers and Windows user home paths by default**.
- Structured log files rotate automatically at 5 MiB (retaining up to 5 files).

## Command & Import Safety
- All external processes launch with `ProcessStartInfo.ArgumentList`; untrusted text is never concatenated into `cmd.exe` or PowerShell strings.
- Imported control profiles and settings files are strictly schema-validated; out-of-range values, oversized files, invalid package names, and non-binding executable strings are rejected.
- DEX-X never installs APKs automatically or executes shell commands embedded in imported profile JSON.
