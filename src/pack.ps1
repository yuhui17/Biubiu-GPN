# build.bat 会先运行这个：把 core\ 压缩到 src\obj\，第一次还会生成 secret.key。
$ErrorActionPreference = 'Stop'
$core = Join-Path (Split-Path $PSScriptRoot) 'core'
$obj = Join-Path $PSScriptRoot 'obj'
$key = Join-Path $PSScriptRoot 'secret.key'
New-Item -ItemType Directory -Force $obj | Out-Null

if (-not (Test-Path $key)) {
    $b = New-Object byte[] 32
    $r = [Security.Cryptography.RandomNumberGenerator]::Create(); $r.GetBytes($b); $r.Dispose()
    [IO.File]::WriteAllBytes($key, $b)
    Write-Host '生成了新的 src\secret.key，请备份。丢了的话，以前发出去的 config.dat 新程序就读不了。' -ForegroundColor Yellow
}
if ((Get-Item $key).Length -ne 32) { throw 'src\secret.key 不对，应该是 32 字节。' }

$list = foreach ($name in 'sing-box.exe', 'libcronet.dll') {   # sing-box.exe 要排第一
    $from = Join-Path $core $name
    if (-not (Test-Path $from)) { throw "缺少 core\$name，下载方法见 README。" }
    $to = Join-Path $obj "$name.gz"
    if (-not (Test-Path $to) -or (Get-Item $to).LastWriteTimeUtc -ne (Get-Item $from).LastWriteTimeUtc) {
        Write-Host "压缩 $name ..."
        $in = [IO.File]::OpenRead($from); $out = [IO.File]::Create($to)
        $zip = New-Object IO.Compression.GZipStream($out, [IO.Compression.CompressionLevel]::Optimal)
        try { $in.CopyTo($zip) } finally { $zip.Dispose(); $out.Dispose(); $in.Dispose() }
        (Get-Item $to).LastWriteTimeUtc = (Get-Item $from).LastWriteTimeUtc
    }
    "$((Get-FileHash $from -Algorithm SHA256).Hash.ToLower()) $name"
}
[IO.File]::WriteAllText((Join-Path $obj 'core.txt'), ($list -join "`n"))
