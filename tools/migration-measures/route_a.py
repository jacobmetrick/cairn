"""Route A of the scenario inventory (design 12.2): the plan for the dual-run re-record and, after it, the gap list.

Usage:
  python -I route_a.py plan INVENTORY_TSV TAPES_DIR MANIFEST_JSON PARALLEL [ONLY]
      Prints JSON: one entry per route-A tape {sha256, file, path, workshop, group}. path is the copy under TAPES_DIR
      (this repository's git-ignored tapes\\, found by file name and checked by sha256); workshop the Workshop mod
      folders its regression manifest entry names (sts2-envs mod-builds\\workshop); group the env it runs in: one per
      Workshop mod set, the tapes without mods spread over PARALLEL envs. ONLY: comma-separated seeds or sha256
      prefixes to keep.
  python -I route_a.py rerecord MAP_TSV INVENTORY_TSV OUT_TSV
      docs/measures/new-rerecord.tsv from the re-record map (rerecord-map.tsv), one row per route-A tape: sha256, file,
      tape (the primary .cairn, empty when the Recorder made none), bytes, floor, old_bytes (the old .spgn's),
      old_check (the old Playback's replay during the re-record).

Run by rerecord-route-a.ps1.
"""
import csv, hashlib, json, os, sys


def inventory(p):
    return list(csv.DictReader(open(p, encoding='utf-8'), delimiter='\t'))


def sha16(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for b in iter(lambda: f.read(1 << 20), b''):
            h.update(b)
    return h.hexdigest()[:16]


def plan(inv_p, tapes, manifest_p, parallel, only):
    rows = [r for r in inventory(inv_p) if r['route'].startswith('A')]
    if only:
        keys = [k.strip() for k in only.split(',') if k.strip()]
        rows = [r for r in rows if any(r['seed'] == k or r['sha256'].startswith(k) for k in keys)]
    man = {e['id']: e for e in json.load(open(manifest_p, encoding='utf-8'))['entries']}
    workshop = os.path.join(os.path.dirname(os.path.dirname(manifest_p)), 'mod-builds', 'workshop')
    names = {r['file'] for r in rows}
    found = {}
    for d, _, fs in os.walk(tapes):
        if os.path.basename(d) == 'playback' or 'playback-extra' in d:
            continue
        for f in fs:
            if f in names:
                found.setdefault(f, []).append(os.path.join(d, f))
    out, missing = [], []
    for r in rows:
        path = None
        for p in found.get(r['file'], []):
            if sha16(p) == r['sha256']:
                path = p
                break
        if not path:
            missing.append(f"{r['sha256']} {r['file']}")
            continue
        ws = []
        for mid in [m for m in r['manifest_ids'].split(', ') if m]:
            if mid in man and man[mid].get('workshop'):
                ws = man[mid]['workshop']
                break
        if r['mods'] and not ws:
            # No manifest entry names them: the inventory's "Name version" pairs, matched to the kept folders by name.
            kept = os.listdir(workshop) if os.path.isdir(workshop) else []
            for mv in r['mods'].split(', '):
                n, _, v = mv.rpartition(' ')
                hit = [k for k in kept if k.startswith(n + '-') and k.endswith(v.lstrip('v'))]
                if len(hit) == 1:
                    ws.append(hit[0])
            if len(ws) != len(r['mods'].split(', ')):
                ws = []
        if r['mods'] and not ws:
            missing.append(f"{r['sha256']} {r['file']}: mods {r['mods']} but no manifest entry names their Workshop folders")
            continue
        out.append({'sha256': r['sha256'], 'file': r['file'], 'path': path, 'workshop': ws, 'seed': r['seed']})
    # Groups: one env per Workshop mod set; the rest round-robin over PARALLEL envs (largest tapes first).
    plain = sorted([t for t in out if not t['workshop']], key=lambda t: -os.path.getsize(t['path']))
    for i, t in enumerate(plain):
        t['group'] = f'p{i % parallel + 1}'
    sets = sorted({tuple(t['workshop']) for t in out if t['workshop']})
    for t in out:
        if t['workshop']:
            t['group'] = f'm{sets.index(tuple(t["workshop"])) + 1}'
    for m in missing:
        print('not found:', m, file=sys.stderr)
    print(json.dumps(out, indent=1))
    return 1 if missing else 0


def rerecord(map_p, inv_p, out_p):
    inv = {r['sha256']: r for r in inventory(inv_p)}
    lines = ['\t'.join(['sha256', 'file', 'tape', 'bytes', 'floor', 'old_bytes', 'old_check'])]
    for m in csv.DictReader(open(map_p, encoding='utf-8'), delimiter='\t'):
        if m['primary'] != '1':
            continue
        r = inv.get(m['sha256'], {})
        lines.append('\t'.join([m['sha256'], m['file'], m['tape'], m['bytes'], r.get('floor', ''), r.get('bytes', ''),
                                ' '.join(m['old_check'].split())]))
    open(out_p, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    print(f'{len(lines) - 1} re-record(s) written to {out_p}')
    return 0


if __name__ == '__main__':
    a = sys.argv[1:]
    if a and a[0] == 'plan':
        sys.exit(plan(a[1], a[2], a[3], int(a[4]), a[5] if len(a) > 5 else ''))
    if a and a[0] == 'rerecord':
        sys.exit(rerecord(*a[1:4]))
    sys.exit(__doc__)
