# 查看服务器的 CPU 和内存使用率，只读取，不改任何东西。
# 用法：双击上一层的 server-status.bat，或 server-status.ps1 -Count 1（只看一次）
param([string]$Ip, [string]$User = 'root', [ValidateRange(1, 3600)][int]$Interval = 2, [int]$Count = 0)
$ErrorActionPreference = 'Stop'
$ini = Join-Path (Split-Path $PSScriptRoot) 'config.ini'
$key = Join-Path $env:USERPROFILE '.ssh\gpn_ed25519'

if (-not $Ip -and (Test-Path $ini)) {
    $m = [regex]::Match([IO.File]::ReadAllText($ini), '(?m)^\s*address\s*=[ \t]*(.*?)\s*$')
    if ($m.Success) { $Ip = $m.Groups[1].Value }
}
if ($Ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw 'config.ini 里没有正确的服务器 IP，请先运行 new-server.bat。' }
if (-not (Test-Path $key)) { throw "找不到 SSH 密钥 $key，请先运行 new-server.bat。" }

# 在服务器上运行的部分。%CPU 用两次 /proc 读数的差来算
$remote = @'
I=__INTERVAL__; N=__COUNT__; i=0
cpu() { awk '/^cpu /{printf("%.0f %.0f\n", $2+$3+$4+$5+$6+$7+$8+$9, $5+$6); exit}' /proc/stat; }
proc() { [ -n "$P" ] && sed 's/.*) //' /proc/$P/stat 2>/dev/null | awk '{print $12+$13}' || true; }
echo "$(nproc) 核 CPU，已运行 $(awk '{d=int($1/86400); h=int($1%86400/3600); print d" 天 "h" 小时"}' /proc/uptime)"
echo
while :; do
  P=$(systemctl show -p MainPID --value sing-box 2>/dev/null); [ "$P" = 0 ] && P=
  read -r t1 d1 <<< "$(cpu)"; p1=$(proc)
  sleep $I
  read -r t2 d2 <<< "$(cpu)"; p2=$(proc)
  if [ -n "$p1" ] && [ -n "$p2" ]; then
    r=$(awk '/^VmRSS/{print $2}' /proc/$P/status 2>/dev/null)
    s=$(awk -v a="$p1" -v b="$p2" -v t=$((t2-t1)) -v r="${r:-0}" 'BEGIN{printf("CPU %.1f%%  内存 %.0f MB", (t>0 ? (b-a)*100/t : 0), r/1024)}')
  else s="没有运行！"; fi
  awk -v t=$((t2-t1)) -v d=$((d2-d1)) -v s="$s" -v now="$(date +%H:%M:%S)" '
    /^MemTotal/{m=$2} /^MemAvailable/{a=$2}
    END{printf("%s   CPU %5.1f%%   内存 %5.1f%% (%.0f / %.0f MB)   sing-box: %s\n", now, (t>0 ? (t-d)*100/t : 0), (m-a)*100/m, (m-a)/1024, m/1024, s)}' /proc/meminfo || exit
  i=$((i+1)); [ "$N" -gt 0 ] && [ $i -ge "$N" ] && exit 0
done
'@
$remote = $remote.Replace('__INTERVAL__', "$Interval").Replace('__COUNT__', "$Count").Replace("`r", '')
# 用 base64 传过去，避开引号和换行的问题
$b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($remote))

Write-Host "连接 $User@$Ip ..."
if ($Count -eq 0) { Write-Host "每 $Interval 秒更新一次，按 Ctrl+C 或关掉窗口结束。（时间是服务器的时区）" }
& ssh -i $key -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 -o StrictHostKeyChecking=accept-new "$User@$Ip" "echo $b64 | base64 -d | bash"
if ($LASTEXITCODE -ne 0) { throw "连不上服务器，或连接中断（错误码 $LASTEXITCODE）。如果上面写 timed out，请到 VPS 商家的面板看服务器有没有开机。" }
