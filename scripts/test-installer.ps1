[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Installer,
    [Parameter(Mandatory)]
    [switch]$DisposableMachine,
    [switch]$RequireSigned,
    [string]$RecoveryDirectory,
    [switch]$AfterReboot,
    [switch]$VerifyColdRestore
)

$ErrorActionPreference = 'Stop'
if (-not $DisposableMachine) { throw 'Use a clean, disposable Windows machine.' }
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ($VerifyColdRestore -and ($AfterReboot -or -not $RecoveryDirectory)) { throw '-VerifyColdRestore needs a new -RecoveryDirectory and cannot be combined with -AfterReboot.' }
if ($AfterReboot -and -not $RecoveryDirectory) { throw '-AfterReboot requires -RecoveryDirectory.' }
$thumbprint = $env:PLANTREPORT_SIGNING_THUMBPRINT
function Assert-Signed([string]$Path) {
    if ($thumbprint -notmatch '^[0-9A-Fa-f]{40}$') { throw 'Set the trusted release certificate thumbprint before testing.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $thumbprint -or
        -not $signature.TimeStamperCertificate) { throw "Invalid release signature or timestamp on $Path." }
}

$checksum = "$Installer.sha256"
if ($RequireSigned -and -not (Test-Path -LiteralPath $checksum -PathType Leaf)) { throw 'Signed release validation requires the SHA-256 sidecar.' }
$installerHash = (Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash
if ($RequireSigned) { Assert-Signed $Installer }
if (Test-Path -LiteralPath $checksum -PathType Leaf) {
    $expectedHash = ((Get-Content -LiteralPath $checksum -Raw).Trim() -split '\s+', 2)[0]
    if ($expectedHash -notmatch '^[0-9A-Fa-f]{64}$' -or $installerHash -ne $expectedHash) {
        throw 'The installer checksum does not match.'
    }
}
$installRoot = Join-Path $env:ProgramFiles 'PlantReport'
$dataRoot = Join-Path $env:ProgramData 'PlantReport'
$launcher = Join-Path $installRoot 'Desktop/PlantReport.exe'
$uninstaller = Join-Path $installRoot 'unins000.exe'
$shortcut = Join-Path $env:ProgramData 'Microsoft/Windows/Start Menu/Programs/PlantReport/Open PlantReport.lnk'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'PlantReport.lnk'
$database = Join-Path $dataRoot 'plantreport.db'
$serviceKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\PlantReport'

if (-not $AfterReboot -and ((Get-Service PlantReport -ErrorAction SilentlyContinue) -or (Test-Path $dataRoot) -or (Test-Path $installRoot))) {
    throw 'Use a clean, disposable Windows machine with no existing PlantReport service, installation, or data.'
}
if (-not $AfterReboot -and (Get-NetTCPConnection -LocalPort 5080 -State Listen -ErrorAction SilentlyContinue)) {
    throw 'The installer smoke test requires port 5080 to be free.'
}

function Invoke-Setup([string]$Path, [string]$Mode) {
    $log = Join-Path ([IO.Path]::GetTempPath()) "PlantReport-$Mode-setup.log"
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=""$log""")
    if ($Mode -ne 'uninstall') { $arguments += '/TASKS=desktopicon' }
    $process = Start-Process -FilePath $Path -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Tail 80 | Write-Host }
        throw "PlantReport $Mode returned exit code $($process.ExitCode)."
    }
}

function Assert-Installed {
    if ((Get-Service PlantReport).Status -ne 'Running') { throw 'PlantReport service is not running.' }
    $service = Get-ItemProperty $serviceKey
    if ($service.ObjectName -ne 'NT SERVICE\PlantReport' -or $service.Start -ne 2 -or $service.DelayedAutoStart -ne 1) {
        throw 'The PlantReport runtime identity or automatic startup setting is incorrect.'
    }

    $health = $client.GetAsync('http://127.0.0.1:5080/api/health').GetAwaiter().GetResult()
    if (-not $health.IsSuccessStatusCode -or $health.Headers.GetValues('X-PlantReport-Desktop') -ne '1') {
        throw 'The installed backend failed its desktop readiness check.'
    }
    if ([string]::IsNullOrWhiteSpace(($health.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json).version)) {
        throw 'The installed backend did not report its version.'
    }

    foreach ($path in @($launcher, $shortcut, $desktopShortcut, $database, (Join-Path $installRoot 'wwwroot/index.html'))) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing $path." }
    }
    if ($RequireSigned) {
        Assert-Signed $launcher
        Assert-Signed (Join-Path $installRoot 'PlantReport.Server.exe')
    }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in @($shortcut, $desktopShortcut)) {
        if ($shell.CreateShortcut($link).TargetPath -ne $launcher) { throw "Wrong target for $link." }
    }
}

Add-Type -AssemblyName System.Net.Http
$handler = [Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(5)

if ($RecoveryDirectory) {
    . (Join-Path $PSScriptRoot 'verify-recovery.ps1')
    $recoveryPath = [IO.Path]::GetFullPath($RecoveryDirectory)
    Assert-RecoveryLocation $recoveryPath $dataRoot $installRoot
    if (-not $AfterReboot) {
        if (Test-Path -LiteralPath $recoveryPath) { throw 'Use a new directory for the recovery checkpoint.' }
        New-Item -ItemType Directory -Path $recoveryPath | Out-Null
    }
    if ($VerifyColdRestore) {
        $testPassword = "Synthetic!$([Guid]::NewGuid().ToString('N'))"
    } else {
    $securePassword = Read-Host 'Enter a test-only password (reuse it after reboot; never use a real password)' -AsSecureString
    $testPassword = [PSCredential]::new('installer-verification', $securePassword).GetNetworkCredential().Password
    }
} else {
    $testPassword = "Synthetic!$([Guid]::NewGuid().ToString('N'))"
}

try {
    if ($AfterReboot) {
        Test-RebootAndRestore
        return
    }
    Invoke-Setup $Installer 'clean'
    Assert-Installed
    Write-Host 'Clean installation, shortcuts, service identity and loopback readiness verified.'

    $client.DefaultRequestHeaders.Add('X-PlantReport-Request', '1')
    $setup = @{
        userName = 'installer-verification'
        displayName = 'Installer verification'
        password = $testPassword
        siteName = 'Installer verification site'
    } | ConvertTo-Json -Compress
    $body = [Net.Http.StringContent]::new($setup, [Text.Encoding]::UTF8, 'application/json')
    $response = $client.PostAsync('http://127.0.0.1:5080/api/setup', $body).GetAwaiter().GetResult()
    $null = $response.EnsureSuccessStatusCode()
    $before = $client.GetStringAsync('http://127.0.0.1:5080/api/system').GetAwaiter().GetResult() | ConvertFrom-Json
    $marker = Join-Path $dataRoot 'installer-smoke-test.txt'
    $token = [Guid]::NewGuid().ToString('N')
    Set-Content -LiteralPath $marker -Value $token
    Invoke-Setup $Installer 'repair'
    Assert-Installed
    if ((Get-Content -LiteralPath $marker -Raw).Trim() -ne $token) { throw 'Repair lost the data marker.' }
    $after = $client.GetStringAsync('http://127.0.0.1:5080/api/system').GetAwaiter().GetResult() | ConvertFrom-Json
    $user = $client.GetStringAsync('http://127.0.0.1:5080/api/auth/me').GetAwaiter().GetResult() | ConvertFrom-Json
    if ($before.machineCode -ne $after.machineCode -or $user.userName -ne 'installer-verification') {
        throw 'Repair did not preserve the machine code and the authenticated account.'
    }
    Write-Host 'In-place repair preserved the application data, user session and machine code.'

    if ($RecoveryDirectory) {
        New-RecoveryCheckpoint $before $token
        if ($VerifyColdRestore) {
            Test-RebootAndRestore -SameBootLab
        } else {
            Write-Host 'Checkpoint saved. Reboot the disposable VM, then repeat with -AfterReboot and the same test-only password.'
            return
        }
    }

    Invoke-Setup $uninstaller 'uninstall'
    if ((Get-Service PlantReport -ErrorAction SilentlyContinue) -or (Test-Path $launcher) -or
        (Test-Path $shortcut) -or (Test-Path $desktopShortcut)) {
        throw 'Uninstall left the service, launcher, or shortcuts behind.'
    }
    if (-not (Test-Path -LiteralPath $database -PathType Leaf) -or
        (Get-Content -LiteralPath $marker -Raw).Trim() -ne $token) {
        throw 'Uninstall did not preserve the application data directory.'
    }
    Write-Host 'Uninstallation removed service and launcher, and preserved SQLite data.'
}
finally {
    $client.Dispose()
}
