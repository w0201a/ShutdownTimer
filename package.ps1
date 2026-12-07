param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist '定时关机.exe'
if (!(Test-Path -LiteralPath $exe)) { throw '请先运行 build.ps1。' }
$actualVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
if ($actualVersion -ne ($Version + '.0')) { throw "EXE 版本 $actualVersion 与发布版本 $Version 不匹配。" }
$stage = Join-Path $root ('artifacts\package-' + $Version + '-' + [Guid]::NewGuid().ToString('N'))
[System.IO.Directory]::CreateDirectory($stage) | Out-Null
Copy-Item -LiteralPath $exe -Destination $stage
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $stage
Copy-Item -LiteralPath (Join-Path $root 'CHANGELOG.md') -Destination $stage
Copy-Item -LiteralPath (Join-Path $root 'docs\使用说明.md') -Destination (Join-Path $stage '使用说明.md')
$exeHash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $stage 'SHA256SUMS.txt'), "$exeHash  定时关机.exe`n", $utf8)
$zip = Join-Path $dist ('ShutdownTimer-v' + $Version + '-portable.zip')
if (Test-Path -LiteralPath $zip) { throw "发布包已存在，未覆盖：$zip。请使用新的输出版本或先自行备份。" }
Compress-Archive -LiteralPath @((Join-Path $stage '定时关机.exe'),(Join-Path $stage 'LICENSE'),(Join-Path $stage 'CHANGELOG.md'),(Join-Path $stage '使用说明.md'),(Join-Path $stage 'SHA256SUMS.txt')) -DestinationPath $zip -CompressionLevel Optimal
$zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), "$exeHash  定时关机.exe`n$zipHash  $([System.IO.Path]::GetFileName($zip))`n", $utf8)
Write-Host "Packaged: $zip"
Write-Host "SHA256: $exeHash  定时关机.exe"
Write-Host "SHA256: $zipHash  $([System.IO.Path]::GetFileName($zip))"
