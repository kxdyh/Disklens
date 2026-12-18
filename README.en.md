<div align="center">

# DiskLens

**See your space. Organize with confidence.**

A visual disk space analyzer for Windows with shared cloud knowledge, optional AI analysis, and safe cleanup tools.

[Website & download](https://disklens.site/) · [Changelog](CHANGELOG.en.md) · [Release history](https://github.com/kxdyh/Disklens/releases) · [Issues](https://github.com/kxdyh/Disklens/issues) · [简体中文](README.md)

Windows 10 / 11 · x64 · MIT License

</div>

> **Current version 1.1.7** (2026-12-18)
>
> [Windows installer](https://github.com/kxdyh/Disklens/releases/download/v1.1.7/DiskLens-Setup-1.1.7-x64.exe) · [Portable ZIP](https://github.com/kxdyh/Disklens/releases/download/v1.1.7/DiskLens-1.1.7-win-x64.zip)
>
> **New in this release: Batch delete.** In the space map, choose **Batch delete**, check the files and folders, then review their paths, count and size before moving them to the Windows Recycle Bin together. This does not permanently delete files or change your saved cleanup list.

## 1. Problems DiskLens solves

When a drive fills up, finding the largest files can mean opening folders one by one. Even after finding a large item, its name may tell you little about whether it is a work file, part of an app, or a cache you can clear.

DiskLens displays files and folders as blocks on a space map. Start with the largest blocks, drill down to see their size and purpose, and save recurring cleanup locations so you can check them together next time.

## 2. Standout features

### Visual space maps

Larger blocks represent more disk usage. Scan a drive or folder, double-click to go one level deeper, hover for a brief explanation, or click for details. Expand the map in full-screen focus view or run up to three scans at once and switch between them using tabs.

### Cloud experience

When you enable this feature, matching blocks show purpose labels and shared findings. The library draws on de-identified path features and eligible findings contributed by participants. Matching requires no model API key. Sharing is off by default, and you can review the agreement, scope, and exclusions before enabling it. [Cloud experience and privacy](SHARED-EXPERIENCE.en.md)

### Optional AI analysis

For items without a purpose explanation, configure your own DeepSeek or OpenAI-compatible service, choose an analysis scope, and confirm the submission. Filter results by suggested action to review individual items and their risks. Your provider may charge for API usage.

### Safe cleanup

Open Safe cleanup from Home to check common temporary files, app caches, shader caches, and logs. Review each location and its size, or select all available cleanup items at once.

Choose **Add to cleanup list** on the space map to save multiple files and folders. Entries with the same full path and item type are selected automatically when you open Safe cleanup again. The list is stored locally and persists across upgrades.

### File operations require your confirmation

Review the selected categories and custom paths, choose whether to recycle or permanently delete them, then confirm cleanup. For individual **Move to Recycle Bin** actions, Windows handles progress, files in use, and prompts when an item exceeds the Recycle Bin's limits.

## 3. Product demos

### Cloud experience labels and file details

See purpose labels appear on matching blocks. Double-click to open a folder, hover for a brief explanation, or click for the full result.

![DiskLens cloud experience labels, folder navigation, and hover details](assets/demos/cloud-experience-labels.gif)

### Scanning in light and dark themes

Watch the space map update during a scan and switch between light and dark themes.

![DiskLens scanning in light and dark themes](assets/demos/scan-day-night.gif)

### Full-screen focus view

Expand the space map and open a large folder to see its contents.

![DiskLens full-screen browsing and folder navigation](assets/demos/browse-day-night.gif)

### Concurrent scans

Scan multiple locations and switch between their progress and results.

![DiskLens concurrent scans and tab switching](assets/demos/multi-task-day-night.gif)

### How cloud experience is shared

Eligible findings enter the shared library and can help other users when their items match.

![Diagram of the DiskLens cloud experience workflow](assets/demos/shared-experience-mechanism.gif)

## 4. Installation, data, and license

### Installation

Supports **Windows 10 / 11 x64**. Both packages include the runtime.

1. **EXE installer.** Close any running DiskLens instance and follow the installer prompts.
2. **Portable ZIP.** Extract the whole archive and run `DiskLens.App.exe`. Use this package if your browser blocks the EXE download.

Windows requests administrator permission when the app starts so DiskLens can read more system directories. The user guide covers scan reports, AI setup, and common questions. [Official downloads](https://disklens.site/#download) · [English user guide](docs/releases/1.1-UserGuide.en.md)

### Data handling

- Disk scans run locally, and your cleanup list stays in your Windows user's app data.
- AI analysis begins after you start it and confirm the submission. The model provider you configure processes the submitted file metadata.
- Cloud experience is off by default. Sharing is limited to de-identified path features, eligible findings, and records needed to manage consent and contributions. Failed eligible uploads retry in the background at one-minute intervals, up to three times. [Sharing scope and controls](SHARED-EXPERIENCE.en.md)

### Source code and license

The DiskLens source code and official releases are available under the **MIT License**, which permits commercial use, modification, and redistribution. Keep the copyright and license notices in copies or substantial portions of the software. Third-party components retain their own licenses. [License](LICENSE) · [Copyright and licensing notice](NOTICE.md)

### Components maintained by the author

The author maintains a private operations console outside this repository solely to publish releases and announcements and control new enrollments in cloud experience. Enrollment controls apply to new users. Existing participants can continue using the feature.

The official release's donation component and reward code are also maintained outside the repository. The author makes and publishes changes to the official payment destination directly. [Reward-code image](https://disklens.site/media/author-reward.png)

### Build the client

Install a .NET 8 SDK compatible with `global.json` on Windows, then run these commands from the repository root.

```powershell
dotnet build DiskLens.sln -c Release
dotnet publish src/DiskLens.App/DiskLens.App.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

Run the build from `artifacts/win-x64/DiskLens.App.exe`. Include the license, copyright notice, and applicable third-party notices when redistributing. [License](LICENSE) · [Copyright notice](NOTICE.md)

### Report an issue

Include the app version, Windows version, steps to reproduce, and any screenshots with sensitive information removed. [Open an issue](https://github.com/kxdyh/Disklens/issues)
