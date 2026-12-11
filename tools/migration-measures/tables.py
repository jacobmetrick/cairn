"""Markdown tables for MIGRATION-MEASURES.md and SCENARIO-INVENTORY.md.

Usage: python -I tables.py INV_TSV MEASURES_DIR OUT_DIR

INV_TSV is docs/scenario-inventory.tsv; MEASURES_DIR (docs/measures) holds the old world's seek and Back results
(old-seek.tsv, old-back.tsv, old-back-loads.tsv) and, once the new world measures, its own (new-seek.tsv: tape,
floor, seconds; new-back.tsv: case, n, median_ms, p90_ms, max_ms; new-replay.tsv: sha256, result). A missing new file
leaves its column at "—". Writes one NAME.md per table into OUT_DIR.
"""
import collections, csv, os, statistics as st, sys

inv, measures, out = sys.argv[1:4]
rows = list(csv.DictReader(open(inv, encoding='utf-8'), delimiter='\t'))
os.makedirs(out, exist_ok=True)


def data(name):
    p = os.path.join(measures, name)
    return list(csv.DictReader(open(p, encoding='utf-8'), delimiter='\t')) if os.path.exists(p) else None


new_replay = {r['sha256']: r['result'] for r in (data('new-replay.tsv') or [])}


def w(name, text):
    while '|  |' in text:  # an empty cell is written "| |"
        text = text.replace('|  |', '| |')
    open(os.path.join(out, name + '.md'), 'w', encoding='utf-8', newline='\n').write(text.rstrip() + '\n')


FAMILY = {'spgn-recorder': 'Cairn Recorder 0.1 (`spgn-recorder`)', 'cairn-recorder': 'Cairn Recorder 0.4–0.5',
          'spirebird-recorder': 'Spirebird 0.8'}

# --- sizes
g = collections.defaultdict(list)
for t in rows:
    if t['file'].endswith('.spgn'):
        g[(t['build'], t['recorder'].split(' ')[0], 'with dumps' if t['dumps'] not in ('', '0') else 'lean')].append(t)
lines = ['| Build | Recorder | Kind | Tapes | Total | Median | Largest | Median per floor |', '|---|---|---|---:|---:|---:|---:|---:|']
for (b, fam, kind), v in sorted(g.items()):
    by = [int(t['bytes']) for t in v]
    pf = [int(t['bytes']) / int(t['floor']) for t in v if t['floor'] not in ('', '0')]
    lines.append(f"| {b} | {FAMILY.get(fam, fam)} | {kind} | {len(v)} | {sum(by) / 1048576:,.1f} MB | {st.median(by) / 1024:,.0f} KB | "
                 f"{max(by) / 1024:,.0f} KB | {st.median(pf) / 1024:,.1f} KB |")
w('SIZE_TABLE', '\n'.join(lines))

# --- routes
names = {'A': 'Dual-run re-record on v0.114.0 (old Playback clean)', 'B': 'v0.114.0, old Playback not clean: play again or script, and list',
         'C': 'v0.111.0 / v0.113.1, old Playback clean on its own build: old-world coverage only for now; its loader cases re-played on v0.114.0 (decided below)',
         'D': 'v0.111.0 / v0.113.1, old Playback not clean: list', 'J': 'Spire Codex journal of a run that also has a tape',
         'N': 'No old replay baseline'}
c = collections.Counter(t['route'][0] for t in rows)
lines = ['| Route | What | Tapes |', '|---|---|---:|']
for k in 'ABCDJN':
    if c[k]:
        lines.append(f'| **{k}** | {names[k]} | {c[k]} |')
lines.append(f'| | **All distinct tapes** | **{len(rows)}** |')
w('ROUTES_TABLE', '\n'.join(lines))

# --- what scenarios exercise
sc = [t for t in rows if t['route'][0] != 'J']
builds = ['v0.114.0', 'v0.113.1', 'v0.111.0']


def count(pred):
    return [sum(1 for t in sc if t['build'] == b and pred(t)) for b in builds]


def has_cover(*tags):
    return lambda t: any(x in t['covers'].split(', ') for x in tags)


