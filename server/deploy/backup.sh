#!/usr/bin/env bash
# Backs up the server while it runs, the database and the files, into backups/DATE or the folder given.
# Not in it: .env and authelia/, which hold passwords. Keep copies of those yourself, apart from this.
set -euo pipefail
cd "$(dirname "$0")"
umask 077
to="${1:-backups/$(date -u +%Y-%m-%dT%H%M%SZ)}"
[ ! -e "$to" ] || { echo "$to is there already."; exit 1; }
mkdir -p "$to"
host() { docker compose exec -T cairn dotnet cairn-server.dll "$@"; }

# In this order nothing is missing: files are written before the database names them, and none is deleted meanwhile.
host pause-cleanup 12
trap 'host resume-cleanup' EXIT
docker compose exec -T postgres pg_dump -U cairn -Fc cairn > "$to/database.part"
docker compose cp cairn:/data/files "$to/files" > /dev/null
mv "$to/database.part" "$to/database.dump" # last: a backup without it isn't whole
echo "Backed up to $to"
