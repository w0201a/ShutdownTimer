param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath $framework)) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '需要 Windows 10/11 的 .NET Framework 4.8 或更新版本。' }
foreach ($dir in @('dist','artifacts')) { [System.IO.Directory]::CreateDirectory((Join-Path $root $dir)) | Out-Null }
$references = @('System.dll','System.Core.dll','System.Xml.dll','System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$common = @('/nologo','/noconfig','/optimize+','/debug-','/platform:anycpu','/codepage:65001','/langversion:5','/utf8output')
foreach ($reference in $references) { $common += '/reference:' + (Join-Path $framework $reference) }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$resources = @("/resource:$root\assets\Main.xaml,Main.xaml", "/resource:$root\assets\app.ico,app.ico")
$manifest = "/win32manifest:$root\assets\app.manifest"
$exe = Join-Path $root 'dist\定时关机.exe'
& $compiler @common '/target:winexe' "/out:$exe" "/win32icon:$root\assets\app.ico" $manifest @resources @sources
if ($LASTEXITCODE -ne 0) { throw '软件编译失败。' }
Write-Host "Built: $exe ($((Get-Item -LiteralPath $exe).Length) bytes)"
if ((Get-Item -LiteralPath $exe).Length -gt 2MB) { throw '成品超过 2 MB 目标。' }
if ($Test) {
    $testExe = Join-Path $root 'artifacts\CoreTests.exe'
    & $compiler @common '/target:exe' "/out:$testExe" '/main:ShutdownTimer.Tests.TestRunner' @sources (Join-Path $root 'tests\CoreTests.cs') @resources $manifest
    if ($LASTEXITCODE -ne 0) { throw '核心测试编译失败。' }
    & $testExe | Tee-Object -FilePath (Join-Path $root 'artifacts\core-tests.txt')
    if ($LASTEXITCODE -ne 0) { throw '核心测试失败。' }
    $visualExe = Join-Path $root 'artifacts\VisualTests.exe'
    & $compiler @common '/target:exe' "/out:$visualExe" '/main:ShutdownTimer.Tests.VisualTests' @sources (Join-Path $root 'tests\VisualTests.cs') @resources $manifest
    if ($LASTEXITCODE -ne 0) { throw '界面测试编译失败。' }
    & $visualExe (Join-Path $root 'artifacts') | Tee-Object -FilePath (Join-Path $root 'artifacts\visual-tests.txt')
    if ($LASTEXITCODE -ne 0) { throw '界面测试失败。' }
}
