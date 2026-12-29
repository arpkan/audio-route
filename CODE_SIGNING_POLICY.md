# Code Signing Policy — AudioRoute

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## 1. Scope & Signed Artifacts

This policy applies to **AudioRoute**, an open-source Windows 11 audio routing and per-app volume desktop utility (part of the [SnapDeck](https://github.com/arpkan/snap-deck) suite).

- **Signed binaries:** Official tagged release builds (`v*.*.*`) produced automatically by public GitHub Actions CI workflows from this repository (`AudioRoute-win-arm64.exe`, `AudioRoute-win-x64.exe`, `AudioRoute.Module-win-arm64.dll`, `AudioRoute.Module-win-x64.dll`).
- **Not signed:** Local developer builds, pull-request preview builds, untagged commits, or third-party binaries not built from this repository's source tree.
- **Certificate publisher:** Signed binaries display **SignPath Foundation** as the digital signature publisher.

## 2. Team Roles & Release Approval

This project is maintained by a solo developer. Multi-Factor Authentication (MFA) is enforced on both GitHub and SignPath accounts.

| Role | Member | Responsibility |
|---|---|---|
| **Author / Committer** | `@arpkan` | Writes and commits open-source code to the public repository. |
| **Reviewer** | `@arpkan` | Reviews all changes and external pull requests before merging to `main`. |
| **Approver** | `@arpkan` | Verifies the tagged GitHub Actions build artifact and manually approves each signing request in SignPath before publication. |

## 3. Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **100% offline & local:** AudioRoute makes no network connections and collects zero telemetry, analytics, or personal data.
- **Local storage:** Settings are stored portably beside the executable in `audioroute-settings.json` and can be removed completely by deleting the file or application folder.

## 4. License & Clean Removal

- Licensed under the [MIT License](LICENSE).
- **Installation & Removal:** Standalone portable executable with no installer or background service. To uninstall cleanly, turn off *Start with Windows* in Settings (if enabled), quit the app from the tray, and delete `AudioRoute.exe` and `audioroute-settings.json`.
