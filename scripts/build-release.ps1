[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '0.1.0',
    [string]$InnoCompiler,
    [string]$WebView2Installer,
    [ValidateSet('x64','x86')]
    [string]$Architecture = 'x64',
    [switch]$RequireSigned
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$solution = Join-Path $root 'backend/PlantReport.sln'
$stage = Join-Path $artifacts ("publish/" + [Guid]::NewGuid().ToString('N'))
$suffix = if ($Architecture -eq 'x86') { '-x86' } else { '' }
$installerName = "PlantReport-Setup-$Version$suffix.exe"
$installer = Join-Path $artifacts $installerName
$setupOutput = Join-Path $stage 'Setup'
$stagedInstaller = Join-Path $setupOutput $installerName
$thumbprint = $env:PLANTREPORT_SIGNING_THUMBPRINT
if ($RequireSigned -and -not $thumbprint) {
    throw 'Commercial release requires PLANTREPORT_SIGNING_THUMBPRINT and access to the signing key.'
}
if ($thumbprint -and $thumbprint -notmatch '^[0-9A-Fa-f]{40}$') {
    throw 'Invalid Authenticode certificate thumbprint.'
}
if ($Architecture -eq 'x86' -and -not $WebView2Installer) {
    throw 'For the x86 compatibility candidate, pass the official Microsoft x86 Evergreen Standalone Installer via -WebView2Installer.'
}
New-Item -ItemType Directory -Path $stage -Force | Out-Null

function Invoke-ReleaseTool {
    param([string]$Command, [string[]]$Arguments)
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Command failed with exit code $LASTEXITCODE."
    }
}

if (-not $InnoCompiler) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $InnoCompiler = if ($command) { $command.Source } else {
        @(
            "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    }
}
if (-not $InnoCompiler -or -not (Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) {
    throw 'Inno Setup 6.3 or later is required. Install it or pass -InnoCompiler with the path to ISCC.exe.'
}
$InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).Path

$frontend = Join-Path $root 'frontend'
$frontendStage = Join-Path ([IO.Path]::GetTempPath()) ("PlantReport-frontend-" + [Guid]::NewGuid().ToString('N'))
$webOutput = Join-Path $stage 'Web'
New-Item -ItemType Directory -Path $frontendStage | Out-Null
foreach ($item in @('src', 'index.html', 'package.json', 'package-lock.json', 'vite.config.ts',
        'tsconfig.json', 'tsconfig.app.json', 'tsconfig.node.json', 'postcss.config.cjs', '.oxlintrc.json', '.gitignore')) {
    Copy-Item -LiteralPath (Join-Path $frontend $item) -Destination $frontendStage -Recurse
}
if (Test-Path -LiteralPath (Join-Path $frontend 'public')) {
    Copy-Item -LiteralPath (Join-Path $frontend 'public') -Destination $frontendStage -Recurse
}
Push-Location $frontendStage
try {
    Invoke-ReleaseTool npm.cmd @('ci')
    Invoke-ReleaseTool npm.cmd -Arguments @('run', 'lint', '--', 'src')
    Invoke-ReleaseTool npm.cmd -Arguments @('run', 'build', '--', '--outDir', $webOutput)
}
finally {
    Pop-Location
    # This directory was allocated by this invocation under the system temp directory.
    $resolvedStage = (Resolve-Path -LiteralPath $frontendStage).Path
    $resolvedTemp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolvedStage) -eq $resolvedTemp -and
        [IO.Path]::GetFileName($resolvedStage) -match '^PlantReport-frontend-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}

Invoke-ReleaseTool dotnet @('restore', $solution)
Invoke-ReleaseTool dotnet @('build', $solution, '-c', 'Release', '--no-restore', "-p:Version=$Version")
Invoke-ReleaseTool dotnet @('test', $solution, '-c', 'Release', '--no-build')
$publish = @('-c', 'Release', '-r', "win-$Architecture", '--self-contained', 'true', "-p:Version=$Version")
Invoke-ReleaseTool dotnet (@('publish', (Join-Path $root 'backend/src/PlantReport.Server')) +
    $publish + @("-p:PlantReportWebRoot=$webOutput", '-o', (Join-Path $stage 'Server')))
Invoke-ReleaseTool dotnet (@('publish', (Join-Path $root 'backend/src/PlantReport.Desktop')) +
    $publish + @('-o', (Join-Path $stage 'Desktop')))

$required = @(
    'Server/PlantReport.Server.exe', 'Server/wwwroot/index.html', 'Server/appsettings.json',
    'Desktop/PlantReport.exe', 'Desktop/Microsoft.Web.WebView2.Wpf.dll', 'Desktop/WebView2Loader.dll'
)
foreach ($file in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $file) -PathType Leaf)) {
        throw "Missing required publish output $file in $stage."
    }
}

