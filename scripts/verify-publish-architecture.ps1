[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$Desktop,
    [Parameter(Mandatory)][ValidateSet('x64','x86')][string]$Architecture
)
$ErrorActionPreference = 'Stop'
$expected = if ($Architecture -eq 'x86') { 0x014c } else { 0x8664 }

function Assert-PeMachine([string]$Path) {
    $file = Get-Item -LiteralPath $Path -ErrorAction Stop
    $stream = [IO.File]::OpenRead($file.FullName)
    try {
        $reader = [IO.BinaryReader]::new($stream)
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Not a PE file: $Path" }
        $stream.Position = 0x3c
        $offset = $reader.ReadInt32()
        $stream.Position = $offset
        if ($reader.ReadUInt32() -ne 0x4550) { throw "Invalid PE signature: $Path" }
        $machine = $reader.ReadUInt16()
        if ($machine -ne $expected) {
            throw ("Wrong architecture for {0}: 0x{1:x4}; expected {2} (0x{3:x4})." -f $Path,$machine,$Architecture,$expected)
        }
    } finally { $stream.Dispose() }
    Write-Host "Verified $Architecture : $($file.Name)"
}

Assert-PeMachine (Join-Path $Server 'PlantReport.Server.exe')
Assert-PeMachine (Join-Path $Desktop 'PlantReport.exe')
Assert-PeMachine (Join-Path $Desktop 'WebView2Loader.dll')
Assert-PeMachine (Join-Path $Server 'e_sqlite3.dll')
# QuestPDF releases have used both legacy and underscore native filenames.
$pdfNative = Get-ChildItem -LiteralPath $Server -File | Where-Object { $_.Name -match '^questpdf_?skia\.dll$' } | Select-Object -First 1
if (-not $pdfNative) { throw "QuestPDF native renderer missing from $Architecture publish." }
Assert-PeMachine $pdfNative.FullName
Write-Host 'Architecture checks passed. Native dependency loading and actual Windows version remain runtime test requirements.'
