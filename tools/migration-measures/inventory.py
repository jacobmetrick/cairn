"""Scenario inventory (design 12.2): one row per distinct tape, from the git-ignored copies in tapes/.

Usage: python -I inventory.py TAPES_DIR MANIFEST SOLOMON_REPLAYS_MD SPGN_INFO OUT_TSV
"""
import collections, hashlib, json, os, re, subprocess, sys

tapes_dir, manifest_path, replays_md, spgn_info, out_tsv = sys.argv[1:6]

SOURCE_NAMES = {
    'cairn-tapes-recorder': 'cairn-tapes/recorder', 'cairn-tapes-spirebird': 'cairn-tapes/spirebird',
    'played-tapes': 'sts2-envs/played-tapes', 'synthetic-tapes': 'sts2-envs/synthetic-tapes',
    'old-playback-tapes': 'cairn-old-spgn/playback/tapes', 'old-recorder-tapes': 'cairn-old-spgn/recorder/tapes',
}
INFRA = re.compile(r'^(SpgnRecorder|SpgnReplay|CairnRecorder|CairnPlayback|BaseLib|BaseLibCompatibilityHelper|SpireCodex|'
                   r'spirebird_stats|SpirebirdStats|spirebird_recorder|spirebird-reset-policy)$', re.I)


def source_of(rel):
    parts = rel.replace('\\', '/').split('/')
    if parts[0] == 'regression':
        if parts[1] == 'sweeps':
            return 'regression/sweeps/' + parts[2]
        if parts[1] == 'groups':
            return 'regression/groups/' + parts[2]
        return 'regression/' + parts[1]
    if parts[0] == 'smoke-tapes':
        return 'sts2-envs/smoke-tapes/' + parts[1]
    return SOURCE_NAMES.get(parts[0], parts[0])


files = []
for root, _, names in os.walk(tapes_dir):
    for n in names:
        if n.endswith('.spgn') or (n.endswith('.jsonl') and 'inventory' not in n) or n.endswith('.journal'):
            files.append(os.path.join(root, n))

by_hash = collections.OrderedDict()
for f in sorted(files):
    h = hashlib.sha256(open(f, 'rb').read()).hexdigest()
    by_hash.setdefault(h, []).append(f)


def info(path):
    try:
        out = subprocess.run([spgn_info, path], capture_output=True, text=True, timeout=120, encoding='utf-8',
                             errors='replace')
    except subprocess.TimeoutExpired:
        return {'error': 'timeout'}
    text = out.stdout + out.stderr
    d = {}
    m = re.search(r'^Seed (\S+)\s+(v[\d.]+)\s+\(\S*\)\s+result (\S+)\s+floor (\S+)\s+crc (\S+)', text, re.M)
    if m:
        d.update(seed=m[1], build=m[2], result=m[3], floor=m[4], crc=m[5])
    m = re.search(r'^Recorder (.+?)\s+read as', text, re.M)
    if m:
        d['recorder'] = m[1]
    m = re.search(r'^Characters (\S*)\s+A(\d+)\s+mode (\S+)\s+modifiers \[(.*?)\]', text, re.M)
    if m:
        d.update(characters=m[1], ascension=m[2], mode=m[3], modifiers=m[4])
    m = re.search(r'^Mods (.*?)\s+model hash', text, re.M)
    if m:
        mods = [x.strip() for x in m[1].split(',') if x.strip()]
        d['mods'] = [x for x in mods if not INFRA.match(x.split(' ')[0])]
    m = re.search(r'^Records (\d+): (.*)$', text, re.M)
    if m:
        d['records'] = m[1]
        kinds = dict(re.findall(r'(\w+) (\d+)', m[2]))
        d['kinds'] = kinds
    m = re.search(r'^Dumps (\d+)', text, re.M)
    if m:
        d['dumps'] = m[1]
    m = re.search(r'sessions (\d+)', text)
    if m:
        d['sessions'] = m[1]
    d['players'] = len(re.findall(r'^Player p\d+:', text, re.M)) or 1
    m = re.search(r'^Spire Codex journal v(\d+): seed (\S+)\s+(v[\d.]+)\s+\(\S*\)\s+(\S+) A(\d+) (\S+)\s+result (\S+)', text, re.M)
    if m:
        d.update(seed=m[2], build=m[3], characters=m[4], ascension=m[5], mode=m[6], result=m[7], recorder='spire-codex v' + m[1])
    if 'co-op journals replay through' in text or '2-player' in text:
        d['players'] = 2
        d.setdefault('note', 'co-op Spire Codex journal')
    if not d.get('seed'):
        d['error'] = text.strip().splitlines()[0][:120] if text.strip() else 'no output'
    return d


manifest = json.load(open(manifest_path, encoding='utf-8'))
man_by_file = {}
for e in manifest['entries']:
    man_by_file.setdefault(os.path.normpath(os.path.join(tapes_dir, 'regression', e['file'])).lower(), []).append(e)

# The last full regression (solomon 48712105161, cairn 1031f1b): one row per seat.
sol = collections.defaultdict(list)
for line in open(replays_md, encoding='utf-8'):
    c = [x.strip() for x in line.strip().strip('|').split(' | ')]
    if len(c) < 5:
        continue
    eid = re.sub(r' \(as player \d+\)$', '', c[0])
    sol[eid].append({'seat': c[0], 'expected': c[2], 'got': c[3], 'verdict': c[4]})


# Checks run for this inventory (old Playback 0.9.119, Windows) on tapes the regression does not replay.
extra = collections.defaultdict(list)
for f in sys.argv[6:]:
    for line in open(f, encoding='utf-8-sig'):
        c = line.rstrip('\r\n').split('\t')
        if len(c) >= 4 and re.match(r'^(clean|\d+-divergences|stuck|refused|taken-over|stalled)$', c[0]):
            extra[re.sub(r' \(.*\)$', '', c[3])].append(f'{c[0]} {c[1]}')