& (Join-Path $PSScriptRoot 'verify-publish-architecture.ps1') -Server (Join-Path $stage 'Server') -Desktop (Join-Path $stage 'Desktop') -Architecture $Architecture

if (-not $WebView2Installer) {
    $WebView2Installer = Join-Path $stage 'MicrosoftEdgeWebView2RuntimeInstallerX64.exe'
    Invoke-ReleaseTool curl.exe @('--fail', '--location', '--silent', '--show-error', '--retry', '2',
        '--max-time', '300', 'https://go.microsoft.com/fwlink/?linkid=2124701', '--output', $WebView2Installer)
}
$WebView2Installer = (Resolve-Path -LiteralPath $WebView2Installer).Path
$prerequisiteSignature = Get-AuthenticodeSignature -LiteralPath $WebView2Installer
if ($prerequisiteSignature.Status -ne 'Valid' -or
    $prerequisiteSignature.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
    throw 'The WebView2 standalone installer must have a valid Microsoft Authenticode signature.'
}

if ($thumbprint) {
    $signTool = $env:PLANTREPORT_SIGNTOOL
    if (-not $signTool) {
        $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
        if ($command) {
            $signTool = $command.Source
        } else {
            $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
            $candidate = Get-ChildItem "$kits\*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
            if ($candidate) { $signTool = $candidate.FullName }
        }
    }
    if (-not $signTool) { throw 'SignTool is required when Authenticode signing is configured.' }
}

function Sign-ReleaseFile([string]$Path) {
    Invoke-ReleaseTool $signTool @('sign', '/sha1', $thumbprint, '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256', $Path)
    Invoke-ReleaseTool $signTool @('verify', '/pa', '/v', $Path)
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $thumbprint -or -not $signature.TimeStamperCertificate) {
        throw "Authenticode verification failed for $Path."
    }
}

if ($thumbprint) {
    Sign-ReleaseFile (Join-Path $stage 'Server/PlantReport.Server.exe')
    Sign-ReleaseFile (Join-Path $stage 'Desktop/PlantReport.exe')
}

New-Item -ItemType Directory -Path $setupOutput | Out-Null
Invoke-ReleaseTool $InnoCompiler @("/O$setupOutput", "/DAppVersion=$Version", "/DSourceDir=$stage",
    "/DWebView2Installer=$WebView2Installer", "/DAppArchitecture=$Architecture", (Join-Path $root 'installer/PlantReport.iss'))
if (-not (Test-Path -LiteralPath $stagedInstaller -PathType Leaf)) { throw "Inno Setup did not produce $stagedInstaller." }

if ($thumbprint) {
    Sign-ReleaseFile $stagedInstaller
} else {
    Write-Host 'PlantReport binaries and setup are unsigned.'
}

Move-Item -LiteralPath $stagedInstaller -Destination $installer -Force
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path -Leaf $installer)" | Set-Content -LiteralPath "$installer.sha256" -Encoding ASCII
Write-Host "Installer $installer"
Write-Host "SHA-256   $installer.sha256"
Write-Host "Publish   $stage"
