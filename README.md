# Claude Audio Ducker for Windows

Turns down your music and videos while you talk to Claude, then turns them back up.

**Works with the Claude Desktop app and the Claude Code CLI.**

## Installation

1. Download **ClaudeAudioDuckerSetup.exe** from [Releases](https://github.com/UnsanitizedUser/claude-audio-ducker-windows/releases/latest).
2. Run it. That's it.

If Windows shows a warning, click **More info > Run anyway**.
You need Windows 11. Setup installs anything else that is missing.

The app runs without administrator rights. Setup only asks for them if it has to install Microsoft's .NET runtime.

## Usage

The app sits in the notification area next to the clock. Right-click its icon to:

- switch on the beta option to also lower the volume while Claude reads aloud
- change how much the volume is lowered
- start it with Windows
- exit it

To update, exit the app and run the new setup.
To uninstall, exit it and remove it in **Windows Settings > Apps**.

## Is the EXE really built from this code?

You can check it. Install the [GitHub CLI](https://cli.github.com/), run `gh auth login` once,
then run this in the folder with your download:

```powershell
gh attestation verify ClaudeAudioDuckerSetup.exe --repo UnsanitizedUser/claude-audio-ducker-windows
```

**Verification succeeded** means the file was built by GitHub from this repository.

## License

[MIT](LICENSE). Not affiliated with Anthropic.
