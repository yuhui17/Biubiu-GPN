# 安装或更新服务器，然后自动改好 config.ini 和 server.crt。
# 用法：双击上一层的 new-server.bat，或 new-server.ps1 -Ip 1.2.3.4 -Name "东京"
param([string]$Ip, [string]$Name, [string]$Networks, [int]$Port = 0, [string]$User = 'root')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$ini = Join-Path $root 'config.ini'
$crt = Join-Path $root 'server.crt'
$utf8 = New-Object Text.UTF8Encoding($false)

function Get-Setting($key) {
    if (-not (Test-Path $ini)) { return '' }
    $m = [regex]::Match([IO.File]::ReadAllText($ini, $utf8), "(?m)^\s*$key\s*=[ \t]*(.*?)\s*$")
    if ($m.Success) { $m.Groups[1].Value } else { '' }
}
function Assert-Ok($what) { if ($LASTEXITCODE -ne 0) { throw "$what 失败（错误码 $LASTEXITCODE）。" } }

$oldIp = Get-Setting 'address'
if (-not $Ip) { $Ip = Read-Host "服务器 IPv4（直接按回车 = 现在的 $oldIp）"; if (-not $Ip) { $Ip = $oldIp } }
$Ip = $Ip.Trim()
if ($Ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw "IP 格式不对：$Ip" }
if (-not $Name) {
    $def = if ($Ip -eq $oldIp) { Get-Setting 'name' } else { $Ip }
    $Name = Read-Host "显示名字（直接按回车 = $def）"; if (-not $Name) { $Name = $def }
}
if (-not $Networks) { $Networks = Get-Setting 'networks' }
if (-not $Networks) { $Networks = '45.58.9.0/24' }
if ($Port -eq 0) { $p = Get-Setting 'port'; $Port = if ($p) { [int]$p } else { 24443 } }
$nets = @($Networks -split '[,\s]+' | Where-Object { $_ } | ForEach-Object { if ($_ -match '/') { $_ } else { "$_/32" } })
foreach ($n in $nets) { if ($n -notmatch '^\d{1,3}(\.\d{1,3}){3}/\d{1,2}$') { throw "网段格式不对：$n" } }

# 专用 SSH 密钥：第一次会要你输入服务器密码，之后不用
$key = Join-Path $env:USERPROFILE '.ssh\gpn_ed25519'
if (-not (Test-Path $key)) {
    New-Item -ItemType Directory -Force (Split-Path $key) | Out-Null
    & ssh-keygen -q -t ed25519 -N '""' -C gpn -f $key; Assert-Ok '生成 SSH 密钥'
}
$opt = @('-i', $key, '-o', 'ConnectTimeout=15', '-o', 'StrictHostKeyChecking=accept-new')
$target = "$User@$Ip"
Write-Host "连接 $target ..."
$ErrorActionPreference = 'Continue'
& ssh @opt -o BatchMode=yes $target 'true'
$authorized = $LASTEXITCODE -eq 0
$ErrorActionPreference = 'Stop'
if (-not $authorized) {
    Write-Host '还没授权密钥。请输入服务器密码（输入时不会显示）：'
    $pub = (Get-Content "$key.pub" -Raw).Trim()
    & ssh @opt $target "mkdir -p ~/.ssh; echo '$pub' >> ~/.ssh/authorized_keys; chmod 700 ~/.ssh; chmod 600 ~/.ssh/authorized_keys"
    Assert-Ok '授权密钥'
}

Write-Host '安装服务器端 ...'
& scp -q @opt (Join-Path $PSScriptRoot 'setup-server.sh') "${target}:/root/gpn-setup.sh"; Assert-Ok '上传脚本'
& scp -q @opt (Join-Path $PSScriptRoot 'gpn-users.py') "${target}:/root/gpn-users.py"; Assert-Ok '上传脚本'
& ssh @opt $target "sed -i 's/\r`$//' /root/gpn-setup.sh /root/gpn-users.py; bash /root/gpn-setup.sh $Port $($nets -join ' ')"; Assert-Ok '安装服务器端'

# 全部取回并确认没问题，才改本机配置
$pass = (& ssh @opt $target 'cat /etc/sing-box/gpn.pass' | Out-String).Trim(); Assert-Ok '读取连接密码'
if ($pass -notmatch '^[0-9a-f]{48}$') { throw '连接密码格式不对。' }
& scp -q @opt "${target}:/etc/sing-box/gpn.crt" "$crt.new"; Assert-Ok '下载证书'
if ((Get-Content "$crt.new" -Raw) -notmatch 'BEGIN CERTIFICATE') { throw '证书内容不对。' }

# 电脑时钟比服务器慢时，新证书在本机看来"还没生效"，等到生效为止
$from = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 "$crt.new").NotBefore
$wait = [math]::Ceiling(($from - (Get-Date)).TotalSeconds) + 2
if ($wait -gt 600) { throw '电脑时间不对，请先在 Windows 设置里同步时间，再运行一次。' }
if ($wait -gt 0) { Write-Host "电脑时钟偏慢，等 $wait 秒让证书生效 ..."; Start-Sleep $wait }

$src = if (Test-Path $ini) { $ini } else { Join-Path $root 'config.example.ini' }
$text = [IO.File]::ReadAllText($src, $utf8)
$set = [ordered]@{ name = $Name; address = $Ip; port = "$Port"; password = $pass; cert = 'server.crt'; networks = ($nets -join ', ') }
foreach ($k in $set.Keys) {
    $line = "$k = $($set[$k])"
    $rx = [regex]"(?m)^[ \t]*$k[ \t]*=[^\r\n]*"
    if ($rx.IsMatch($text)) { $text = $rx.Replace($text, $line.Replace('$', '$$'), 1) } else { $text += "`r`n$line`r`n" }
}
if (Test-Path $ini) { Copy-Item $ini "$ini.bak" -Force }
if (Test-Path $crt) { Copy-Item $crt "$crt.bak" -Force }
Move-Item "$crt.new" $crt -Force
[IO.File]::WriteAllText($ini, $text, $utf8)
Write-Host ''
Write-Host "完成：$Name ($Ip)。打开 biubiu-gpn.exe 点启动就行，如果正在运行就先停止再启动。" -ForegroundColor Green
