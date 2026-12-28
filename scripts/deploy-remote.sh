#!/usr/bin/env bash
set -euo pipefail

: "${DOMAIN:?DOMAIN is required}"
: "${IMAGE:?IMAGE is required}"
: "${APP_PORT:?APP_PORT is required}"
: "${CERTBOT_EMAIL:?CERTBOT_EMAIL is required}"
: "${GHCR_USER:?GHCR_USER is required}"

GHCR_TOKEN="$(cat)"
if [ -z "$GHCR_TOKEN" ]; then
  echo "GHCR_TOKEN must be provided on stdin." >&2
  exit 1
fi

if [ "$(id -u)" -eq 0 ]; then
  SUDO=""
else
  if ! sudo -n true 2>/dev/null; then
    echo "SSH user $(id -un) must be root or have passwordless sudo access." >&2
    exit 1
  fi
  SUDO="sudo -n"
fi

CONTAINER_NAME="wago-plc-simulator"
DATA_VOLUME="wago-plc-simulator-data"
NGINX_CONF="/etc/nginx/conf.d/wago-plc-simulator.conf"
ACME_WEBROOT="/var/www/certbot"
CERT_DIR="/etc/letsencrypt/live/${DOMAIN}"
RENEWAL_HOOK="/etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh"

server_names_hash_bucket_size=64
while [ "$server_names_hash_bucket_size" -lt $(( ${#DOMAIN} + 32 )) ]; do
  server_names_hash_bucket_size=$((server_names_hash_bucket_size * 2))
done

DOCKER_CONFIG_DIR="$(mktemp -d)"
chmod 700 "$DOCKER_CONFIG_DIR"
cleanup() {
  $SUDO rm -rf "$DOCKER_CONFIG_DIR" >/dev/null 2>&1 || true
}
trap cleanup EXIT

reload_nginx() {
  if command -v systemctl >/dev/null 2>&1; then
    $SUDO systemctl reload nginx
  else
    $SUDO nginx -s reload
  fi
}

echo "==> Checking server prerequisites"
if ! command -v nginx >/dev/null 2>&1 || ! command -v certbot >/dev/null 2>&1 || ! command -v docker >/dev/null 2>&1 || ! command -v curl >/dev/null 2>&1; then
  if command -v apt-get >/dev/null 2>&1; then
    $SUDO env DEBIAN_FRONTEND=noninteractive apt-get update -y
    $SUDO env DEBIAN_FRONTEND=noninteractive apt-get install -y ca-certificates curl nginx certbot
  elif command -v dnf >/dev/null 2>&1; then
    $SUDO dnf install -y ca-certificates curl nginx
    $SUDO dnf install -y certbot || {
      $SUDO dnf install -y epel-release
      $SUDO dnf install -y certbot
    }
  elif command -v yum >/dev/null 2>&1; then
    $SUDO yum install -y ca-certificates curl nginx
    $SUDO yum install -y certbot || {
      $SUDO yum install -y epel-release
      $SUDO yum install -y certbot
    }
  else
    echo "Unsupported package manager. Install ca-certificates, curl, nginx, certbot, and Docker manually." >&2
    exit 1
  fi
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "==> Installing Docker"
  curl -fsSL https://get.docker.com | $SUDO sh
fi

if command -v systemctl >/dev/null 2>&1; then
  $SUDO systemctl enable --now docker
  $SUDO systemctl enable --now nginx
  $SUDO systemctl enable --now certbot.timer >/dev/null 2>&1 || true
else
  $SUDO service docker start >/dev/null 2>&1 || true
  $SUDO service nginx start >/dev/null 2>&1 || true
fi

echo "==> Opening firewall ports 80 and 443 when active"
if command -v ufw >/dev/null 2>&1; then
  ufw_status="$($SUDO ufw status 2>/dev/null || true)"
  if printf '%s\n' "$ufw_status" | grep -q "^Status: active"; then
    $SUDO ufw allow 80/tcp >/dev/null
    $SUDO ufw allow 443/tcp >/dev/null
  fi
fi
if command -v firewall-cmd >/dev/null 2>&1 && $SUDO systemctl is-active --quiet firewalld; then
  $SUDO firewall-cmd --permanent --add-service=http >/dev/null
  $SUDO firewall-cmd --permanent --add-service=https >/dev/null
  $SUDO firewall-cmd --reload >/dev/null
fi

echo "==> Deploying ${IMAGE}"
printf '%s' "$GHCR_TOKEN" | $SUDO env DOCKER_CONFIG="$DOCKER_CONFIG_DIR" docker login ghcr.io --username "$GHCR_USER" --password-stdin >/dev/null
$SUDO env DOCKER_CONFIG="$DOCKER_CONFIG_DIR" docker pull "$IMAGE"

$SUDO docker volume create "$DATA_VOLUME" >/dev/null
$SUDO docker rm -f "$CONTAINER_NAME" >/dev/null 2>&1 || true
$SUDO docker run -d \
  --name "$CONTAINER_NAME" \
  --restart unless-stopped \
  --init \
  --security-opt no-new-privileges:true \
  --log-driver json-file \
  --log-opt max-size=10m \
  --log-opt max-file=3 \
  --publish "127.0.0.1:${APP_PORT}:8080" \
  --env ASPNETCORE_ENVIRONMENT=Production \
  --env ASPNETCORE_HTTP_PORTS=8080 \
  --env ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
  --env "ConnectionStrings__Simulator=Data Source=/app/App_Data/simulator.db" \
  --volume "${DATA_VOLUME}:/app/App_Data" \
  "$IMAGE" >/dev/null

echo "==> Waiting for application on 127.0.0.1:${APP_PORT}"
app_ready=0
for _ in $(seq 1 30); do
  if curl -fsS --max-time 5 "http://127.0.0.1:${APP_PORT}/" >/dev/null 2>&1; then
    app_ready=1
    break
  fi
  sleep 2
done
if [ "$app_ready" -ne 1 ]; then
  echo "Application did not become ready. Recent container logs:" >&2
  $SUDO docker logs --tail 100 "$CONTAINER_NAME" >&2 || true
  exit 1
fi

$SUDO mkdir -p /etc/nginx/conf.d "$ACME_WEBROOT" /etc/letsencrypt/renewal-hooks/deploy

echo "==> Configuring nginx for ACME validation"
$SUDO tee "$NGINX_CONF" >/dev/null <<EOF
server_names_hash_bucket_size ${server_names_hash_bucket_size};

server {
    listen 80;
    listen [::]:80;
    server_name ${DOMAIN};

    location ^~ /.well-known/acme-challenge/ {
        root ${ACME_WEBROOT};
    }

    location / {
        proxy_pass http://127.0.0.1:${APP_PORT};
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
    }
}
EOF

$SUDO nginx -t
reload_nginx

echo "==> Installing certificate renewal hook"
$SUDO tee "$RENEWAL_HOOK" >/dev/null <<'EOF'
#!/bin/sh
if command -v systemctl >/dev/null 2>&1; then
  systemctl reload nginx
else
  service nginx reload
fi
EOF
$SUDO chmod +x "$RENEWAL_HOOK"

echo "==> Requesting Let's Encrypt certificate for ${DOMAIN}"
$SUDO certbot certonly \
  --webroot \
  --webroot-path "$ACME_WEBROOT" \
  --cert-name "$DOMAIN" \
  --domain "$DOMAIN" \
  --email "$CERTBOT_EMAIL" \
  --agree-tos \
  --no-eff-email \
  --non-interactive \
  --keep-until-expiring

if ! $SUDO test -f "${CERT_DIR}/fullchain.pem" || ! $SUDO test -f "${CERT_DIR}/privkey.pem"; then
  echo "Certificate files were not found under ${CERT_DIR}." >&2
  exit 1
fi

echo "==> Configuring nginx HTTPS reverse proxy for ${DOMAIN}"
$SUDO tee "$NGINX_CONF" >/dev/null <<EOF
server_names_hash_bucket_size ${server_names_hash_bucket_size};

server {
    listen 80;
    listen [::]:80;
    server_name ${DOMAIN};

    location ^~ /.well-known/acme-challenge/ {
        root ${ACME_WEBROOT};
    }

    location / {
        return 301 https://\$host\$request_uri;
    }
}

server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name ${DOMAIN};

    ssl_certificate ${CERT_DIR}/fullchain.pem;
    ssl_certificate_key ${CERT_DIR}/privkey.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    ssl_prefer_server_ciphers off;
    ssl_session_cache shared:wago_simulator_ssl:10m;
    ssl_session_timeout 1d;

    location / {
        proxy_pass http://127.0.0.1:${APP_PORT};
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_read_timeout 60s;
        proxy_send_timeout 60s;
    }
}
EOF

$SUDO nginx -t
reload_nginx

echo "==> Verifying HTTPS locally"
https_ready=0
for _ in $(seq 1 15); do
  if curl -fsS --max-time 5 --resolve "${DOMAIN}:443:127.0.0.1" "https://${DOMAIN}/" >/dev/null 2>&1; then
    https_ready=1
    break
  fi
  sleep 2
done
if [ "$https_ready" -ne 1 ]; then
  echo "HTTPS check failed for https://${DOMAIN}/" >&2
  curl -skI --max-time 5 --resolve "${DOMAIN}:443:127.0.0.1" "https://${DOMAIN}/" >&2 || true
  exit 1
fi

echo "Deployment finished: https://${DOMAIN}/"
