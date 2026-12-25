# biubiu GPN

个人用的游戏加速器。只有指定的游戏 IP 段走自己的 VPS，其他网络完全不受影响。主机和 VMware（NAT 模式）虚拟机里的游戏都能加速。

```
主机游戏 / 虚拟机游戏 ─┐
                       ├─ 目标 IP 在 networks 里？─ 是 → sing-box ══Hysteria2══> VPS → 游戏服务器
其他程序 ──────────────┘                          └ 否 → 原本的网络
```

## 日常使用

1. 关掉 Mudfish，退出游戏。
2. 打开 `biubiu-gpn.exe`，点**启动**，等到绿色"运行中"。
3. 登录游戏，看到"X 条走 GPN，0 条没走"就对了。
   "运行中"表示服务器真的有回应。显示红色"连不上服务器"时，看下面那行写的原因，它会一直自动重试。
4. 按 `-` 会收到右下角托盘，GPN 继续运行；点托盘图标或再双击桌面图标就会打开窗口，右键可以启动、停止或退出。
5. 点**停止**或按 `X` 关掉就恢复原样。不要用任务管理器强制结束。

看稳定性：

| 项目 | 意思 |
|---|---|
| 抖动 | 相邻两次 ping 平均差多少，越小越顺 |
| 丢包 | 曲线断开，底部有红色标记 |
| ● 稳定 | 没有丢包，抖动低于 5ms，且 95% 的 ping 比中位数高不到 12ms |
| ▲ 有些波动 | 介于两者之间 |
| ■ 不稳定 | 丢包 2% 以上，或抖动 15ms 以上，或 95% 线比中位数高 30ms 以上 |

这里测的是**电脑到 VPS** 的延迟，游戏里的延迟还要加上 VPS 到游戏服务器那一段，也就是"游戏连接"那行的"服务器到游戏"（洛杉矶 VPS 约 1.5ms）。它跟服务器负载一起更新，取最近 5 分钟的最低值，所以看得出线路变差，看不出一瞬间的卡顿。没有人在玩时不显示。

看服务器负载：窗口里"服务器"那行是 VPS 的 CPU 和内存。CPU 是两次读取之间的平均值，刚打开时的第一个数字只测 2 秒。右边可以选多久读一次，默认 1 分钟，马上生效，不用重启 GPN；其他数值写在 `config.ini` 的 `load_seconds`（10 到 3600 秒）。变红表示 CPU 或内存到了 90%，或 sing-box 没有运行。

想连续看，就双击 `server-status.bat`，每 2 秒更新一次。

## 给别人用

打开 `biubiu-manager.exe`：

