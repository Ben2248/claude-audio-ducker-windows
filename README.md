# Claude Audio Ducker for Windows

Keep your music playing while you talk to Claude. Claude Audio Ducker is a
Windows tray app that turns down music, videos, and other apps while Claude
uses your microphone. Once Claude releases the mic, your previous
volume levels fade back in.

> **For both the Claude Desktop app and the Claude Code CLI on Windows.**
> Other audio is lowered while either one uses your microphone, for example
> during voice dictation (`/voice`) in the CLI. A CLI running inside WSL is not detected.

## Features

- Automatically detects when the Claude Desktop app or the Claude Code CLI uses the microphone.
- Lowers other apps individually and leaves Claude's volume alone.
- Lets you set the reduction, a volume cap for other apps, and the fade duration.
- Runs in the system tray and can start with Windows.

## Download and install

**Requirements:** Windows 11 on x64 or ARM64. Setup installs the matching .NET 10 Desktop Runtime if needed. See [Compatibility](#compatibility) for Windows 10.

Open [GitHub Releases](https://github.com/Ben2248/claude-audio-ducker-windows/releases) and run **ClaudeAudioDuckerSetup.exe**. The same setup contains native x64 and ARM64 builds and selects the right one for your PC.

Setup reuses the .NET 10 Desktop Runtime if it is already installed. Otherwise, it downloads the matching Microsoft installer, checks its SHA-512 hash against Microsoft's release metadata, and runs it. Windows may ask for administrator approval to install the runtime. The app itself installs for your account under `%LOCALAPPDATA%\Programs\ClaudeAudioDucker` and runs without administrator rights.

### PowerShell

Once the release asset is available, paste this single line into PowerShell. It downloads this project's setup executable from GitHub Releases. Setup installs the matching .NET Desktop Runtime if needed, then installs Claude Audio Ducker.

```powershell
& { $ErrorActionPreference = 'Stop'; $setup = Join-Path $env:TEMP 'ClaudeAudioDuckerSetup.exe'; Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/Ben2248/claude-audio-ducker-windows/releases/latest/download/ClaudeAudioDuckerSetup.exe' -OutFile $setup; Start-Process -FilePath $setup }
```

You can also run the release asset `Install-ClaudeAudioDucker.ps1`. It uses a setup executable next to the script if present, or downloads the latest release. Pass `-NoLaunch` to install without launching.

### Command Prompt

Download `Install-ClaudeAudioDucker.cmd` and `Install-ClaudeAudioDucker.ps1` to the same folder, then run:

```cmd
Install-ClaudeAudioDucker.cmd
```

## Updating and uninstalling

Setup adds **Claude Audio Ducker** to the Start menu. Before you update or uninstall, right-click the tray icon and choose **Exit**.

To update, run the newer setup. To uninstall, open Windows **Settings > Apps > Installed apps**, find Claude Audio Ducker, and choose **Uninstall**. This removes the app, its settings, the Start menu entry, and the startup entry. The .NET Desktop Runtime stays installed because other programs may use it.

## Verify your download

Release files are built by [GitHub Actions](.github/workflows/release.yml) from a tagged commit. You can check this in two ways.

### Check the signed build provenance

Install the [GitHub CLI](https://cli.github.com/), sign in with `gh auth login`, and run this in the folder containing your download:

```powershell
gh attestation verify .\ClaudeAudioDuckerSetup.exe --repo Ben2248/claude-audio-ducker-windows --signer-workflow Ben2248/claude-audio-ducker-windows/.github/workflows/release.yml
```

A successful check means this exact file was produced by this repository's release workflow. The same command works for the installed `ClaudeAudioDucker.exe`. The check does not tell you whether the source code itself is trustworthy.

### Rebuild it yourself

The same commit built with the .NET SDK version in [global.json](global.json) is meant to produce an identical setup. Clone the release tag with Git (a source ZIP lacks the commit information embedded in the files), replacing `v1.0.0` with the release you downloaded:

```powershell
git clone --branch v1.0.0 https://github.com/Ben2248/claude-audio-ducker-windows.git
```

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\claude-audio-ducker-windows\scripts\Build-Release.ps1
```

The build prints a SHA-256 hash for `ClaudeAudioDuckerSetup.exe`. It must match the hash of your download:

```powershell
(Get-FileHash .\ClaudeAudioDuckerSetup.exe -Algorithm SHA256).Hash.ToLowerInvariant()
```

## Using the tray app

Right-click the icon in the Windows notification area and open **Settings** to adjust the reduction, maximum volume, or fade duration. Enable **Start with Windows** in the same tray menu if you want the app to start when you sign in.

- The default is a 70% reduction with a 350 ms fade. A session at 60% drops to 18%.
- If you also set a 15% cap, that session drops to 15%. Set reduction to 0% to use only the cap. A cap of 100% leaves the limit unrestricted.
- Changing an app's volume in the Windows mixer during a reduction sets a new baseline. Pausing resumes normal levels with a fade, and exiting from the tray restores them immediately.

## Compatibility

The release targets Windows 11 on x64 and ARM64. The Core Audio and tray APIs used by the app are also present on Windows 10. Microsoft's .NET 10 support list covers specific Windows 10 LTSC and Enterprise versions. The audio path was tested on Windows 11 x64. CLI support relies on the CLI running natively as `claude.exe` and recording from that process; it has not been tested separately. The ARM64 build was compiled, and native ARM64 and Windows 10 runtime tests remain open. See [Microsoft's .NET requirements](https://learn.microsoft.com/en-us/dotnet/core/install/windows).

The app detects active Windows capture sessions owned by `Claude.exe` without opening the microphone itself. It controls per-app playback in the shared Windows mixer. Exclusive-mode output and ambiguous cross-process sessions are outside its scope. A forced exit or a disconnected audio device can leave an affected mixer level lowered.

## Build and install from source

On a Windows x64 development machine with Git and the .NET SDK version listed in [global.json](global.json), run this from the repository root to create the release files:

```powershell
powershell.exe -NoProfile -File .\scripts\Build-Release.ps1
```

To install the app you just built, run the generated setup:

```powershell
Start-Process -FilePath '.\dist\release\ClaudeAudioDuckerSetup.exe'
```

To publish a release, push a tag such as `v1.0.0`. The release workflow builds the files, signs their provenance, and creates a draft release. Review and publish the draft; the download URLs above then become available. Do not replace its files with locally built ones.

## License

Released under the [MIT License](LICENSE). This is an independent project and is not affiliated with Anthropic.