items = [
    ('Scenarios (distinct tapes)', lambda t: True),
    ('Runs (distinct seeds)', None),
    ('Co-op (one tape per seat)', lambda t: 'co-op' in t['tags']),
    ('Gameplay mods (Workshop)', lambda t: bool(t['mods'])),
    ('Mod pick screens (kind 16)', lambda t: 'mod-choice' in t['tags'] or has_cover('mod-pick-screen')(t)),
    ('Mod-state digests', has_cover('mod-state-digest', 'act-start-digest')),
    ('Co-op mod net messages', has_cover('coop-mod-net')),
    ('Act transitions', has_cover('act-transition', 'alt-act')),
    ('Vintage / Midas / Hoarder', has_cover('modifier-vintage', 'modifier-midas', 'modifier-hoarder')),
    ('Cancelled actions (E18)', has_cover('action-cancelled')),
    ('Mid-run hand-off', has_cover('handoff')),
    ('Console commands', lambda t: 'console' in t['tags']),
    ('Resumes (more than one session)', lambda t: 'resume' in t['tags']),
    ('Mode: standard', lambda t: t['mode'] == 'standard'),
    ('Mode: custom (v0.111 numbering)', lambda t: t['mode'] == 'custom'),
    ('Mode: daily', lambda t: t['mode'] == 'daily'),
    ('Mode: blitz', lambda t: t['mode'] == 'blitz'),
    ('Mode: dread', lambda t: t['mode'] == 'dread'),
    ('Base-game modifiers', lambda t: bool(t['modifiers'])),
    ('Victories', lambda t: t['result'].lower() == 'victory'),
    ('Take over / branch', has_cover('takeover', 'takeover-branch')),
    ('Combat-loader cases (manifest `loader-*` tags)', lambda t: any(x.startswith(('loader-', 'relic-')) for x in t['covers'].split(', '))),
    ('First-run popups / fresh or locked profile', has_cover('ftue', 'first-run', 'fresh-profile', 'locked-epochs')),
    ('Attention / offers', has_cover('attention')),
    ('Shops', lambda t: 'shop' in t['tags']),
]
lines = ['| What | v0.114.0 | v0.113.1 | v0.111.0 |', '|---|---:|---:|---:|']
for name, pred in items:
    if pred is None:
        v = [len({t['seed'] for t in sc if t['build'] == b}) for b in builds]
    else:
        v = count(pred)
    lines.append(f'| {name} | ' + ' | '.join(str(x) for x in v) + ' |')
chars = collections.Counter()
for t in sc:
    if t['build'] == 'v0.114.0':
        for ch in set(t['characters'].replace('+', ',').split(',')):
            if ch:
                chars[ch] += 1
lines.append('')
lines.append('Characters on v0.114.0 (scenarios with that character in the party): ' +
             ', '.join(f'{k} {v}' for k, v in chars.most_common()) + '.')
w('INV_COVERAGE_TABLE', '\n'.join(lines))

# --- not clean
lines = ['| Route | Tape | Build | Old result | Why (regression manifest) |', '|---|---|---|---|---|']
for t in sorted(sc, key=lambda t: (t['route'][0], t['build'], t['file'])):
    if t['route'][0] in 'BD':
        lines.append(f"| {t['route'][0]} | `{t['file']}` | {t['build']} | {t['old_replay']} | WHY:{t['manifest_ids'].split(', ')[0]} |")
w('NOT_CLEAN_TABLE', '\n'.join(lines))

# --- replay coverage per build and recorder
lines = ['| Build | Scenarios | Old: replayed clean | Old: not clean | Steps in the clean replays | Checksums in the clean replays | New: replayed clean |',
         '|---|---:|---:|---:|---:|---:|---:|']
tot = [0, 0, 0, 0, 0]
tot_new = 0


def new_clean(v):
    n = sum(1 for t in v if new_replay.get(t['sha256'], '').split(' ')[0] in ('clean', 'taken-over'))
    return f'{n}' if new_replay else '—'


for b in builds:
    v = [t for t in sc if t['build'] == b and t['old_replay']]
    clean = [t for t in v if all(x.split()[0] in ('clean', 'taken-over') for x in t['old_replay'].split('; '))]
    steps = sum(int(t['old_replay'].split('; ')[0].split()[1].split('/')[1]) for t in clean
                if '/' in t['old_replay'].split('; ')[0])
    sums = 0
    for t in clean:
        k = dict(x.split('=') for x in t['kinds'].split()) if t['kinds'] else {}
        sums += int(k.get('Checksum', 0))
    lines.append(f'| {b} | {len(v)} | {len(clean)} | {len(v) - len(clean)} | {steps:,} | {sums:,} | {new_clean(v)} |')
    for i, x in enumerate([len(v), len(clean), len(v) - len(clean), steps, sums]):
        tot[i] += x
