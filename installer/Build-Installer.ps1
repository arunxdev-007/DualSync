param(
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repoRoot 'src\DualSync.App\DualSync.App.csproj'
$scriptPath = Join-Path $PSScriptRoot 'DualSync.iss'
$publishDirectory = Join-Path $repoRoot 'artifacts\publish\win-x64'
$installerDirectory = Join-Path $repoRoot 'artifacts\installer'

$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCommand -and (& $dotnetCommand.Source --list-sdks | Select-String '^10\.0\.4\d\d ')) {
    $dotnetPath = $dotnetCommand.Source
}
else {
    $localDotnetPath = Join-Path $env:LOCALAPPDATA 'DualSync\dotnet\dotnet.exe'
    if (-not (Test-Path -LiteralPath $localDotnetPath)) {
        throw 'The .NET 10 SDK is required. Install it or place the SDK at %LOCALAPPDATA%\DualSync\dotnet.'
    }

    $dotnetPath = $localDotnetPath
}

if ([string]::IsNullOrWhiteSpace($CompilerPath)) {
    $compilerCommand = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($compilerCommand) {
        $CompilerPath = $compilerCommand.Source
    }
    else {
        $compilerCandidates = @(
            (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe'),
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe')
        )
        $CompilerPath = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
}

if ([string]::IsNullOrWhiteSpace($CompilerPath) -or -not (Test-Path -LiteralPath $CompilerPath)) {
    throw 'Inno Setup 7 is required. Install JRSoftware.InnoSetup.7 or pass -CompilerPath.'
}

New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $installerDirectory -Force | Out-Null
$version = ([string](& $dotnetPath msbuild $appProject -getProperty:Version)).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($version)) {
    throw 'Could not read the DualSync application version from MSBuild.'
}

& $dotnetPath publish $appProject `
    --configuration Release `
    --runtime win-x64 `
    --self-contained false `
    '/p:DebugType=None' `
    '/p:DebugSymbols=false' `
    --output $publishDirectory `
    "/p:Version=$version"
if ($LASTEXITCODE -ne 0) {
    throw 'The framework-dependent Release publish failed.'
}

& $CompilerPath `
    "/DAppVersion=$version" `
    "/DPublishDir=$publishDirectory" `
    "/DOutputDir=$installerDirectory" `
    $scriptPath
if ($LASTEXITCODE -ne 0) {
    throw 'Inno Setup failed to compile the installer.'
}

Write-Host "Installer created in $installerDirectory"