- 输入朋友的名字，点**加人并打包**，会生成 `users\名字.zip`，发给他就行。他要**先解压**，再打开 `biubiu-gpn.exe`。
- 名单每分钟自动刷新，可以看谁在线。选中一个人可以**重新打包**、**停用**或**删除**。停用会让他马上断线、密码失效，但还留在名单里；删除会连名单和 `users\` 里的文件一起清掉。
- 加人、停用和删除**不会影响其他在线的人**。只有 50 个备用账号用完、又有人在线时，加人才会先问你要不要重启。
- **不要把 `biubiu-manager.exe` 发给别人**，里面有加密的钥匙。

`pack-friend.bat`（只弹一个输入框）和 `new-user.bat`（菜单）是同样功能的脚本版：

1. **加人**：输入名字，会在服务器加一个他专用的密码，并生成 `users\名字\`，里面有 `biubiu-gpn.exe` 和加密的 `config.dat`，另外打包成 `users\名字.zip`。再加一次同样的名字，密码不变，只重新生成文件。
2. **查看名单和使用情况**：谁在线、最近一次连接、7 天内用了几天、几个来源 IP。"可能分享给别人了"表示他同时在两个地方使用，或 10 分钟内在两个 IP 之间来回，只能当参考。
3. **停用某人**：他的 `config.dat` 马上失效，其他人不用换。

- 对方的窗口没有"修改配置"和服务器负载。SSH 密钥、`config.ini`、`src\secret.key` **绝对不能**发给别人。
- 加密只是让普通用户看不到。钥匙在 exe 里，懂技术的人解得开。
- 换服务器后，新服务器上没有名单，要把每个人再加一次，重新发 `config.dat`，不用重发 exe。

## 换服务器

1. 开一台 VPS：**Ubuntu 24.04、x86-64（amd64）、有 IPv4、能用 root 登录**，512MB 内存就够。机房离游戏服务器越近越好。
2. 双击 `new-server.bat`，输入新 IP 和名字。第一次会要输入 root 密码。
3. 看到绿色"完成"后，在 GPN 里停止再启动。

脚本会安装服务器端，并自动改好 `config.ini` 和 `server.crt`。旧的备份成 `.bak`，想换回去就把两个 `.bak` 一起改回原名。

如果 VPS 商家有自己的防火墙，要放行 **UDP 24443**。

## 换游戏或加 IP

1. 登录游戏，在资源监视器 → 网络 → TCP 连接里找到游戏进程的远程 IP。
2. 加到 `config.ini` 的 `networks`，用逗号分开，例如 `45.58.9.0/24, 1.2.3.0/24`。
3. 再运行一次 `new-server.bat`，一路按回车。**这步不能省**，服务器只放行安装时填的网段。
4. GPN 停止再启动。

## 文件

| 文件 | 用途 | 私密 |
|---|---|---|
| `biubiu-gpn.exe` | 主程序 | |
| `config.ini` | 所有设置，改完不用重新编译 | **是** |
| `server.crt` | 这台服务器的证书 | |
| `config.example.ini` | 配置样本 | |
| `new-server.bat` | 装新服务器，或更新网段 | |
| `server-status.bat` | 连续显示服务器的 CPU 和内存，只读取 | |
| `biubiu-manager.exe` | 管理朋友：加人并打包、看谁在用、停用 | **是** |
| `pack-friend.bat` | 输入名字，直接打包给朋友 | |
| `new-user.bat` | 加人、停用、看谁在用 | |
| `users\` | 生成好、要发给别人的文件 | **是** |
| `src\secret.key` | 加密 `config.dat` 的钥匙，要备份。丢了就要给所有人重发 exe 和 `config.dat` | **是** |
| `core\` | sing-box 1.14.10 官方 Windows 版，编译时会放进 exe，运行时不需要 | |
| `server\` | `setup-server.sh` 在 VPS 上运行，`new-server.ps1` 和 `server-status.ps1`、`users.ps1`、`make-config.ps1` 在电脑上运行，`gpn-users.py` 由 `users.ps1` 在 VPS 上调用 | |
| `src\` | 源码，`build.bat` 编译 | |
| `src\app.ico` | 程序图标，由 `icon-source.webp` 制作：64px 以上用整张图，48px 以下只用兔子脸。换图标就替换它再编译 | |
| `gpn.log` | 最近一次运行的日志 | |
| `gpn-crash.log` | 上一次意外停止时的日志 | |
| `%USERPROFILE%\.ssh\gpn_ed25519` | 登录 VPS 的密钥，不在这个文件夹 | **是** |

## 从 git 下载到新电脑

git 里只有源码和脚本。密码、证书、`src\secret.key`、日志、`core\` 和 exe 都不上传（见 `.gitignore`），所以下载后要：

1. 下载 sing-box 放进 `core\`，版本和校验码见下面"从零重装"第 3 步。
2. 把备份的 `secret.key` 放进 `src\`。没有的话会生成新的，以前发出去的 `config.dat` 就不能配新 exe。
3. 运行 `src\build.bat`，生成 `biubiu-gpn.exe` 和 `biubiu-manager.exe`。
4. 运行 `new-server.bat`，输入服务器 IP，它会自动生成 `config.ini` 和 `server.crt`。

## 出问题时

| 情况 | 做法 |
|---|---|
| 红色"连不上服务器" | 看窗口里写的原因：密码或证书不对、VPS 关机、sing-box 停了或 UDP 被挡住 |
| "刚才意外停止过，已自动重新启动" | 游戏断线的话重新登录。原因在 `gpn-crash.log`。连续停 3 次就不再自动重启 |
| 一直"正在启动" | 等 1 分钟，它会自动重试。不行就停止再启动，再不行重启电脑 |
| 有连接"没走 GPN" | 先启动 GPN，再重新登录游戏 |
| 虚拟机没加速 | VMware 网卡要设成 NAT，不能是桥接 |
| 日志有 `certificate ... not yet valid` | 电脑时间不对，同步 Windows 时间 |
| 日志有 `authentication` 或证书错误 | `config.ini` 的密码或 `server.crt` 跟服务器不配，再运行一次 `new-server.bat` |
| "服务器"那行写 SSH 连不上 | VPS 关机了，或 TCP 22 被挡住。只影响这一行，不影响加速 |
| 日志有 `timeout` | VPS 关机了，或 UDP 24443 被防火墙挡住 |

查看服务器状态：

```
ssh -i %USERPROFILE%\.ssh\gpn_ed25519 root@服务器IP "systemctl status sing-box; journalctl -u sing-box -n 30"
```

---

# 给 Claude：从零重装

以后可以在 Claude Code 里这样说：

> 读桌面 biubiu-gpn 文件夹里的 README.md，帮我重新 setup GPN。新服务器 IP 是 x.x.x.x，游戏是 xxx.exe。

## 用户需求

- 用户在马来西亚，用中文沟通。玩美服游戏，进程 `SO3DPlus_x64.exe`，服务器在洛杉矶 `45.58.9.0/24`，用 TCP 端口 1818 和 1819。
- 主机和 VMware 虚拟机（NAT）同时玩，两边都要加速。
- 只加速游戏，不能变成全局代理，也不能动 DNS。
- 要有 TCP 加速。

## 设计

| 部分 | 选择 | 原因 |
|---|---|---|
| 分流 | 按目标 IP，用 sing-box TUN 的 `route_address` | 按进程分流看不到虚拟机里的游戏。VMware NAT 的流量由主机的 `vmnat.exe` 发出，会跟随主机路由 |
| 协议 | Hysteria2，UDP 24443 | 在两端接管 TCP，丢包后不会像普通 TCP 那样大幅降速。普通 WireGuard 只转发，没有这个作用 |
| 加密 | 自签证书 `gpn.local`，客户端只信任 `server.crt` | 不需要域名 |
| 服务器 | BBR；路由只放行 `networks`，其他拒绝。`final` 必须是 `off`，因为 `ip_cidr` 规则挡不住用域名的连接 | 就算密码泄漏，也不能当公开代理用 |
| 单个 exe | `pack.ps1` 把 `core\` 压缩进 exe，`Core.cs` 解压到 `C:\ProgramData\biubiu-gpn`，每次启动前核对 SHA-256 | 只发两个文件。文件夹只有管理员能改，因为 sing-box 以管理员运行 |
| 加密配置 | `Vault.cs`，AES-256 加 HMAC。没有 `config.ini` 而有 `config.dat` 时使用 | 普通用户看不到服务器设置 |
| 多人 | 名单在 VPS 的 `/etc/sing-box/gpn.users`，`me` 是自己，密码在 `gpn.pass`。整份 `config.json` 由 `gpn-users.py` 生成 | 名单不能叫 `.json`，sing-box 会读取那个文件夹里所有的 `.json` |
| 加人、停用不重启 | 预先放 50 个备用账号，每个账号有自己的 `selector` 出口，用 `clash_api` 在 `direct` 和 `off` 之间切换 | sing-box 只在启动时读密码，重启会让所有人断线。用过的账号不会再分给别人 |
| 管理程序 | `src\manager\`，跟主程序共用 `Config.cs`、`Vault.cs`、`Core.cs`，用 SSH 调用 `gpn-users.py` | 跟发给别人的 exe 分开，别人拿不到管理功能 |
| 使用情况 | sing-box 日志（谁、何时、从哪个 IP）加 `clash_api`（现在的连接） | `clash_api` 只监听 `127.0.0.1:9090`，外面连不到 |
| 确认服务器有回应 | `TunnelProbe.cs`：每分钟经过隧道连一次 `198.51.100.1`（文档专用地址），服务器会拒绝，收到拒绝就是正常 | 虚拟网卡开了不代表连得上服务器。不会碰到游戏服务器 |
| 服务器到游戏的延迟 | 用 `ss` 读游戏现有连接的 `minrtt` | 不用另外连游戏服务器。普通的 `rtt` 会混进对方最多 40ms 的延迟确认，不准 |
| 服务器负载 | `ServerMonitor.cs` 用 `ssh.exe` 和 `gpn_ed25519` 保持一条 SSH 连接 | 服务器不用多装东西或多开端口。每次重新登录会让 1 核 VPS 的 CPU 跳高，所以不断开 |
| 程序 | C# WinForms，用 Windows 自带的 .NET Framework `csc.exe` 编译 | 不用装任何开发工具。**只支持 C# 5**，不能用 `?.`、`$""` 等语法 |

## 步骤

1. **检查线路**，先测再装：从电脑 ping VPS；再从 VPS 测到游戏服务器的 TCP 端口。游戏服务器不回应 ping。总延迟要跟 Mudfish 或直连在**同一时段**比较，线路会随时间变化 10–50ms。
2. **服务器**：`server\new-server.ps1 -Ip <IP> -Name <名字>`。它会检查 SSH 密钥、上传并运行 `setup-server.sh <端口> <网段...>`、取回密码和证书、写好 `config.ini`。
   - 密钥没授权时需要用户自己输入密码，所以让用户双击 `new-server.bat`。
   - 可以重复运行。配置没变时不会重启服务。
3. **`core\` 不见时**：从 <https://github.com/SagerNet/sing-box/releases/tag/v1.14.10> 下载 `sing-box-1.14.10-windows-amd64.zip`，核对 SHA-256 `d7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77`，把 `sing-box.exe` 和 `libcronet.dll` 放进 `core\`。
4. **编译**：先关掉程序，再运行 `src\build.bat`。
5. **验证**：
   - 启动后 `Find-NetRoute` 查游戏 IP 要走 `GPN` 网卡，查 `8.8.8.8` 要走原本的网卡。
   - `Get-NetTCPConnection` 里，`SO3DPlus_x64` 和 `vmnat` 到游戏网段的本地 IP 都要是 `172.31.250.1`。
   - `gpn.log` 没有 ERROR。

## 踩过的坑

- **启动或停止会让游戏断线**，操作前先检查有没有游戏连接，并先问用户。
- **`dns_mode` 必须是 `disabled`**。sing-box 1.14 开了 `auto_route` 后默认会接管整台电脑的 DNS。
- **不能直接杀掉 sing-box**，会残留虚拟网卡，下次启动等 15 秒后报 `Cannot create a file when that file already exists`。程序会先发 Ctrl+C 让它正常退出，碰到这个错误会自动重试最多 3 次。
- **启动前要重置"忽略 Ctrl+C"标记**，这个标记会被子进程继承。见 `Tunnel.cs`。
- **电脑时钟可能比服务器慢**，新证书会"还没生效"。`new-server.ps1` 会等到生效。
- **测试时不要碰真正的游戏**：把文件夹复制到别处，在副本的 `config.ini` 里把 `networks` 改成 `192.0.2.0/24`，再加上：

  ```
  tun_name = GPNTEST
  tun_address = 172.31.251.1/30
  ```

- **只有 IPv6 的 VPS 不能用**，游戏服务器是 IPv4。
- `new-server.ps1` 要存成 UTF-8 **带 BOM**，`setup-server.sh` 要用 LF 换行。

## 线路实测（2026-12-19 晚上，从用户家里，仅供参考）

| 线路 | 延迟 |
|---|---|
| Cloudzy 洛杉矶（现在用的） | 187–257ms，波动较大 |
| Vultr 洛杉矶 | 185–204ms，较稳 |
| Mudfish 到游戏机房 | 190–221ms，大多 191–199ms |
| 直连游戏机房 | 185–240ms |
| Vultr 东京 | 84ms，很稳 |

没试过但可能更稳：东京 VPS 直接连游戏，或东京中转到洛杉矶。
