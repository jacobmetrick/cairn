#!/usr/bin/env bash
# Makes the passwords and Authelia's settings, once. Run it after filling in .env. It overwrites nothing.
set -euo pipefail
cd "$(dirname "$0")"
umask 077
[ -f .env ] || { echo "Copy .env.example to .env and fill in your addresses first."; exit 1; }
set -a; . ./.env; set +a
[ ! -e authelia/configuration.yml ] || { echo "authelia/configuration.yml is there already. Nothing changed."; exit 0; }
[ -n "${CAIRN_HOST:-}" ] && [ -n "${AUTH_HOST:-}" ] || { echo "CAIRN_HOST and AUTH_HOST are needed in .env."; exit 1; }
[[ "$CAIRN_HOST$AUTH_HOST" =~ ^[A-Za-z0-9.-]+$ ]] || { echo "CAIRN_HOST and AUTH_HOST are names, without https:// or a port."; exit 1; }
domain="${AUTH_HOST#*.}"
[ "$domain" = "${CAIRN_HOST#*.}" ] || { echo "CAIRN_HOST and AUTH_HOST must be below one domain, such as cairn.my.org and auth.my.org."; exit 1; }
command -v openssl > /dev/null || { echo "openssl is needed."; exit 1; }

secret() { openssl rand -hex 32; }
# The password goes in by the environment, not as a word of the command, which other users of this computer can see.
hash_of() { SECRET="$1" docker run --rm -e SECRET --entrypoint sh authelia/authelia:4.39 -c "authelia crypto hash generate $2 --password \"\$SECRET\"" | sed -n 's/^Digest: //p'; }

user="${FIRST_USER:-}"; password="${FIRST_PASSWORD:-}"
[ -n "$user" ] || read -rp "Your user name: " user
[[ "$user" =~ ^[a-z0-9._-]+$ ]] || { echo "Please use only small letters, digits, dots, dashes and underscores."; exit 1; }
[ -n "$password" ] || { read -rsp "Your password: " password; echo; }
[ ${#password} -ge 8 ] || { echo "Please use at least 8 characters."; exit 1; }

: "${CAIRN_CLIENT_SECRET:=$(secret)}" "${POSTGRES_PASSWORD:=$(secret)}"
hash=$(hash_of "$password" argon2)
client=$(hash_of "$CAIRN_CLIENT_SECRET" "pbkdf2 --variant sha512")
[ -n "$hash" ] && [ -n "$client" ] || { echo "Authelia couldn't make the password hashes."; exit 1; }
grep -q '^POSTGRES_PASSWORD=' .env || printf '\nPOSTGRES_PASSWORD=%s\n' "$POSTGRES_PASSWORD" >> .env
grep -q '^CAIRN_CLIENT_SECRET=' .env || printf 'CAIRN_CLIENT_SECRET=%s\n' "$CAIRN_CLIENT_SECRET" >> .env
chmod 600 .env

mkdir -p authelia
cat > authelia/users.yml <<Y
# Authelia's users. For another one, make the hash with:
#   docker run --rm -it authelia/authelia:4.39 authelia crypto hash generate argon2
# Members of cairn-admins manage the Cairn Server.
users:
  $user:
    displayname: '$user'
    password: '$hash'
    email: '$user@$domain'
    groups: ['cairn-admins']
Y
cat > authelia/configuration.yml.new <<Y
server: { address: 'tcp://:9091' }
log: { level: 'info' }
identity_validation: { reset_password: { jwt_secret: '$(secret)' } }
authentication_backend: { file: { path: '/config/users.yml', watch: true } }
access_control: { default_policy: 'one_factor' }
session:
  secret: '$(secret)'
  cookies:
    - { domain: '$domain', authelia_url: 'https://$AUTH_HOST' }
storage: { encryption_key: '$(secret)', local: { path: '/config/db.sqlite3' } }
notifier: { filesystem: { filename: '/config/messages.txt' } }
identity_providers:
  oidc:
    hmac_secret: '$(secret)'
    jwks:
      - key: |
$(openssl genrsa 3072 2> /dev/null | sed 's/^/          /')
    clients:
      - client_id: 'cairn'
        client_name: 'Cairn Server'
        client_secret: '$client'
        redirect_uris: ['https://$CAIRN_HOST/signin-oidc']
        scopes: ['openid', 'profile', 'groups']
        # 'two_factor' asks for a second factor as well.
        authorization_policy: 'one_factor'
        # Cairn's own page asks before it connects anything.
        consent_mode: 'implicit'
        # ASP.NET Core, which the server is built on, sends the secret this way.
        token_endpoint_auth_method: 'client_secret_post'
Y
mv authelia/configuration.yml.new authelia/configuration.yml
echo "Done. Start everything with: docker compose up -d"
