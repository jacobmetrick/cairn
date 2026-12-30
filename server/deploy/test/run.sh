#!/usr/bin/env bash
# Tests the example as a host would use it, on a computer made for it (GitHub Actions): set up, sign in, import, back up, lose everything, restore.
# It changes /etc/hosts and the trusted certificates, and deletes Docker volumes. Never run it on a computer you care about.
set -euo pipefail
[ "${CI:-}" = true ] || { echo "Only for a throwaway computer."; exit 1; }
cd "$(dirname "$0")/.."
export FIRST_USER=alice FIRST_PASSWORD="$(openssl rand -hex 12)" COMPOSE_FILE=compose.yml:test/compose.test.yml CAIRN_CONFIG="$PWD/test/config"
export CAIRN_IMAGE=cairn-server # the one just built, not the released one
echo "::add-mask::$FIRST_PASSWORD"
step() { echo; echo "== $*"; }
fail() { echo "FAILED: $*"; exit 1; }
cli() { "$CLI" "$@"; }

step "Set up"
cp .env.example .env
./setup.sh
before=$(sha256sum .env authelia/configuration.yml); ./setup.sh | grep -q "Nothing changed"; [ "$before" = "$(sha256sum .env authelia/configuration.yml)" ] || fail "setup.sh changed something the second time"
[ "$(stat -c %a .env)" = 600 ] || fail ".env can be read by others"
hash=$(sed -n "s/^    password: '\(.*\)'/\1/p" authelia/users.yml)
printf "  bob:\n    displayname: 'bob'\n    password: '%s'\n    email: 'bob@example.com'\n    groups: ['players']\n" "$hash" >> authelia/users.yml

step "Start"
mkdir -p test/certs
docker compose up -d caddy
for _ in $(seq 30); do docker compose exec -T caddy test -f /data/caddy/pki/authorities/local/root.crt && break; sleep 1; done
docker compose cp caddy:/data/caddy/pki/authorities/local/root.crt test/certs/root.crt
chmod 755 test/certs; chmod 644 test/certs/root.crt
sudo cp test/certs/root.crt /usr/local/share/ca-certificates/cairn-test.crt; sudo update-ca-certificates > /dev/null
echo "127.0.0.1 cairn.example.com auth.example.com" | sudo tee -a /etc/hosts > /dev/null
docker compose up -d --wait
cli info cairn.example.com

step "What the container may do"
[ "$(docker inspect -f '{{.Config.User}}' "$(docker compose ps -q cairn)")" = 1654 ] || fail "the server runs as root"
docker compose exec -T cairn dotnet cairn-server.dll healthy | grep -qx ok
(exec 3<> /dev/tcp/127.0.0.1/5432) 2> /dev/null && fail "the database can be reached from outside"
(exec 3<> /dev/tcp/127.0.0.1/8080) 2> /dev/null && fail "the server can be reached without the proxy"

# login USER [OTHER] ARGS...: cairn-cli login, with a scripted browser on the other side
login() {
  local user="$1" other="$2"; shift 2
  cli login cairn.example.com --no-browser "$@" > test/login.txt 2>&1 & local tool=$!
  for _ in $(seq 40); do grep -q "shows this code" test/login.txt && break; sleep 0.5; done
  (cd test && node connect.mjs "$(grep -o 'https://[^ ]*' login.txt | head -1)" "$(sed -n 's/.*shows this code: //p' login.txt)" "$user" $other)
  wait $tool; tail -1 test/login.txt
}

step "Sign in"
login bob ""
cli me | grep -q "^bob on"
if cli admin users > /dev/null 2>&1; then fail "bob is an admin"; fi
ADMIN=1 login alice bob --admin
cli me | grep -q "^alice on"
cli admin users

step "Import"
mkdir -p test/runs
cp ../../format/vectors/player-name.cairn test/runs/ # the only example without account IDs; the others hold the same recording
for i in $(seq 1 60); do printf '{"seed":"MADEUP%s","start_time":%s,"run_time":60,"ascension":%s,"win":true,"build_id":"v0.115.0","game_mode":"standard","players":[{"id":1,"character":"CHARACTER.IRONCLAD"}],"acts":[],"modifiers":[],"map_point_history":[]}' "$i" $((1765454400 + i * 3600)) $((i % 10)) > "test/runs/$i.run"; done
cli import test/runs/{1..9}.run test/runs/*.cairn

step "Public links"
address() { sed -n '/^https:/p'; }
# The first tape that can be shared: a run's only one, or one of its several, which the tool then lists.
shared=""
for run in $(cli list | grep tape | grep -o '[0-9a-f-]\{36\}$'); do
  for tape in "$run" $(cli share "$run" 2>&1 | sed -n 's/^\([0-9a-f-]\{36\}\)  .*/\1/p'); do
    shared=$(cli share "$tape" 2> /dev/null | address || true)
    [ -z "$shared" ] || break 2
  done
