#!/bin/bash
# biubiu GPN server: sing-box + Hysteria2 + BBR. Safe to run again.
# Usage: bash setup-server.sh PORT NETWORK [NETWORK...]
#   e.g. bash setup-server.sh 24443 45.58.9.0/24
set -euo pipefail
VER=1.14.10
SHA=b66bfef8f801b64e6c6a95f8967ee497d17b6be2f988e1a6ad00fe40cd6267e4
[ $# -ge 2 ] || { echo "usage: $0 PORT NETWORK [NETWORK...]"; exit 1; }
PORT=$1; shift
[[ $PORT =~ ^[0-9]+$ ]] || { echo "bad port: $PORT"; exit 1; }
NETS=""
for n in "$@"; do
  [[ $n =~ ^[0-9.]+/[0-9]+$ ]] || { echo "bad network: $n"; exit 1; }
  NETS="${NETS:+$NETS, }\"$n\""
done
[ "$(id -u)" = 0 ] || { echo "run as root"; exit 1; }
[ "$(dpkg --print-architecture)" = amd64 ] || { echo "this script needs an amd64 server"; exit 1; }

if [ "$(dpkg-query -W -f='${Version}' sing-box 2>/dev/null || true)" != "$VER" ]; then
  T=$(mktemp -d)
  curl -fsSL -o "$T/sb.deb" "https://github.com/SagerNet/sing-box/releases/download/v$VER/sing-box_${VER}_linux_amd64.deb"
  echo "$SHA  $T/sb.deb" | sha256sum -c -
  dpkg -i "$T/sb.deb"
  rm -rf "$T"
fi

cat > /etc/sysctl.d/90-gpn.conf <<S
net.core.default_qdisc=fq
net.ipv4.tcp_congestion_control=bbr
net.core.rmem_max=16777216
net.core.wmem_max=16777216
S
modprobe tcp_bbr || true
sysctl -q -p /etc/sysctl.d/90-gpn.conf

D=/etc/sing-box
[ -f $D/gpn.pass ] || (umask 077; openssl rand -hex 24 > $D/gpn.pass)
[ -f $D/gpn.crt ] || openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:prime256v1 -nodes -days 3650 \
  -subj "/CN=gpn.local" -addext "subjectAltName=DNS:gpn.local" -keyout $D/gpn.key -out $D/gpn.crt 2>/dev/null

(umask 077; cat > $D/config.json.new) <<C
{
  "log": {"level": "info", "timestamp": true},
  "inbounds": [{
    "type": "hysteria2", "tag": "in", "listen": "0.0.0.0", "listen_port": $PORT,
    "users": [{"name": "me", "password": "$(cat $D/gpn.pass)"}],
    "tls": {"enabled": true, "server_name": "gpn.local", "certificate_path": "$D/gpn.crt", "key_path": "$D/gpn.key"}
  }],
  "outbounds": [{"type": "direct", "tag": "direct"}],
  "route": {
    "rules": [
      {"ip_cidr": [$NETS], "action": "route", "outbound": "direct"},
      {"ip_cidr": ["0.0.0.0/0", "::/0"], "action": "reject"}
    ],
    "final": "direct"
  }
}
C
sing-box check -c $D/config.json.new
if cmp -s $D/config.json.new $D/config.json && systemctl is-active -q sing-box; then
  rm $D/config.json.new
  echo "config unchanged, not restarted"
else
  mv $D/config.json.new $D/config.json
  RESTART=1
fi
chown -R sing-box $D
chmod 600 $D/config.json $D/gpn.key $D/gpn.pass
if command -v ufw >/dev/null && ufw status | grep -q "Status: active"; then ufw allow "$PORT/udp"; fi
systemctl enable -q sing-box
[ -z "${RESTART:-}" ] || { systemctl restart sing-box; sleep 2; }
systemctl is-active -q sing-box || { journalctl -u sing-box -n 20 --no-pager; exit 1; }
ss -lunH "sport = :$PORT" | grep -q . || { echo "not listening on UDP $PORT"; exit 1; }
echo "GPN-SERVER-OK port=$PORT networks=$NETS"
