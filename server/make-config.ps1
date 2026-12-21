# 用现在的 config.ini 和 server.crt 生成加密的 config.dat，跟 exe 一起放进 users\名字\，不会连接服务器。
# new-user.bat 加人时会运行它。也可以自己运行：make-config.ps1 -User 小明 -Password 他的连接密码
param([string]$User, [string]$Password)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding($false)
foreach ($f in 'config.ini', 'server.crt', 'biubiu-gpn.exe', 'src\secret.key') {
    if (-not (Test-Path (Join-Path $root $f))) { throw "缺少 $f。" }
}
if ((Get-Item (Join-Path $root 'biubiu-gpn.exe')).Length -lt 5MB) { throw 'biubiu-gpn.exe 是旧版，读不了 config.dat。请先关掉程序，运行 src\build.bat，再来一次。' }
if (-not $User) { $User = Read-Host '给谁用（名字）' }
$User = $User.Trim()
if (-not $User -or $User.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $User -match '^\.|\.$') { throw '名字不能是空的，也不能有 \ / : * ? " < > | 或以点开头、结尾。' }

$ini = @{}
foreach ($line in [IO.File]::ReadAllLines((Join-Path $root 'config.ini'), $utf8)) {
    if ($line -match '^\s*([a-z_]+)\s*=\s*(.*?)\s*$') { $ini[$Matches[1]] = $Matches[2] }
}
if ($Password) { $ini['password'] = $Password }
foreach ($k in 'address', 'password', 'networks') { if (-not $ini[$k]) { throw "config.ini 还没填 $k。" } }
$crt = Join-Path $root $(if ($ini['cert']) { $ini['cert'] } else { 'server.crt' })
$text = @(foreach ($k in 'name', 'address', 'port', 'password', 'networks', 'tun_name', 'tun_address') { if ($ini[$k]) { "$k = $($ini[$k])" } })
$text += 'cert_data = ' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($crt))

Add-Type -Path (Join-Path $root 'src\Vault.cs')
$key = [IO.File]::ReadAllBytes((Join-Path $root 'src\secret.key'))
$data = [Vault]::Seal($utf8.GetBytes($text -join "`n"), $key)
$dir = Join-Path $root "users\$User"
New-Item -ItemType Directory -Force $dir | Out-Null
[IO.File]::WriteAllBytes((Join-Path $dir 'config.dat'), $data)
Copy-Item (Join-Path $root 'biubiu-gpn.exe') $dir -Force
Write-Host "完成：users\$User\ 里有 biubiu-gpn.exe 和 config.dat。" -ForegroundColor Green
if (-not $Password) { Write-Host '注意：里面用的是你自己的连接密码，不能单独停用这个人。' -ForegroundColor Yellow }
