#!/usr/bin/env bash
# Restores a backup into an EMPTY setup: a new one, or after "docker compose down --volumes", which deletes everything the server stores.
# Runs that were deleted for good after the backup come back with it. Everybody has to sign in again.
set -euo pipefail
cd "$(dirname "$0")"
from="${1:?Which backup? For example: ./restore.sh backups/2027-01-31T120000Z}"
[ -f "$from/database.dump" ] && [ -d "$from/files" ] || { echo "$from is no whole backup."; exit 1; }
from="$(cd "$from" && pwd)"

docker compose stop cairn
docker compose up -d --wait postgres
sql() { docker compose exec -T postgres psql -U cairn -d cairn -tAc "$1"; }
if [ "$(sql "select to_regclass('public.users') is not null")" = t ] && [ "$(sql 'select count(*) from users')" != 0 ]; then
  echo "The database here holds users already. Restore only into an empty setup."; exit 1
fi
docker compose exec -T postgres pg_restore -U cairn -d cairn --clean --if-exists --no-owner --exit-on-error < "$from/database.dump"
docker compose create cairn # makes its volume
# As root, to give the files to the server's user. The server itself runs without such rights.
docker run --rm -v cairn-data:/data -v "$from/files:/from:ro" --entrypoint sh postgres:18 -c 'mkdir -p /data/files && cp -r /from/. /data/files/ && chown -R 1654:1654 /data'
# A new ID for the server: clients that sync start from the beginning.
docker compose run --rm -T cairn restored
docker compose up -d --wait
echo "Restored from $from. Everybody has to sign in again, and public links have ended. Block those again whom you blocked since that backup."
