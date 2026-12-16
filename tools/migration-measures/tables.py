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
# Old tapes the old Playback reloaded at a resume in the dual run (old_resume_reloads.py), by file stem.
old_reloads = {r['stem'] for r in (data('old-resume-reloads.tsv') or [])}


def seats_clean(cell):
    """Every seat's result of a cell ("clean 342/342; clean 350/350" for a co-op run) is clean (or — : not replayed)."""
    return all(x.split(' ')[0] in ('clean', 'taken-over', '—') for x in cell.split('; '))


# The old Playback's replay of each old tape in the dual run that re-recorded it (new-rerecord.tsv old_check): what the
# recorded seat's .cairn holds. The inventory's old_replay is an older build's.
dual_old = {r['sha256']: r['old_check'] for r in (data('new-rerecord.tsv') or []) if r.get('old_check')}


def same_steps(new, old):
    """The recorded seat's .cairn has at least as many steps as the old replay it recorded (the first seat of each): from
    Recorder 1.22.0 on a chest's opening and one closed without a pick are steps of their own. A co-op run's
    other seats are not compared: the old Playback watched the old tape as that seat with a script of its own, while the
    seat's .cairn holds what that replay recorded."""
    n, o = total_steps(new), total_steps(old)
    return bool(n) and bool(o) and int(n) >= int(o)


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


def total_steps(result):
    """The total of "clean 845/845" (the first seat's, for a co-op "a; b"); None when there is none."""
    x = result.split('; ')[0].split(' ')
    return x[1].split('/')[1] if len(x) > 1 and '/' in x[1] else None


def new_clean(v):
    # Clean, and as long as the old Playback's replay of the old tape: a re-record that lost steps (a pick it does not
    # record yet) replays "clean" over fewer steps.
    # A co-op run counts when every seat's tape replays clean.
    n = sum(1 for t in v if new_replay.get(t['sha256'], '—') != '—' and seats_clean(new_replay[t['sha256']])
            and same_steps(new_replay[t['sha256']], dual_old.get(t['sha256']) or t['old_replay']))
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

# --- the new Recorder's tapes (new-rerecord.tsv, by rerecord-route-a.ps1: the route-A dual-run re-records)
rr = [r for r in (data('new-rerecord.tsv') or []) if r['tape'] and r['bytes']]
if data('new-rerecord.tsv') is not None:
    inv_by = {t['sha256']: t for t in rows}

    def kind(r):
        t = inv_by.get(r['sha256'], {})
        if t.get('players', '1') not in ('', '1'):
            return 'co-op (one seat)'
        return 'modded' if t.get('mods') else 'solo, no mods'
    lines = ['| Tapes | Count | Total | Median | Largest | Median per floor | Median against the old lean `.spgn` |',
             '|---|---:|---:|---:|---:|---:|---:|']
    for name, sel in [('All re-recorded', lambda r: True), ('48-floor runs', lambda r: r['floor'] == '48'),
                      ('Solo, no mods', lambda r: kind(r) == 'solo, no mods'), ('Co-op (one seat)', lambda r: kind(r) == 'co-op (one seat)'),
                      ('Modded', lambda r: kind(r) == 'modded')]:
        v = [r for r in rr if sel(r)]
        if not v:
            continue
        by = [int(r['bytes']) for r in v]
        pf = [int(r['bytes']) / int(r['floor']) for r in v if r['floor'] not in ('', '0')]
        ratio = [int(r['bytes']) / int(r['old_bytes']) for r in v if r['old_bytes'] not in ('', '0')]
        lines.append(f"| {name} | {len(v)} | {sum(by) / 1048576:,.1f} MB | {st.median(by) / 1024:,.1f} KB | {max(by) / 1024:,.1f} KB | "
                     f"{(st.median(pf) / 1024 if pf else 0):,.2f} KB | {(st.median(ratio) * 100 if ratio else 0):.0f}% |")
    none = [r for r in (data('new-rerecord.tsv') or []) if not r['tape']]
    lines.append('')
    lines.append(f'{len(rr)} of {len(rr) + len(none)} route-A tapes re-recorded' +
                 (': no `.cairn` for ' + ', '.join(f"`{r['file']}` ({r['old_check']})" for r in none) + '.' if none else '.'))
else:
    lines = ['No re-records yet (`docs/measures/new-rerecord.tsv`).']
