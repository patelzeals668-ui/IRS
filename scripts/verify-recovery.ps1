# Internal helpers for test-installer.ps1. Only a clean, disposable VM enrolled
# by the installer smoke test may use the checkpoint/reboot/restore path.
function Assert-RecoveryLocation([string]$Path, [string]$Data, [string]$Install) {
    $full = $Path.TrimEnd('\')
    if ($full -match '^[A-Za-z]:$' -or $full.StartsWith('\\')) {
        throw 'Choose a new, private directory on a local volume, not a drive root or network share.'
    }
    foreach ($protected in @($Data, $Install)) {
        if (($full + '\').StartsWith($protected.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
            ($protected.TrimEnd('\') + '\').StartsWith($full + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Recovery evidence must be outside the install and data directory trees.'
        }
    }
    for ($parent = $full; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
        if (Test-Path -LiteralPath $parent) {
            if ((Get-Item -LiteralPath $parent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Recovery path cannot use a junction or symlink: $parent"
            }
        }
    }
}

function Get-RecoveryManifest([string]$Path) {
    $root = (Resolve-Path -LiteralPath $Path).Path.TrimEnd('\')
    $pending = [Collections.Generic.Queue[string]]::new()
    $pending.Enqueue($root)
    while ($pending.Count -gt 0) {
        $directory = $pending.Dequeue()
        if ((Get-Item -LiteralPath $directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Backup or data directory contains a junction or symlink: $directory"
        }
        foreach ($entry in (Get-ChildItem -LiteralPath $directory -Force)) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Backup or data directory contains a junction or symlink: $($entry.FullName)"
            }
            if ($entry.PSIsContainer) {
                $pending.Enqueue($entry.FullName)
            } else {
                [PSCustomObject]@{
                    Path = $entry.FullName.Substring($root.Length + 1)
                    Sha256 = (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
                }
            }
        }
    }
}

function Assert-RecoveryManifest([string]$Path, [object[]]$Expected) {
    $actual = @(Get-RecoveryManifest $Path)
    if ($actual.Count -ne $Expected.Count -or
        @(Compare-Object $Expected $actual -Property Path,Sha256).Count -ne 0) {
        throw "Backup integrity check failed in $Path."
    }
}

function Stop-RecoveryService {
    Stop-Service -Name PlantReport -ErrorAction Stop
    (Get-Service PlantReport).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(45))
}

function Wait-RecoveryReady {
    $deadline = [DateTime]::UtcNow.AddMinutes(3)
    do {
        try { Assert-Installed; return }
        catch { $lastProblem = $_; Start-Sleep -Seconds 2 }
    } while ([DateTime]::UtcNow -lt $deadline)
    throw $lastProblem
}

function Copy-ColdData([string]$From, [string]$To) {
    # Never mirror or delete; callers use a fresh destination.
    if (Test-Path -LiteralPath $To) { throw "Recovery copy requires a new destination: $To" }
    & robocopy.exe $From $To /E /COPY:DATS /DCOPY:DAT /XJ /R:1 /W:1 /NFL /NDL /NP | Out-Host
    if ($LASTEXITCODE -ge 8) { throw "Cold backup/restore failed (robocopy $LASTEXITCODE)." }
}

function Get-RecoveryBoot {
    (Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).LastBootUpTime.ToUniversalTime().ToString('o')
}

function Invoke-TestLogin {
    $payload = @{ userName = 'installer-verification'; password = $testPassword } | ConvertTo-Json -Compress
    $body = [Net.Http.StringContent]::new($payload, [Text.Encoding]::UTF8, 'application/json')
    $result = $client.PostAsync('http://127.0.0.1:5080/api/auth/login', $body).GetAwaiter().GetResult()
    $null = $result.EnsureSuccessStatusCode()
    $account = $result.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    if ($account.userName -ne 'installer-verification') { throw 'The disposable verification account did not sign in.' }
}

function Get-RecoverySite {
    ($client.GetStringAsync('http://127.0.0.1:5080/api/settings/site').GetAwaiter().GetResult() | ConvertFrom-Json).siteName
}

function New-RecoveryCheckpoint($System, [string]$Token) {
    $site = Get-RecoverySite
    $boot = Get-RecoveryBoot
    $settings = Join-Path $installRoot 'appsettings.json'
    try {
        Stop-RecoveryService
        $manifest = @(Get-RecoveryManifest $dataRoot)
        if ('plantreport.db' -notin $manifest.Path -or -not ($manifest.Path -like 'keys\*')) {
            throw 'The cold backup must contain the initialized SQLite database and the Data Protection key ring.'
        }
        $backup = Join-Path $recoveryPath 'data'
        Copy-ColdData $dataRoot $backup
        Assert-RecoveryManifest $backup $manifest
        Copy-Item -LiteralPath $settings -Destination (Join-Path $recoveryPath 'appsettings.json')
        [PSCustomObject]@{
            BootUtc = $boot; Computer = $env:COMPUTERNAME
            InstallerSha256 = $installerHash; MachineCode = $System.machineCode; Version = $System.version
            Marker = $Token; SiteName = $site; SettingsSha256 = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
            DataFiles = $manifest
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $recoveryPath 'checkpoint.json') -Encoding UTF8
    }
    finally {
        Start-Service -Name PlantReport
    }
}

function Test-RebootAndRestore {
    param([switch]$SameBootLab)
    $checkpoint = Get-Content -Raw -LiteralPath (Join-Path $recoveryPath 'checkpoint.json') | ConvertFrom-Json
    if ($checkpoint.InstallerSha256 -ne $installerHash -or $checkpoint.Computer -ne $env:COMPUTERNAME) {
        throw 'The checkpoint belongs to a different installer or machine.'
    }
    if (-not $SameBootLab -and $checkpoint.BootUtc -eq (Get-RecoveryBoot)) { throw 'Reboot the VM before running -AfterReboot.' }
    # Do not manually start the service after boot: startup must be automatic.
    Wait-RecoveryReady
    $marker = Join-Path $dataRoot 'installer-smoke-test.txt'
    if ((Get-Content -Raw -LiteralPath $marker).Trim() -ne $checkpoint.Marker) {
        throw 'The VM does not contain the matching clean-install test marker.'
    }
    $settings = Join-Path $installRoot 'appsettings.json'
    if ((Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash -ne $checkpoint.SettingsSha256) { throw 'Installed configuration changed after the checkpoint.' }
    $backup = Join-Path $recoveryPath 'data'
    Assert-RecoveryManifest $backup @($checkpoint.DataFiles)
    if (-not $client.DefaultRequestHeaders.Contains('X-PlantReport-Request')) {
        $client.DefaultRequestHeaders.Add('X-PlantReport-Request', '1')
    }
    Invoke-TestLogin
    $before = $client.GetStringAsync('http://127.0.0.1:5080/api/system').GetAwaiter().GetResult() | ConvertFrom-Json
    if ($before.machineCode -ne $checkpoint.MachineCode -or $before.version -ne $checkpoint.Version -or
        (Get-RecoverySite) -ne $checkpoint.SiteName) { throw 'Service state changed across reboot.' }
    if ($SameBootLab) { Write-Host 'Service restart verified. Actual Windows reboot is not tested.' }
    else { Write-Host 'Reboot verified: auto-start, health, application login, version and site settings.' }

    # Change the disposable database through the app. The restore must undo it.
    $change = @{ siteName = "Recovery checkpoint mutation $([Guid]::NewGuid().ToString('N'))" } | ConvertTo-Json -Compress
    $body = [Net.Http.StringContent]::new($change, [Text.Encoding]::UTF8, 'application/json')
    $response = $client.PutAsync('http://127.0.0.1:5080/api/settings/site', $body).GetAwaiter().GetResult()
    $null = $response.EnsureSuccessStatusCode()
    if ((Get-RecoverySite) -eq $checkpoint.SiteName) { throw 'The test mutation was not recorded.' }

    $parking = "$dataRoot.pre-restore-$([Guid]::NewGuid().ToString('N'))"
    $candidate = "$dataRoot.restore-candidate-$([Guid]::NewGuid().ToString('N'))"
    try {
        Stop-RecoveryService
        Copy-ColdData $backup $candidate
        Set-Acl -LiteralPath $candidate -AclObject (Get-Acl -LiteralPath $dataRoot)
        Assert-RecoveryManifest $candidate @($checkpoint.DataFiles)
        Move-Item -LiteralPath $dataRoot -Destination $parking
        Move-Item -LiteralPath $candidate -Destination $dataRoot
        Start-Service -Name PlantReport
        Wait-RecoveryReady
        # Verifies that the pre-backup auth cookie is still accepted with the restored key ring.
        $account = $client.GetStringAsync('http://127.0.0.1:5080/api/auth/me').GetAwaiter().GetResult() | ConvertFrom-Json
        if ($account.userName -ne 'installer-verification') { throw 'The restored key ring did not preserve the test session.' }
        Invoke-TestLogin
        $after = $client.GetStringAsync('http://127.0.0.1:5080/api/system').GetAwaiter().GetResult() | ConvertFrom-Json
        if ($after.machineCode -ne $checkpoint.MachineCode -or $after.version -ne $checkpoint.Version -or
            (Get-RecoverySite) -ne $checkpoint.SiteName) { throw 'Cold restore did not recover the original application state.' }
    }
    catch {
        if (Test-Path -LiteralPath $parking) {
            Stop-RecoveryService
            if (Test-Path -LiteralPath $dataRoot) {
                Move-Item -LiteralPath $dataRoot -Destination "$dataRoot.failed-restore-$([Guid]::NewGuid().ToString('N'))"
            }
            Move-Item -LiteralPath $parking -Destination $dataRoot
        }
        Start-Service -Name PlantReport
        throw
    }
    [PSCustomObject]@{
        InstallerSha256 = $installerHash; Version = $checkpoint.Version
        BootUtc = Get-RecoveryBoot; CheckedUtc = [DateTime]::UtcNow.ToString('o')
        AutomaticServiceStart = $(if ($SameBootLab) { 'not tested' } else { 'pass' })
        AuthenticatedColdRestore = 'pass'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $recoveryPath 'result.json') -Encoding UTF8
    Write-Host "Cold restore verified. Backup retained at $backup; pre-restore test data retained at $parking. Discard the VM after collecting evidence."
}
