# 管理谁可以用这台服务器：每人一个密码，可以单独停用，也能看谁在用。
# 用法：双击上一层的 new-user.bat（菜单）或 pack-friend.bat（只弹一个输入框，加人并打包），
# 或 users.ps1 -Action add|usage|remove [-User 小明] [-Yes] [-Gui]
param([ValidateSet('', 'add', 'usage', 'remove')][string]$Action = '', [string]$User, [switch]$Yes, [switch]$Gui)
$ErrorActionPreference = 'Stop'
if ($Gui) {
    Add-Type -AssemblyName Microsoft.VisualBasic, System.Windows.Forms
    function Show-Box($text, $buttons, $icon) { [Windows.Forms.MessageBox]::Show((New-Object Windows.Forms.Form -Property @{ TopMost = $true }), $text, 'biubiu GPN', $buttons, $icon, 'Button2') }
}
trap { if ($Gui) { [void](Show-Box $_.Exception.Message 'OK' 'Error'); exit 1 }; break }
$ini = Join-Path (Split-Path $PSScriptRoot) 'config.ini'
$key = Join-Path $env:USERPROFILE '.ssh\gpn_ed25519'
$m = if (Test-Path $ini) { [regex]::Match([IO.File]::ReadAllText($ini), '(?m)^\s*address\s*=[ \t]*(\d{1,3}(\.\d{1,3}){3})\s*$') }
if (-not $m -or -not $m.Success -or -not (Test-Path $key)) { throw '还没设置服务器，请先运行 new-server.bat。' }
$target = "root@$($m.Groups[1].Value)"

function Invoke-Server($what) {
    $out = & ssh -i $key -o BatchMode=yes -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new $target "python3 /root/gpn-users.py $what"
    if ($LASTEXITCODE -ne 0) { throw "服务器没有完成（错误码 $LASTEXITCODE）。如果上面写 No such file，请先运行一次 new-server.bat。" }
    $out | Select-Object -Last 1 | ConvertFrom-Json
}
function Get-Usage { Invoke-Server "usage $([int][TimeZoneInfo]::Local.GetUtcOffset([DateTime]::Now).TotalSeconds)" }
function Show-Usage {
    $u = Get-Usage
    $rows = foreach ($p in $u.users) {
        $last = if ($p.last) { [DateTimeOffset]::FromUnixTimeSeconds($p.last).LocalDateTime.ToString('MM-dd HH:mm') } else { '没用过' }
        [pscustomobject][ordered]@{
            '名字' = $(if ($p.name -eq 'me') { 'me（你自己）' } elseif ($p.name -eq '?') { '（认不出）' } elseif ($p.removed) { "$($p.name)（已停用）" } else { $p.name })
            '现在' = $(if (-not $u.online_known) { '不知道' } elseif ($p.connections) { "在线，$($p.connections) 条连接" } else { '离线' })
            '最近一次连接' = $last; '7天内用了' = "$($p.days) 天"; '来源IP' = "$($p.ips) 个"
            '注意' = $(if ($p.shared) { '同时从不同 IP 使用，可能分享给别人了' } else { '' })
        }
    }
    $rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
}
# 只有备用账号用完时，加人才要重启 sing-box；有人在线就先问
function Confirm-Restart($name) {
    if ($Yes) { return $true }
    $r = Get-Usage; $u = $r.users
    if ($r.spare) { return $true }
    $n = @($u | Where-Object { $_.connections }).Count
    $listed = @($u | Where-Object { $_.name -ceq $name -and -not $_.removed }).Count -gt 0
    if ($n -eq 0 -or $listed) { return $true }
    $ask = "现在有 $n 个人在线，继续会让他们断线几秒，游戏可能要重新登录。继续吗？"
    if ($Gui) { return (Show-Box $ask 'YesNo' 'Warning') -eq 'Yes' }
    (Read-Host "$ask(y/N)") -match '^\s*[yY]'
}
function Read-Name($ask) {
    $n = if ($User) { $User.Trim() } else { (Read-Host $ask).Trim() }
    if (-not $n -or $n.Length -gt 30 -or $n -eq 'me' -or $n -match '[\[\]\x00-\x1f]|^\.|\.$' -or $n.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) {
        throw '名字要 1 到 30 个字，不能是 me，不能有 [ ] \ / : * ? " < > |，也不能以点开头或结尾。'
    }
    $n
}
function ConvertTo-B64($n) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($n)) }

function Add-Person {
    if ($Gui -and -not $User) {
        $script:User = [Microsoft.VisualBasic.Interaction]::InputBox('朋友的名字：', 'biubiu GPN 打包')
        if (-not $User.Trim()) { return } # 按了取消
    }
    $n = Read-Name '加谁（名字，已经有的人会重新生成文件）'
    Write-Host "正在为 $n 打包 ..."
    if (-not (Confirm-Restart $n)) { return }
    $r = Invoke-Server "add $(ConvertTo-B64 $n)"
    if (-not $r.new) { Write-Host "$n 本来就在名单里，密码不变，重新生成文件。" }
    & (Join-Path $PSScriptRoot 'make-config.ps1') -User $n -Password $r.password
    $dir = Join-Path (Split-Path $PSScriptRoot) "users\$n"
    Compress-Archive -LiteralPath "$dir\biubiu-gpn.exe", "$dir\config.dat" -DestinationPath "$dir.zip" -Force
    Write-Host "把 users\$n.zip 发给他就行。要先解压，再打开 biubiu-gpn.exe。" -ForegroundColor Green
    if ($Gui) { & explorer.exe "/select,`"$dir.zip`"" }
}
function Remove-Person {
    $n = Read-Name '停用谁（名字）'
    $r = Invoke-Server "remove $(ConvertTo-B64 $n)"
    if ($r.removed) { Write-Host "已停用 $n，他的 config.dat 不能再用了。" -ForegroundColor Green } else { Write-Host "名单里没有 $n。" -ForegroundColor Yellow }
}

if ($Action) { switch ($Action) { 'add' { Add-Person } 'usage' { Show-Usage } 'remove' { Remove-Person } }; return }
while ($true) {
    Write-Host "`n1. 加人`n2. 查看名单和使用情况`n3. 停用某人`n0. 退出"
    try { switch ((Read-Host '选哪个').Trim()) { '1' { Add-Person } '2' { Show-Usage } '3' { Remove-Person } '0' { return } } }
    catch { Write-Host $_.Exception.Message -ForegroundColor Red }
}
