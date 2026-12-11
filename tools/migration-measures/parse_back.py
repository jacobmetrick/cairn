"""Back times from the old world's Back sweeps (Playback 0.9.119).

Usage: python -I parse_back.py STEPBACK_ENV BACKCASES_ENV BACKMORE_ENV [OUT_DIR]
With OUT_DIR, writes old-back.tsv and old-back-loads.tsv there (the form tables.py reads, docs/measures/); without it,
prints the raw summary.

- stepback-rooms: the measurement files (undo-measure-*.tsv, one line per Back: path and ms) of the sweep's newest
  results, split by pass. In the rewards pass, copies before the pass's first room load are room copies (the reward
  screen) and those after it fight copies; in the in-fight pass every copy is a fight copy.
- back-cases / back-more: Playback's own log lines, "Step back: at record #N after MS ms, HOW." (Backs that did not come
  from a copy) and "room load timings (ms): total T" (the room loads among them).
"""
import collections, glob, os, re, statistics, sys

step_env, cases_env, more_env = sys.argv[1:4]
out_dir = sys.argv[4] if len(sys.argv) > 4 else None
by = collections.defaultdict(list)


def newest(env, pattern):
    d = sorted(glob.glob(os.path.join(env, 'results', 'sweep', pattern)))
    return d[-1] if d else None


# Step back sweep: which measurement file is which pass (Invoke-Sweep runs in-fight first, then rewards).
d = newest(step_env, 'stepback-rooms-*')
if d:
    measures = sorted(glob.glob(os.path.join(d, 'undo-measure-*.tsv')))
    for i, m in enumerate(measures):
        p = 'in-fight' if i == 0 else 'rewards'
        after_load, prev = False, None
        for line in open(m, encoding='utf-8-sig'):
            c = line.rstrip('\r\n').split('\t')
            if c[0] != 'stepback' or len(c) < 6 or not c[5]:
                continue
            target, kind, ms = int(c[3]), c[4], float(c[5])
            if prev is None or target >= prev:  # a new chain (each chain steps back, so targets fall)
                after_load = False
            prev = target
            if kind == 'copy':
                if p == 'in-fight':
                    case = 'fight copy (stepback-rooms, in-fight)'
                else:
                    case = ('fight copy, after the load into the fight (stepback-rooms, rewards)' if after_load
                            else 'room copy: a won fight\'s reward screen (stepback-rooms, rewards)')
            elif kind == 'copy+game':
                case = f"fight's first copy, then the game replays to the target (stepback-rooms, {p})"
            else:
                what = 'the engine\'s state for the fight' if kind == 'engine' else 'the fight replayed in the game'
                case = f'room load, then {what} (stepback-rooms, {p})'
                after_load = True
            by[case].append(ms)

# Back cases: the logs of every check in the env (one launch per case, or more after a room load).
loads = collections.Counter()
for env, name in ((cases_env, 'back-cases'), (more_env, 'back-more')):
    logs = sorted(glob.glob(os.path.join(env, r'host\AppData\Roaming\SlayTheSpire2\cairn-playback\logs', '*.log')))
    for log in logs:
        text = open(log, encoding='utf-8', errors='replace').read()
        for m in re.finditer(r'in-memory copy of record #\d+(?: \(([^)]*)\))? written back( over the event.s fight[^)]*\))? in ([\d.]+) ms[^\n]*?(?:screen|event room) in (\d+) ms', text):
            kind = m[1] or 'fight'
            label = {'fight': 'fight copy', 'reward screen': "room copy: a won fight's reward screen",
                     'event': 'room copy: event'}.get(kind, f'room copy: {kind}')
            if m[2]:
                label = 'event copy written back over its fight'
            by[f'{label} ({name})'].append(float(m[3]) + float(m[4]))
            loads[(name, 'all')] += 1
        for m in re.finditer(r'Step back: at record #(\d+) after (\d+) ms, ([^\n]*)', text):
            how = m[3]
            loads[(name, 'all')] += 1
            if how.startswith('from the fight'):
                case = f"fight's first copy, then the game replays to the target ({name})"
            else:
                loads[(name, 'room load')] += 1
                case = (f'room load, then the engine\'s state for the fight ({name})' if how.startswith('engine state')
                        else f'room load, landing without a fight to replay ({name})')
            by[case].append(float(m[2]))
if not out_dir:
    for (name, k), v in sorted(loads.items()):
        print(f'# {name}: {k} {v}')

# A Back timed over 60 s is a measurement artefact (its start time is from a Back that never landed, or a stall): left
# out of the median and maximum, and counted.
rows = []
for case, all_v in sorted(by.items()):
    v = sorted(x for x in all_v if x <= 60000)
    out = len(all_v) - len(v)
    if not v:
        continue
    p90 = v[min(len(v) - 1, int(round(0.9 * (len(v) - 1))))]
    rows.append((case, len(v), statistics.median(v), p90, max(v), out))
    if not out_dir:
        print(f'{case}\tn={len(v)}\tmedian {statistics.median(v):.0f}\tp90 {p90:.0f}\tmax {max(v):.0f}' + (f'\t({out} over 60 s left out)' if out else ''))
if out_dir:
    with open(os.path.join(out_dir, 'old-back.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('case\tn\tmedian_ms\tp90_ms\tmax_ms\tover_60s\n')
        for case, n, med, p90, mx, out in rows:
            f.write(f'{case}\t{n}\t{med:.0f}\t{p90:.0f}\t{mx:.0f}\t{out or ""}\n')
    with open(os.path.join(out_dir, 'old-back-loads.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('sweep\tbacks\troom_loads\n')
        for name in sorted({n for n, _ in loads}):
            f.write(f"{name}\t{loads[(name, 'all')]}\t{loads[(name, 'room load')]}\n")
    print(f'{len(rows)} Back cases to {out_dir}')
