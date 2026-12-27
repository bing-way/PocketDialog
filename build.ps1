[CmdletBinding()]
param([string]$OutputDir = (Join-Path $PSScriptRoot 'out'), [switch]$TestBuild)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'Requires 64-bit Windows with .NET Framework 4.8.' }
$go = (Get-Command go.exe -CommandType Application).Source
$win = Join-Path $PSScriptRoot 'windows'
$out = [IO.Path]::GetFullPath($OutputDir)
$engine = Join-Path $out 'engine'
[void][IO.Directory]::CreateDirectory($engine)
$env:GOTOOLCHAIN = 'local'
$env:CGO_ENABLED = '0'
$env:GOOS = 'windows'
$env:GOARCH = 'amd64'
Push-Location -LiteralPath (Join-Path $PSScriptRoot 'core')
try {
    & $go build -buildvcs=false -trimpath -mod=vendor '-ldflags=-s -w' -o (Join-Path $engine 'pocket-core.exe') .
    if ($LASTEXITCODE -ne 0) { throw 'Core did not compile.' }
    Copy-Item -LiteralPath 'vendor\github.com\skip2\go-qrcode\LICENSE' -Destination (Join-Path $engine 'go-qrcode-LICENSE.txt') -Force
    Copy-Item -LiteralPath 'vendor\golang.org\x\crypto\LICENSE' -Destination (Join-Path $engine 'go-crypto-LICENSE.txt') -Force
    Copy-Item -LiteralPath 'vendor\golang.org\x\sys\LICENSE' -Destination (Join-Path $engine 'go-sys-LICENSE.txt') -Force
    Copy-Item -LiteralPath 'third_party\tweetnacl\LICENSE' -Destination (Join-Path $engine 'TweetNaCl-LICENSE.txt') -Force
    $goRoot = (& $go env GOROOT)
    Copy-Item -LiteralPath (Join-Path $goRoot 'LICENSE') -Destination (Join-Path $engine 'Go-LICENSE.txt') -Force
} finally { Pop-Location }
$options = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
    "/out:$out\PocketDialog.exe","/win32icon:$win\PocketDialog.ico","/win32manifest:$win\app.manifest",
    "/resource:$win\Main.xaml,PocketDialog.Main.xaml",
    '/r:System.dll','/r:System.Core.dll','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll',
    "/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\WindowsBase.dll")
$files = @(Get-ChildItem -LiteralPath $win -File -Filter '*.cs' | Sort-Object Name | Select-Object -ExpandProperty FullName)
if ($TestBuild) {
    $options += '/define:TESTING'
    $files += (Join-Path $PSScriptRoot 'test\DesktopChecks.cs')
}
& $csc @options @files
if ($LASTEXITCODE -ne 0) { throw 'Desktop did not compile.' }
Write-Output (Join-Path $out 'PocketDialog.exe')