w('NEW_SIZE_TABLE', '\n'.join(lines))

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
    ('Room copy: rest site', []),
    ('Room copy: shop', []),
    ('Event copy written back over its fight', [
        ('event copy written back over its fight (back-more)', 'back-more (Battleworn Dummy)')]),
    ("A fight copy before the target (old: the fight's first copy), then the game replays to the target", [
        ("fight's first copy, then the game replays to the target (stepback-rooms, in-fight)", 'stepback-rooms in-fight'),
        ("fight's first copy, then the game replays to the target (stepback-rooms, rewards)", 'stepback-rooms rewards'),
        ("fight's first copy, then the game replays to the target (back-cases)", 'back-cases (`ten-backs`)')]),
    ("Room load landing without a fight to replay (an earlier room, the previous floor's reward screen, an act boundary, an event's earlier option)", [
        ('room load, landing without a fight to replay (back-cases)', 'back-cases'),
        ('room load, landing without a fight to replay (back-more)', 'back-more')]),
    ('Previous room (design 11.4 case 2): its checkpoint, then the replay to the target', []),
    ("From a fight's reward screen into the fight: room load, then the fight replayed in the game", [
        ('room load, then the fight replayed in the game (stepback-rooms, rewards)', 'stepback-rooms rewards'),
        ("room load, then the engine's state for the fight (stepback-rooms, rewards)", "stepback-rooms rewards, the fight's state from the engine instead (old only)")]),
    ('Room load into a fight with no copy (a choice paused inside an action, a fight entered by a load), then the game', [
        ('room load, then the fight replayed in the game (stepback-rooms, in-fight)', 'stepback-rooms in-fight'),
        ("room load, then the engine's state for the fight (stepback-rooms, in-fight)", "stepback-rooms in-fight, the fight's state from the engine (old only)"),
        ("room load, then the engine's state for the fight (back-cases)", "back-cases, the fight's state from the engine (old only)")]),
]
back = {r['case']: r for r in data('old-back.tsv') or []}
# The new Playback's Back sweep (parse_new_back.py): one row per path above, then `all` and `loads`.
new_back = {r['path']: r for r in data('new-back.tsv') or []}


def ms(x):
    x = float(x)
    return f'{x:.0f} ms' if x < 1000 else f'{x / 1000:.2f} s'


def new_cells(path):
    r = new_back.get(path)
    if not r:
        return ['—', '', '', '']
    n = int(r['n'])
    return [str(n), ms(r['median_ms']), ms(r['p90_ms']) if n > 3 else '', ms(r['max_ms']) if n > 1 else '']


lines = ['| Path (design 11.4) | Where measured (old) | Old Backs | Old median | Old p90 | Old max | New Backs | New median | New p90 | New max |',
         '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|']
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
            new = ['n/a', '', '', '']  # the new mods have no engine (design 11.1)
        elif first:
            new = new_cells(path)
        else:
            new = ['', '', '', '']
        lines.append(f"| {path if first else ''} | {where} | {n} | {ms(r['median_ms'])} | {p90} | {mx} | {' | '.join(new)} |")
        first = False
    if first:  # a path the old sweeps did not measure
        lines.append(f"| {path} | — | | | | | {' | '.join(new_cells(path))} |")
for case in sorted(set(back) - used):  # a case no path names yet: shown, so it is not lost
    r = back[case]
    lines.append(f"| (unmapped) | {case} | {r['n']} | {ms(r['median_ms'])} | {ms(r['p90_ms'])} | {ms(r['max_ms'])} | — | | | |")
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
if 'all' in new_back:
    na, nl = int(new_back['all']['n']), int(new_back['loads']['n'])
    text += (f"\nNew (the new Playback's sweep, below): **{nl} of {na}** Backs loaded a checkpoint; every other one was a copy\n"
             f"written back (or a fight copy plus the game's replay to the target).")
w('BACK_LOADS', text)
print('ok')

# --- the new world's gaps (NEW-WORLD-GAPS.md): every route-A tape not replayed clean by the new Playback, its first
# divergence and its cause, causes ranked by the tapes they block first. From new-rerecord.tsv and new-replay.tsv.
GAP_NAMES = {
    're-record': 'Re-record: the dual run made no whole `.cairn` (old Playback or new Recorder)',
    'co-op': 'Co-op: replaying (and seeking) a co-op seat',
    'console': 'Console commands (design 11.3 step 5)',
    'mod-screen': "Mod-screen picks: a choice on a mod's own screen (11.3 step 5)",
    'resume': 'Resumes: Session records, counters a resume resets, `ResumeReload`',
    'mod state': 'Mod state (kind 14, Boundary key 30) and modded runs',
    'seek': 'Seek: clean from the start, not from a checkpoint (counters or state the checkpoint does not restore)',
    'other': 'Other (read the divergence)',
}


def features(t):
    k = dict(x.split('=') for x in t['kinds'].split()) if t.get('kinds') else {}
    f = set()
    if t.get('players', '1') not in ('', '1'):
        f.add('co-op')
    if 'ConsoleCommand' in k:
        f.add('console')
    if 'ModChoice' in k:
        f.add('mod-screen')
    # A resume on the old tape, or one the old Playback reloaded at in the dual run (a journal's save and quit, which
    # the inventory does not count): the .cairn's counters restart there.
    if t.get('sessions', '') not in ('', '1') or 'Session' in k or os.path.splitext(t.get('file', ''))[0] in old_reloads:
        f.add('resume')
    if t.get('mods') or '14' in k:
        f.add('mod state')
    return f


