[CmdletBinding()]
param(
    [uri] $SetupUri,
    [switch] $NoLaunch
)

$ErrorActionPreference = 'Stop'
$setupName = 'ClaudeAudioDuckerSetup.exe'
$localSetup = Join-Path $PSScriptRoot $setupName
$work = Join-Path ([IO.Path]::GetTempPath()) ('ClaudeAudioDucker-' + [guid]::NewGuid().ToString('N'))
$download = Join-Path $work $setupName
New-Item -ItemType Directory -Path $work | Out-Null

try {
    if (-not $SetupUri -and (Test-Path -LiteralPath $localSetup -PathType Leaf)) {
        $setup = $localSetup
    } else {
        if (-not $SetupUri) {
            $SetupUri = 'https://github.com/UnsanitizedUser/claude-audio-ducker-windows/releases/latest/download/ClaudeAudioDuckerSetup.exe'
        }
        if (-not $SetupUri.IsAbsoluteUri -or $SetupUri.Scheme -ne 'https') {
            throw 'The setup download must use an absolute HTTPS URL.'
        }
        Write-Host "Downloading Claude Audio Ducker Setup from $($SetupUri.Host) ..."
        $previousProtocol = [Net.ServicePointManager]::SecurityProtocol
        try {
            [Net.ServicePointManager]::SecurityProtocol = $previousProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $SetupUri -UseBasicParsing -OutFile $download
        } finally {
            [Net.ServicePointManager]::SecurityProtocol = $previousProtocol
        }
        $setup = $download
    }

    Write-Host 'Installing Claude Audio Ducker. Windows may prompt if the .NET Desktop Runtime is missing.'
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $setup
    $start.Arguments = if ($NoLaunch) { '--quiet --no-launch' } else { '--quiet' }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $errorOutput = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            $detail = $errorOutput.GetAwaiter().GetResult()
            throw "Setup failed (exit code $($process.ExitCode)). $detail"
        }
    } finally { $process.Dispose() }
    Write-Host 'Claude Audio Ducker is installed.'
} finally {
    if (Test-Path -LiteralPath $download -PathType Leaf) { Remove-Item -LiteralPath $download -Force }
    [IO.Directory]::Delete($work)
}