allv = [t for t in sc if t['build'] in builds and t['old_replay']]
nc = new_clean(allv)
lines.append(f'| **All** | **{tot[0]}** | **{tot[1]}** | **{tot[2]}** | **{tot[3]:,}** | **{tot[4]:,}** | ' +
             (f'**{nc}**' if nc != '—' else nc) + ' |')
w('COVERAGE_TABLE', '\n'.join(lines))

# --- seek to a room (old-seek.tsv; new-seek.tsv once the new Playback seeks)
SEEK_ORDER = ['N5WQALPVD6BR', '7X40QM2N7HKV', 'ER0ZY92QYFGU', 'LHDBKP9JATAT', 'L865GRZWSP5A', '0VSKKWZQY9D2']
# The first replay of each launch pays the game's asset warm-up: shown, but left out of the medians.
SEEK_FIRST = {'0VSKKWZQY9D2'}
seek = data('old-seek.tsv') or []
new_seek = collections.defaultdict(dict)
for r in data('new-seek.tsv') or []:
    new_seek[r['tape'][:12]][r['floor']] = float(r['seconds'])
FLOORS = ['19', '30', '46', 'last']


def num(x):
    return f'{round(x, 2):g}'


by_tape = collections.defaultdict(lambda: collections.defaultdict(dict))
lastf = {}
for r in seek:
    seed = r['tape'][:12]
    by_tape[seed][r['method']][r['floor']] = (float(r['seconds']), r['mark'])
    if r['last_floor']:
        lastf[seed] = r['last_floor']
seeds = [s for s in SEEK_ORDER if s in by_tape] + sorted(s for s in by_tape if s not in SEEK_ORDER)


def cell(d, floors):
    got = [f'{d[f][0]:.1f}{d[f][1]}' for f in floors if f in d]
    return (' / '.join(got) + ' s') if got else '—'


lines = ['| Scenario | Floors | Old: fast-forward (cold) | Old: kept game save (warm) | Old: simulator save | New: checkpoint (cold) |',
         '|---|---|---:|---:|---:|---:|']
med = collections.defaultdict(list)
for seed in seeds:
    d = by_tape[seed]
    label = seed + (' (first of each launch)' if seed in SEEK_FIRST else '')
    floors = f"19 / 30 / 46 / last ({lastf.get(seed, '?')})"
    nd = {f: (v, '') for f, v in new_seek.get(seed, {}).items()}
    lines.append(f"| {label} | {floors} | {cell(d['cold'], FLOORS)} | {cell(d['warm'], FLOORS)} | {cell(d['sim'], FLOORS)} | "
                 f"{cell(nd, FLOORS)} |")
    if seed not in SEEK_FIRST:
        for m in ('cold', 'warm', 'sim'):
            med[m] += [v for v, _ in d[m].values()]
        med['new'] += list(new_seek.get(seed, {}).values())


def medcell(v):
    return f'**{num(st.median(v))} s** (max {num(max(v))})' if v else '—'


left = ', '.join(s[:4] for s in sorted(SEEK_FIRST & set(seeds)))
lines.append(f"| **Median**{f' ({left} left out)' if left else ''} | | {medcell(med['cold'])} | {medcell(med['warm'])} | "
             f"{medcell(med['sim'])} | {medcell(med['new'])} |")
w('SEEK_TABLE', '\n'.join(lines))

