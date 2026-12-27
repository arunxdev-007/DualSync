param(
    [string]$CompilerPath,
    [switch]$UnsignedPreview,
    [ValidatePattern('^[A-Fa-f0-9]{40}$')]
    [string]$CertificateThumbprint,
    [string]$SignToolPath,
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repoRoot 'src\DualSync.App\DualSync.App.csproj'
$scriptPath = Join-Path $PSScriptRoot 'DualSync.iss'
$publishDirectory = Join-Path $repoRoot ("artifacts\publish\win-x64-" + [guid]::NewGuid().ToString('N'))
$installerDirectory = Join-Path $repoRoot 'artifacts\installer'

if ([bool]$UnsignedPreview -eq [bool]$CertificateThumbprint) {
    throw 'Choose -CertificateThumbprint for a signed build or explicitly request -UnsignedPreview.'
}

function Assert-DualSyncSignature([string]$Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
        $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
        throw "Invalid, unexpected or untimestamped signature: $Path"
    }
}

if ($CertificateThumbprint) {
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if (!$cert.HasPrivateKey -or $cert.NotAfter -lt (Get-Date) -or !$cert.Verify()) {
        throw 'A trusted, current code-signing identity with an accessible private key is required.'
    }
    if (!$SignToolPath) { $SignToolPath = (Get-Command signtool.exe).Source }
    $SignToolPath = (Resolve-Path -LiteralPath $SignToolPath).Path
    if ($TimestampUrl -notmatch '^https?://[a-zA-Z0-9./:_-]+$') { throw 'Invalid timestamp URL.' }
}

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
    --self-contained true `
    '/p:DebugType=None' `
    '/p:DebugSymbols=false' `
    --output $publishDirectory `
    "/p:Version=$version"
if ($LASTEXITCODE -ne 0) {
    throw 'The self-contained Release publish failed.'
}

$options = @(
    '--quiet', '--no-ide-signtools',
    "--define=AppVersion=$version",
    "--define=PublishDir=$publishDirectory",
    "--define=OutputDir=$installerDirectory"
)
$baseName = "DualSync-Setup-$version-win-x64"
if ($CertificateThumbprint) {
    $signArgs = @('sign', '/sha1', $CertificateThumbprint, '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256')
    foreach ($file in Get-ChildItem -LiteralPath $publishDirectory -File -Filter 'DualSync.*' |
        Where-Object Extension -in '.exe', '.dll') {
        & $SignToolPath @signArgs $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Signing failed: $($file.Name)" }
        Assert-DualSyncSignature $file.FullName
    }
    $options += '--define=SignBuild'
    $options += '--signtool=DualSyncAuthenticode=$q' + $SignToolPath + '$q ' + ($signArgs -join ' ') + ' $f'
}
else {
    $baseName += '-unsigned-preview'
    Write-Warning 'Unsigned preview. Windows SmartScreen may warn or prevent launch.'
}

& $CompilerPath @options $scriptPath
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed to compile the installer.' }

$setup = Join-Path $installerDirectory "$baseName.exe"
if ($CertificateThumbprint) { Assert-DualSyncSignature $setup }
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setup.sha256", "$hash  $baseName.exe" + [Environment]::NewLine, [Text.Encoding]::ASCII)
Write-Host "Installer: $setup"
Write-Host "SHA256: $hash"
$keyName = 'DualSync.Update.v1'
if ([Security.Cryptography.CngKey]::Exists($keyName)) {
    $key = [Security.Cryptography.CngKey]::Open($keyName)
    $signer = [Security.Cryptography.ECDsaCng]::new($key)
    try {
        $payload = [Text.Encoding]::ASCII.GetBytes("$baseName.exe`n$hash")
        [IO.File]::WriteAllBytes("$setup.sig", $signer.SignData($payload, [Security.Cryptography.HashAlgorithmName]::SHA256))
    } finally {
        $signer.Dispose()
        $key.Dispose()
    }
} else {
    Write-Warning 'No DualSync update key. This build cannot be distributed through in-app updates.'
}
