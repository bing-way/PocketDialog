[CmdletBinding()]
param(
    [switch]$WithMobile, [switch]$WithNative,
    [string]$BrowserExe, [string]$HeadlessExe,
    [string]$NodeExe = 'node.exe', [string]$PythonExe = 'python.exe',
    [string]$WorkDir = (Join-Path ([IO.Path]::GetTempPath()) ('pd-check-'+[Guid]::NewGuid().ToString('N').Substring(0,10)))
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $PSScriptRoot
$qa = [IO.Path]::GetFullPath($WorkDir)
if (Test-Path -LiteralPath $qa) { throw 'Use a new output directory for each run.' }
[void][IO.Directory]::CreateDirectory($qa)
Write-Output "QA output: $qa"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$dialog = Join-Path $src 'windows\DialogTarget.cs'
function Test-LastStep([string]$Name) {
    if ($LASTEXITCODE -ne 0) { throw "$Name returned $LASTEXITCODE" }
}
function Build-Check([string]$Name,[string]$Source,[switch]$Gui) {
    $type = if ($Gui) { '/target:winexe' } else { '/target:exe' }
    & $csc '/nologo' '/codepage:65001' $type '/r:System.Windows.Forms.dll' "/out:$qa\$Name.exe" $Source "$PSScriptRoot\$Name.cs"
    Test-LastStep $Name
}
Push-Location -LiteralPath "$src\core"
try {
    & go.exe test -trimpath -buildvcs=false -mod=vendor -count=1 ./...
    Test-LastStep 'go test'
    & go.exe vet -buildvcs=false -mod=vendor ./...
    Test-LastStep 'go vet'
} finally { Pop-Location }
Build-Check 'SlotChecks' "$src\windows\SaveSlot.cs"
& "$qa\SlotChecks.exe"
Test-LastStep 'SlotChecks'
& "$src\build.ps1" -OutputDir "$qa\release"
if ($HeadlessExe) { $env:PD_CHROME = $HeadlessExe }
if ($WithMobile) {
    & $NodeExe "$PSScriptRoot\browser.cjs" "$qa\release\engine\pocket-core.exe" "$qa\browser"
    Test-LastStep 'browser'
    & $PythonExe "$PSScriptRoot\verify.py" "$qa\browser"
    Test-LastStep 'PDF and QR'
}
if ($WithNative) {
    Build-Check 'NativeChecks' $dialog -Gui
    $p = Start-Process -FilePath "$qa\NativeChecks.exe" -WorkingDirectory $qa -WindowStyle Hidden -Wait -PassThru
    Get-Content -LiteralPath "$qa\native-report.txt" -Encoding UTF8
    if ($p.ExitCode -ne 0) { throw 'Native dialog validation failed' }
    Build-Check 'HotkeyCheck' $dialog
    & "$qa\HotkeyCheck.exe" "$qa\release"
    Test-LastStep 'HotkeyCheck'
    if ($WithMobile) {
        & "$src\build.ps1" -OutputDir "$qa\instrumented" -TestBuild
        $env:PD_QA_ROOT = "$qa\practice"
        [void][IO.Directory]::CreateDirectory($env:PD_QA_ROOT)
        $desktop = Start-Process -FilePath "$qa\instrumented\PocketDialog.exe" -WorkingDirectory "$qa\instrumented" -WindowStyle Hidden -PassThru
        & $NodeExe "$PSScriptRoot\desktop.cjs" $env:PD_QA_ROOT
        $browserStatus = $LASTEXITCODE
        if (-not $desktop.WaitForExit(50000)) { throw 'Practice did not exit' }
        $log = Get-Content -LiteralPath "$env:PD_QA_ROOT\desktop.txt" -Encoding UTF8 -Raw
        Write-Output $log
        if ($browserStatus -ne 0 -or -not $log.Contains('PASS full desktop practice')) { throw 'Practice failed' }
    }
    if ($BrowserExe) {
        Build-Check 'BrowserDialog' $dialog
        $sample = Get-ChildItem -LiteralPath "$src\demo" -File -Filter '*.pdf' | Select-Object -First 1
        & $NodeExe "$PSScriptRoot\chromium.cjs" $BrowserExe "$qa\BrowserDialog.exe" $sample.FullName $qa
        Test-LastStep 'BrowserDialog'
    }
}
Write-Output 'All selected checks passed.'