def cause(text, f, seek_only=False):
    """The first divergence's cause: what the Playback says it stopped on, else the tape's first unported feature (in
    this order: a console command the Recorder does not record yet changes the game wherever it was typed; mod state),
    else a seek-only difference, else other. A resume is the cause only when the Playback names a Session or a gap."""
    x = text.lower()
    if 'console command' in x:
        return 'console'
    if 'mod screen' in x:
        return 'mod-screen'
    if 'co-op' in x:
        return 'co-op'
    # Co-op seats replay (Playback 0.4.0) and resumes reset as a reload does (Playback 0.6.0, Recorder 1.3.0's Session
    # in place): neither is blamed by default; a co-op tape's other unported features come first, co-op itself last.
    if 'session' in x or 'gap' in x and 'checkpoint #' in x:
        return 'resume'
    for c in ('console', 'mod-screen', 'mod state', 'co-op'):
        if c in f:
            return c
    return 'seek' if seek_only else 'other'


rerec = data('new-rerecord.tsv')
newrep = {r['sha256']: r for r in (data('new-replay.tsv') or [])}
if rerec is not None:
    inv_by = {t['sha256']: t for t in rows}
    gaps = []
    for r in rerec:
        t = inv_by.get(r['sha256'], {})
        f = features(t)
        n = newrep.get(r['sha256'])
        old_ok = r['old_check'] and all(x.split()[0] in ('clean', 'taken-over') for x in r['old_check'].split('; '))
        if not r['tape'] or not old_ok:
            gaps.append((r, t, f, 're-record', r['old_check'] or 'no .cairn', 'no replay'))
            continue
        if not n:
            gaps.append((r, t, f, 'other', 'not replayed by the new Playback', '—'))
            continue
        res = [n['result']] + [n[c] for c in n if c.startswith('from_')]
        old_ref = r['old_check'] or t.get('old_replay', '')
        old_n, new_n = total_steps(old_ref), total_steps(n['result'])
        if all(seats_clean(x) for x in res) and old_n and new_n and not same_steps(n['result'], old_ref):
            c = 'mod-screen' if 'mod-screen' in f else 're-record'
            gaps.append((r, t, f, c, f'the .cairn has {new_n} steps, the old tape {old_n}: the Recorder left some out', n['result']))
            continue
        if all(seats_clean(x) for x in res):
            continue
        div = n.get('divergence', '') or n['result']
        seek_only = seats_clean(n['result'])
        gaps.append((r, t, f, cause(div, f, seek_only), div, n['result']))
    order = list(GAP_NAMES)
    by = collections.defaultdict(list)
    for g in gaps:
        by[g[3]].append(g)
    ranked = sorted(by, key=lambda c: (-len(by[c]), order.index(c)))
    clean_n = len(rerec) - len(gaps)
    lines = [f'{clean_n} of {len(rerec)} route-A tapes replay clean in the new world (from the start and from floors 19, 30 and 46); '
             f'{len(gaps)} do not.', '',
             '| Rank | Gap | Tapes it stops first | Of those, the only gap the tape has | Other gaps the same tapes have |',
             '|---:|---|---:|---:|---|']
    for i, c in enumerate(ranked, 1):
        v = by[c]
        only = sum(1 for g in v if not (g[2] - {c}))
        other = collections.Counter(x for g in v for x in g[2] if x != c)
        lines.append(f"| {i} | {GAP_NAMES[c]} | {len(v)} | {only} | " + (', '.join(f'{k} {n}' for k, n in sorted(other.items(), key=lambda kv: (-kv[1], kv[0]))) or '—') + ' |')
    w('GAPS_TABLE', '\n'.join(lines))
    lines = ['| Tape | Players | Has | New result (from the start) | First divergence | Cause |', '|---|---:|---|---|---|---|']
    for r, t, f, c, div, res in sorted(gaps, key=lambda g: (ranked.index(g[3]), g[0]['file'])):
        d = ' '.join(div.split()).replace('|', '/')
        d = d[:220] + '…' if len(d) > 220 else d
        lines.append(f"| `{r['file']}` | {t.get('players', '')} | {', '.join(sorted(f)) or '—'} | {res} | {d} | {c} |")
    w('GAPS_TAPES', '\n'.join(lines))
else:
    w('GAPS_TABLE', 'No re-records yet (`docs/measures/new-rerecord.tsv`).')
    w('GAPS_TAPES', '')
