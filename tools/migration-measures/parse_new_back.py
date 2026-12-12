"""The new Playback's Back times (design 11.4 and 12.1) from sts2-envs envs of the new world: the Back files its check
writes (checks/ of Playback's storage, checks_dirs.py: back-*.tsv: tape, case, from, target, path, ms, detail; one row per Back, timed from the
request to the game idle at the target), made by run-new-back.ps1 with --cairn-check-back.

Usage: python -I parse_new_back.py ENV_DIR[;ENV_DIR...] [OUT_TSV]
With OUT_TSV writes docs/measures/new-back.tsv: one row per path of MIGRATION-MEASURES' Back table (the labels of
tables.py BACK_PATHS), n, median_ms, p90_ms, max_ms; then `all` and `loads` (how many Backs, how many loaded a
checkpoint). Every back-*.tsv of each env is read (run-new-back.ps1 clears them before a sweep). Without OUT_TSV prints the rows.
"""
import csv, glob, os, statistics, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # python -I leaves the script folder out
from checks_dirs import check_files

# Playback's path names (playback/src/CairnPlayback/Back/StepBack.cs) -> the table's rows.
FIGHT = 'Fight copy written back (inside the current fight)'
REWARDS = 'Room copy: a won fight\'s reward screen'
EVENT = 'Room copy: event (Neow and ancients included)'
REST = 'Room copy: rest site'
SHOP = 'Room copy: shop'
OVER = 'Event copy written back over its fight'
FIRST = "A fight copy before the target (old: the fight's first copy), then the game replays to the target"
NOFIGHT = ("Room load landing without a fight to replay (an earlier room, the previous floor's reward screen, an act "
           "boundary, an event's earlier option)")
PREVIOUS = 'Previous room (design 11.4 case 2): its checkpoint, then the replay to the target'
INTO = "From a fight's reward screen into the fight: room load, then the fight replayed in the game"
INFIGHT = 'Room load into a fight with no copy (a choice paused inside an action, a fight entered by a load), then the game'
COPIES = {'fight-copy': FIGHT, 'room-copy-rewards': REWARDS, 'room-copy-event': EVENT, 'room-copy-rest': REST,
          'room-copy-shop': SHOP, 'event-over-fight': OVER, 'fight-copy+game': FIRST, 'fight-first-copy+game': FIRST,
          'load-rewards-into-fight': INTO, 'load-in-fight': INFIGHT}


def rows_of(path, detail):
    """The table rows a Back counts in: its path's, and for a load into the room before also the old world's
    'landing without a fight' row (or 'into a fight' when the fight is replayed), which the old sweeps measured."""
    fight = 'the fight replayed' in detail
    if path == 'load-previous-room':
        return [PREVIOUS, INFIGHT if fight else NOFIGHT]
    if path == 'load-in-room':
        return [INFIGHT if fight else NOFIGHT]
    return [COPIES[path]] if path in COPIES else [path]


def main():
    envs = [e for e in sys.argv[1].split(';') if e]
    by = {}
    total = loads = 0
    for env in envs:
        files = sorted(check_files(env, 'back-*.tsv'))
        if not files:
            print(f'no back-*.tsv in {env}\'s checks', file=sys.stderr)
            continue
        for f in files:
            with open(f, encoding='utf-8') as fh:
                for r in csv.DictReader(fh, delimiter='\t'):
                    total += 1
                    if r['path'].startswith('load'):
                        loads += 1
                    for row in rows_of(r['path'], r['detail']):
                        by.setdefault(row, []).append(float(r['ms']))
    out = ['path\tn\tmedian_ms\tp90_ms\tmax_ms']
    for row, v in sorted(by.items()):
        v.sort()
        p90 = v[min(len(v) - 1, int(round(0.9 * (len(v) - 1))))]
        out.append(f'{row}\t{len(v)}\t{statistics.median(v):.0f}\t{p90:.0f}\t{max(v):.0f}')
    out.append(f'all\t{total}\t\t\t')
    out.append(f'loads\t{loads}\t\t\t')
    if len(sys.argv) > 2:
        with open(sys.argv[2], 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('\n'.join(out) + '\n')
        print(f'{total} Back(s), {loads} by load, written to {sys.argv[2]}')
    else:
        print('\n'.join(out))
    return 0 if total else 1


sys.exit(main())