def got_short(g):
    m = re.match(r'(clean|\d+-divergences|stuck|refused|taken-over)\s+(\S+)', g)
    return f'{m[1]} {m[2]}' if m else g.split(' (')[0]


rows = []
for h, paths in by_hash.items():
    rels = [os.path.relpath(p, tapes_dir).replace('\\', '/') for p in paths]
    d = info(paths[0])
    entries = [e for p in paths for e in man_by_file.get(os.path.normpath(p).lower(), [])]
    ids = sorted({e['id'] for e in entries})
    covers = sorted({c for e in entries for c in e.get('covers', []) if not c.startswith('used-by-')})
    expect = sorted({f"{e['expect'].get('game')} {e['expect'].get('steps', '')}".strip() for e in entries})
    seats = [s for i in ids for s in sol.get(i, [])]
    got = sorted({got_short(s['got']) for s in seats})
    name = os.path.basename(paths[0])
    if name in extra:  # this inventory's own check (Playback 0.9.119, Windows) replaces the regression's result
        got = sorted(set(extra[name]))
        if seats and got != sorted({got_short(x['got']) for x in seats}):
            d['note'] = 'solomon 48712105161 (Linux): ' + '; '.join(sorted({got_short(x['got']) for x in seats}))
    kinds = d.get('kinds', {})
    tags = []
    if int(d.get('players', 1)) > 1:
        tags.append('co-op')
    if d.get('mods'):
        tags.append('mods')
    for k, t in (('NetMessage', 'net-messages'), ('Session', 'resume'), ('ShopBuy', 'shop'), ('RestOption', 'rest')):
        if k in kinds:
            tags.append(t)
    if int(d.get('sessions', '1') or 1) > 1:
        tags.append('resume')
    name = os.path.basename(paths[0])
    if re.search(r'takeover|_abandoned', name) and 'takeover' in ' '.join(rels):
        tags.append('branch')
    if 'ConsoleCommand' in kinds:
        tags.append('console')
    if 'ModChoice' in kinds:
        tags.append('mod-choice')
    if not d.get('seed'):
        d['seed'] = re.split(r'[-_]', name)[0]
        if entries:
            e0 = entries[0]
            d['build'] = 'v' + e0.get('game', '')
            d['characters'] = e0.get('character', '')
            d['mode'] = e0.get('mode', '')
            d['players'] = 2
    mode = d.get('mode', '')
    if mode.isdigit():
        names = (['none', 'standard', 'daily', 'custom'] if d.get('build') == 'v0.111.0'
                 else ['none', 'standard', 'daily', 'dread', 'blitz'])
        mode = names[int(mode)] if int(mode) < len(names) else mode
    d['mode'] = mode.lower()
    rows.append({
        'sha256': h[:16], 'file': name, 'seed': d.get('seed', ''), 'build': d.get('build', ''),
        'recorder': d.get('recorder', ''), 'characters': d.get('characters', '').replace('CHARACTER.', ''),
        'players': str(d.get('players', '')), 'mode': d.get('mode', ''), 'ascension': d.get('ascension', ''),
        'modifiers': d.get('modifiers', '').replace('MODIFIER.', ''), 'mods': ', '.join(d.get('mods', [])),
        'result': d.get('result', ''), 'floor': d.get('floor', ''), 'records': d.get('records', ''),
        'sessions': d.get('sessions', ''), 'crc': d.get('crc', ''), 'tags': ', '.join(sorted(set(tags))),
        'sources': ', '.join(sorted({source_of(r) for r in rels})), 'manifest_ids': ', '.join(ids),
        'covers': ', '.join(covers), 'old_expect': '; '.join(expect), 'old_replay': '; '.join(got),
        'note': d.get('note', '') or d.get('error', ''), 'copies': str(len(paths)), 'bytes': str(os.path.getsize(paths[0])), 'dumps': d.get('dumps', ''),
        'kinds': ' '.join(f'{k}={v}' for k, v in kinds.items()),
    })

# Route to a .cairn (design 12.2), per distinct tape.
seeds_with_tape = {r['seed'] for r in rows if r['file'].endswith('.spgn')}
for r in rows:
    parts = [x.split()[0] for x in r['old_replay'].split('; ')] if r['old_replay'] else []
    clean = bool(parts) and all(p in ('clean', 'taken-over') for p in parts)
    journal = r['file'].endswith('.jsonl')
    if journal and not r['manifest_ids'] and r['seed'] in seeds_with_tape:
        route = 'J: journal of a run that has a tape (journal-import test input, not a scenario of its own)'
    elif journal and not r['manifest_ids']:
        route = 'J: journal only (unit-test input); no old replay baseline'
    elif not parts:
        route = 'N: no old replay baseline yet'
    elif r['build'] == 'v0.114.0' and clean:
        route = 'A: dual-run re-record on v0.114.0'
    elif r['build'] == 'v0.114.0':
        route = 'B: v0.114.0, old replay not clean: play again or script, and list'
    elif clean:
        route = f"C: {r['build']}, old replay clean: needs that build in the new world"
    else:
        route = f"D: {r['build']}, old replay not clean: list (old world could not replay it either)"
    r['route'] = route

cols = list(rows[0].keys())
with open(out_tsv, 'w', encoding='utf-8', newline='\n') as f:
    f.write('\t'.join(cols) + '\n')
    for r in rows:
        f.write('\t'.join(r[c].replace('\t', ' ') for c in cols) + '\n')
print(f'{len(files)} files, {len(rows)} distinct tapes')
