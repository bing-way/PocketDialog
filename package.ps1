[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$BuildDir, [Parameter(Mandatory=$true)][string]$ZipPath)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$build = (Resolve-Path -LiteralPath $BuildDir).Path
$zip = [System.IO.Path]::GetFullPath($ZipPath)
if (Test-Path -LiteralPath $zip) { throw 'Choose a new output archive name.' }
$include = @('PocketDialog.exe','engine\pocket-core.exe','engine\go-qrcode-LICENSE.txt',
    'engine\Go-LICENSE.txt','engine\go-crypto-LICENSE.txt','engine\go-sys-LICENSE.txt','engine\TweetNaCl-LICENSE.txt')
$items=[ordered]@{}
foreach($file in $include){$items[$file]=Join-Path $build $file}
foreach($leaf in @('报名表.html','快速开始.txt')){$items[$leaf]=Join-Path $PSScriptRoot ('demo\'+$leaf)}
foreach($f in $items.Values){
    if(-not (Test-Path -LiteralPath $f -PathType Leaf)){throw "Missing $f"}
}
$archive = [IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
try {
    foreach($entry in $items.GetEnumerator()){
        $name = 'PocketDialog/' + $entry.Key.Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$entry.Value,$name,[IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
Get-FileHash -LiteralPath $zip -Algorithm SHA256