# --- Back time (old-back.tsv, old-back-loads.tsv; new-back.tsv once the new Playback steps back)
# Paths of design 11.4, each with the old sweep cases that measure it: (case in old-back.tsv, where, old only).
BACK_PATHS = [
    ('Fight copy written back (inside the current fight)', [
        ('fight copy (stepback-rooms, in-fight)', 'stepback-rooms in-fight'),
        ('fight copy, after the load into the fight (stepback-rooms, rewards)', 'stepback-rooms rewards, after the load into the fight'),
        ('fight copy (back-cases)', 'back-cases')]),
    ("Room copy: a won fight's reward screen", [
        ("room copy: a won fight's reward screen (stepback-rooms, rewards)", 'stepback-rooms rewards'),
        ("room copy: a won fight's reward screen (back-cases)", 'back-cases')]),
    ('Room copy: event (Neow and ancients included)', [
        ('room copy: event (back-cases)', 'back-cases'),
        ('room copy: event (back-more)', 'back-more (Crystal Sphere, its open screen closed first)')]),
    ('Event copy written back over its fight', [
        ('event copy written back over its fight (back-more)', 'back-more (Battleworn Dummy)')]),
    ("Fight's first copy, then the game replays to the target", [
        ("fight's first copy, then the game replays to the target (stepback-rooms, in-fight)", 'stepback-rooms in-fight'),
        ("fight's first copy, then the game replays to the target (stepback-rooms, rewards)", 'stepback-rooms rewards'),
        ("fight's first copy, then the game replays to the target (back-cases)", 'back-cases (`ten-backs`)')]),
    ("Room load landing without a fight to replay (an earlier room, the previous floor's reward screen, an act boundary, an event's earlier option)", [
        ('room load, landing without a fight to replay (back-cases)', 'back-cases'),
        ('room load, landing without a fight to replay (back-more)', 'back-more')]),
    ("From a fight's reward screen into the fight: room load, then the fight replayed in the game", [
        ('room load, then the fight replayed in the game (stepback-rooms, rewards)', 'stepback-rooms rewards'),
        ("room load, then the engine's state for the fight (stepback-rooms, rewards)", "stepback-rooms rewards, the fight's state from the engine instead (old only)")]),
    ('Room load into a fight with no copy (a choice paused inside an action, a fight entered by a load), then the game', [
        ('room load, then the fight replayed in the game (stepback-rooms, in-fight)', 'stepback-rooms in-fight'),
        ("room load, then the engine's state for the fight (stepback-rooms, in-fight)", "stepback-rooms in-fight, the fight's state from the engine (old only)"),
        ("room load, then the engine's state for the fight (back-cases)", "back-cases, the fight's state from the engine (old only)")]),
]
back = {r['case']: r for r in data('old-back.tsv') or []}
new_back = {r['case']: r for r in data('new-back.tsv') or []}


def ms(x):
    x = float(x)
    return f'{x:.0f} ms' if x < 1000 else f'{x / 1000:.2f} s'


lines = ['| Path (design 11.4) | Where measured | Backs | Old median | Old p90 | Old max | New |', '|---|---|---:|---:|---:|---:|---:|']
used = set()
for path, cases in BACK_PATHS:
    first = True
    for case, where in cases:
        r = back.get(case)
        if not r:
            continue
        used.add(case)
        n = int(r['n'])
        p90 = ms(r['p90_ms']) if n > 3 else ''
        mx = ms(r['max_ms']) if n > 1 else ''
        if 'engine' in case:
            new = 'n/a'  # the new mods have no engine (design 11.1)
        elif case in new_back:
            new = ms(new_back[case]['median_ms'])
        else:
            new = '—'
        lines.append(f"| {path if first else ''} | {where} | {n} | {ms(r['median_ms'])} | {p90} | {mx} | {new} |")
        first = False
for case in sorted(set(back) - used):  # a case no path names yet: shown, so it is not lost
    r = back[case]
    lines.append(f"| (unmapped) | {case} | {r['n']} | {ms(r['median_ms'])} | {ms(r['p90_ms'])} | {ms(r['max_ms'])} | — |")
w('BACK_TABLE', '\n'.join(lines))

# --- how many Backs needed a room load
loads = {r['sweep']: r for r in data('old-back-loads.tsv') or []}
parts = []
for name in ('back-cases', 'back-more'):
    if name in loads:
        t = f"{name} {loads[name]['room_loads']} of {loads[name]['backs']}"
        parts.append(f'**{t}**' if name == 'back-cases' else t)
step = []
for p in ('in-fight', 'rewards'):
    tot_p = sum(int(r['n']) for c, r in back.items() if c.endswith(f'(stepback-rooms, {p})'))
    eng = sum(int(r['n']) for c, r in back.items() if c.endswith(f'(stepback-rooms, {p})') and c.startswith("room load, then the engine"))
    game = sum(int(r['n']) for c, r in back.items() if c.endswith(f'(stepback-rooms, {p})') and c.startswith('room load, then the fight replayed'))
    step.append((p, eng + game, tot_p, eng, game))
(p1, l1, t1, e1, g1), (p2, l2, t2, e2, g2) = step
text = (f"Backs that needed a room load: {', '.join(parts)}, stepback-rooms {p1} {l1} of {t1} ({e1} with\n"
        f"the engine's state, {g1} replayed in the game) and {p2} {l2} of {t2} ({e2} engine, {g2} game). Every other Back was a copy\n"
        f"written back (or a copy plus an in-game replay inside the fight).")
w('BACK_LOADS', text)
print('ok')
