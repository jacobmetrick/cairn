"""The new Playback's replay coverage (design 12.1) from an sts2-envs env of the new world: the replay files its checks
write (checks/ of Playback's storage, checks_dirs.py: replay-*.tsv: tape, from_floor, from_record, result, steps, decisions_replayed,
checksums_compared, checksums_recorded, checksums_differing, seconds, first_divergence), from run-new-replay.ps1.

Usage: python -I parse_new_replay.py ENV_DIR[;ENV_DIR...] INVENTORY_TSV [OUT_TSV] [--map RERECORD_MAP_TSV]
Each .cairn is a re-record of an old tape (design 12.2 route A). With --map (rerecord-route-a.ps1's rerecord-map.tsv:
sha256, tape, ...) its scenario is the row the map names; without it, the inventory row of the same seed whose route is
A (the old .spgn), which fails for seeds shared by several route-A tapes. With OUT_TSV writes docs/measures/new-replay.tsv: sha256 (the inventory's), result (the
replay from the start: "clean 1009/1009", "3-divergences 400/1009", ...), tape, checksums (compared/recorded from the
start), one column per seek floor replayed (from_19, ...: the result from there; — for a floor past the tape's
end, which the seek refuses), and divergence (the first divergence from the start, or of the first seek that was not
clean). The last launch of each wins. A co-op run re-recorded from every seat (the map's rows with primary 0, the other
seats' tapes) gets one row: each result cell is the seats' results joined by "; ", the recorded seat's first, as the
old check's column; tape, checksums and divergence are the first seat's that was not clean (else the recorded seat's).
Without OUT_TSV prints the rows. Exits 1 when a replay was not clean.
"""
import csv, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # python -I leaves the script folder out
from checks_dirs import check_files

args = sys.argv[1:]
tape_map, primary = {}, {}
if '--map' in args:
    i = args.index('--map')
    for m in csv.DictReader(open(args[i + 1], encoding='utf-8'), delimiter='\t'):
        if m['tape']:
            tape_map[m['tape']] = m['sha256']
            primary[m['tape']] = m.get('primary', '1') != '0'
    del args[i:i + 2]
envs, inventory = args[0].split(';'), args[1]
inv = list(csv.DictReader(open(inventory, encoding='utf-8'), delimiter='\t'))
start, seeks, refused = {}, {}, {}
files = []
for env in envs:
    files += check_files(env, 'replay-*.tsv') + check_files(env, 'check-*.txt')
for f in sorted(files, key=os.path.basename):  # the names carry the launch time: the last launch of each wins
    with open(f, encoding='utf-8') as fh:
        if os.path.basename(f).startswith('check-'):
            # A tape refused before any replay (a co-op tape today) has a check line only: result, steps, seconds,
            # "NAME.cairn at start", reason.
            for line in fh:
                c = line.rstrip('\n').split('\t')
                if len(c) >= 5 and c[0] == 'refused' and c[3].endswith(' at start'):
                    refused[c[3][:-len(' at start')].removesuffix('.cairn')] = c[4]
            continue
        for r in csv.DictReader(fh, delimiter='\t'):
            seed = r['tape'] if tape_map else r['tape'].split('_')[0]
            if r['from_record'] and int(r['from_floor']) <= 1:
                start[seed] = r
            else:
                seeks.setdefault(seed, {})[r['from_floor']] = r
for tape, why in refused.items():
    key = tape if tape_map else tape.split('_')[0]
    if key not in start:
        start[key] = {'tape': tape, 'result': 'refused', 'steps': '-', 'first_divergence': why,
                      'checksums_compared': '0', 'checksums_recorded': '-'}
if tape_map:  # replays of tapes the map does not name (earlier runs in the same env) are not this measurement's
    start = {k: v for k, v in start.items() if k in tape_map}
    seeks = {k: v for k, v in seeks.items() if k in tape_map}
floors = sorted({f for s in seeks.values() for f in s}, key=int)
seats = []
for seed in sorted(set(start) | set(seeks)):
    if tape_map:
        match = [t for t in inv if t['sha256'] == tape_map.get(seed)]
    else:
        match = [t for t in inv if t['seed'] == seed and t['route'].startswith('A') and t['file'].endswith('.spgn')]
    if len(match) != 1:
        print(f'not clean: {seed}: {len(match)} route-A inventory rows', file=sys.stderr)
        sys.exit(1)
    s = start.get(seed)
    result = f"{s['result']} {s['steps']}" if s else '—'
    div, notes = '', []
    if s and s['result'] != 'clean':
        notes.append(f"{seed} from the start: {s['result']} {s['first_divergence']}")
        div = s['first_divergence']
    cols = []
    for fl in floors:
        r = seeks.get(seed, {}).get(fl)
        # A seek past the tape's last room (5GA605Z88E8V ends on floor 2) is refused: there is nothing to replay.
        cols.append('—' if not r or r['result'] == 'refused' else f"{r['result']} {r['steps']}")
        if r and r['result'] not in ('clean', 'refused'):
            notes.append(f"{seed} from floor {fl}: {r['result']} {r['first_divergence']}")
            div = div or f"from floor {fl}: {r['first_divergence']}"
    sums = f"{s['checksums_compared']}/{s['checksums_recorded']}" if s else '—'
    div = ' '.join(div.replace('\t', ' ').split())
    seats.append((match[0]['sha256'], primary.get(seed, True), seed, [result, s['tape'] if s else seed, sums] + cols + [div], notes))
# One row per scenario: a co-op run's seats joined, the recorded seat first.
rows, bad = [], []
by_sha = {}
for seat in seats:
    by_sha.setdefault(seat[0], []).append(seat)
for sha, group in sorted(by_sha.items(), key=lambda kv: min(s[2] for s in kv[1])):
    group.sort(key=lambda s: (not s[1], s[2]))
    first_bad = next((s for s in group if s[4]), group[0])
    cells = [s[3] for s in group]
    joined = ['; '.join(c[k] for c in cells) for k in [0] + list(range(3, 3 + len(floors)))]
    rows.append([sha, joined[0], first_bad[3][1], first_bad[3][2]] + joined[1:] + [first_bad[3][-1]])
    for s in group:
        bad += s[4]
lines = ['\t'.join(['sha256', 'result', 'tape', 'checksums'] + [f'from_{f}' for f in floors] + ['divergence'])] + ['\t'.join(r) for r in rows]
if len(args) > 2:
    with open(args[2], 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines) + '\n')
    print(f'{len(rows)} scenario(s) written to {args[2]}')
else:
    print('\n'.join(lines))
for b in bad:
    print('not clean:', b, file=sys.stderr)
sys.exit(1 if bad else 0)
