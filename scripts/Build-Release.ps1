[CmdletBinding()]
param(
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults when started with -File.
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\dist\release' }
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$project = Join-Path $root 'src\ClaudeAudioDucker\ClaudeAudioDucker.csproj'
$payloads = Join-Path $root 'src\ClaudeAudioDucker\obj\setup-payloads'
$setupProject = Join-Path $root 'src\Setup\Setup.csproj'
$setupBuild = Join-Path $root 'src\Setup\bin\release-setup'
New-Item -ItemType Directory -Force -Path $output | Out-Null

# dotnet only applies the SDK version pinned in global.json when started inside the repository.
Push-Location -LiteralPath $root
try {
    foreach ($architecture in 'x64', 'arm64') {
        $payload = Join-Path $payloads $architecture
        & dotnet publish $project -c Release -r "win-$architecture" --self-contained false `
            -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=none -o $payload --nologo
        if ($LASTEXITCODE -ne 0) { throw "Publishing the $architecture app failed." }
    }

    & dotnet build $setupProject -c Release "-p:PayloadDirectory=$payloads" -o $setupBuild --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Compiling Windows setup failed.' }
} finally { Pop-Location }

$setup = Join-Path $output 'ClaudeAudioDuckerSetup.exe'
Copy-Item -LiteralPath (Join-Path $setupBuild 'ClaudeAudioDuckerSetup.exe') -Destination $setup -Force

foreach ($name in 'Install-ClaudeAudioDucker.ps1', 'Install-ClaudeAudioDucker.cmd') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $output $name) -Force
}

$checksums = @(
    @{ Path = $setup; Name = 'ClaudeAudioDuckerSetup.exe' }
    @{ Path = (Join-Path $payloads 'x64\ClaudeAudioDucker.exe'); Name = 'x64/ClaudeAudioDucker.exe' }
    @{ Path = (Join-Path $payloads 'arm64\ClaudeAudioDucker.exe'); Name = 'arm64/ClaudeAudioDucker.exe' }
) | ForEach-Object { '{0}  {1}' -f (Get-FileHash -LiteralPath $_.Path -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
[IO.File]::WriteAllText((Join-Path $output 'SHA256SUMS.txt'), ($checksums -join "`n") + "`n")
$checksums
'Release packages: ' + $output
