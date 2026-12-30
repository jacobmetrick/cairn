#!/usr/bin/env bash
# pack.sh FOLDER: makes the setup files a host downloads, and the release's notes from the changelog. Checks first that every place names the same version.
# It packs what is committed. The only line it prints is version=….
set -euo pipefail
out="$(mkdir -p "$1" && cd "$1" && pwd)"
cd "$(dirname "$0")/../.."
fail() { echo "pack.sh: $*" >&2; exit 1; }

version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props)
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "Directory.Build.props has no version like 1.2.3"
awk -v v="$version" '/^## /{on = ($2 == v); next} on' CHANGELOG.md | sed -e '/./,$!d' > "$out/RELEASE-NOTES.md"
[ -s "$out/RELEASE-NOTES.md" ] || fail "CHANGELOG.md has no part '## $version'"
grep -q "releases/download/server-v$version/" deploy/README.md || fail "the guide names no download of $version"
other=$(grep -oE 'server-v[0-9]+\.[0-9]+\.[0-9]+' deploy/README.md | grep -vx "server-v$version" || true)
[ -z "$other" ] || fail "the guide names another version: $other"
grep -qF "/cairn-server:${version%%.*}}" deploy/compose.yml || fail "compose.yml names another image than cairn-server:${version%%.*}"

# From the root: in a subfolder, git archive packs only what is in both.
git -C .. archive --format=tar.gz --prefix=cairn-server/ -o "$out/cairn-server-setup.tar.gz" HEAD:server/deploy
files=$(tar -tzf - < "$out/cairn-server-setup.tar.gz")
for f in README.md compose.yml .env.example setup.sh backup.sh restore.sh caddy/Caddyfile; do
  grep -qx "cairn-server/$f" <<< "$files" || fail "$f is missing in the setup files"
done
if grep -q "^cairn-server/test" <<< "$files"; then fail "the tests are in the setup files"; fi
echo "version=$version"