done
[ -n "$shared" ] || fail "no tape could be shared"
curl -fsS "$shared" -o test/shared.cairn # as a stranger, through the proxy
for file in test/runs/*.cairn; do if cmp -s "$file" test/shared.cairn; then same=1; fi; done
[ "${same:-}" = 1 ] || fail "the link gave another file"
second=$(cli share "$tape" | address); cli unshare "$second"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$second")" = 404 ] || fail "a withdrawn link still works"

step "Back up while files arrive"
cli import test/runs > test/import.txt & importing=$!
./backup.sh test/backup
wait $importing || { cat test/import.txt; fail "the import"; }
[ -z "$(docker compose exec -T postgres psql -U cairn -tAc 'select cleanup_paused_until from server_state')" ] || fail "the clean-up is still paused"
cli export test/all.zip
cli list | sort > test/before.txt; wc -l < test/before.txt
id_before=$(cli info | sed -n 's/^Server ID: *//p')

step "Restore only into an empty setup"
if ./restore.sh test/backup > test/refused.txt 2>&1; then fail "restored over existing users"; fi
grep -q "holds users already" test/refused.txt || { cat test/refused.txt; fail "another reason"; }

step "Lose everything, and restore"
docker compose stop cairn postgres; docker compose rm -f cairn postgres; docker volume rm cairn-data cairn-database
./restore.sh test/backup
[ "$id_before" != "$(cli info | sed -n 's/^Server ID: *//p')" ] || fail "the server kept its ID"
if cli me > /dev/null 2>&1; then fail "a token from the backup still works"; fi
[ "$(curl -s -o /dev/null -w '%{http_code}' "$shared")" = 404 ] || fail "a link from the backup still works"
login alice ""
cli list | sort > test/restored.txt; wc -l < test/restored.txt
[ -z "$(comm -13 test/before.txt test/restored.txt)" ] || fail "runs that weren't there before"
# Every file the restored database names is there: each run's files can be fetched.
grep -o '[0-9a-f-]\{36\}$' test/restored.txt | while read -r run; do cli get "$run" test/back > /dev/null || fail "a file of $run is missing"; done
cli import test/runs | tee test/again.txt
[ "$(cli list | wc -l)" = "$(wc -l < test/before.txt)" ] || fail "not all runs are back after importing again"

# Of the containers there are now: a new one starts with an empty log.
check_logs() {
  docker compose logs --no-color > test/logs.txt 2>&1
  if docker compose logs cairn 2>&1 | grep -E "cairn_[A-Za-z0-9_-]{20}|/s/[A-Za-z0-9_-]{22}|MADEUP|alice|bob|$FIRST_PASSWORD"; then fail "the server's log holds something it must not"; fi
  docker compose logs cairn 2>&1 | grep -E "fail:|crit:|warn:" || true
}
step "The logs"
check_logs

step "Update from the released version"
docker compose stop cairn postgres; docker compose rm -f cairn postgres; docker volume rm cairn-data cairn-database
released=ghcr.io/jacobmetrick/cairn-server:1
docker pull -q "$released"
CAIRN_IMAGE="$released" docker compose up -d --wait
cli info | head -1
login alice ""
cli import test/runs > test/import.txt || { cat test/import.txt; fail "the import into the released version"; }
cli list | sort > test/before.txt
[ "$(wc -l < test/before.txt)" -gt 60 ] || fail "the released version has too few runs"
docker compose up -d --wait # the one just built
cli info | head -1
cli me | grep -q "^alice on" || fail "the update ended the sign-in"
cli list | sort | cmp - test/before.txt || fail "the runs aren't the same after the update"
# The runs that were there already are read for the statistics. Nothing stands behind the number once all of them are.
for _ in $(seq 30); do counted=$(cli stats 'seed:madeup*' | tail -1); [ "$counted" = "60 runs counted" ] && break; sleep 1; done
[ "$counted" = "60 runs counted" ] || fail "statistics after the update: $counted"

check_logs
echo; echo "ALL OK"
