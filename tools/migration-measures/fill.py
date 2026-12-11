"""Put the generated tables into the docs, between their markers.

Usage: python -I fill.py TABLES_DIR MANIFEST DOCS_DIR [--check]   (MANIFEST "-": none)

A generated block in a doc is
    <!-- generated: NAME -->
    ...
    <!-- /generated: NAME -->
and everything between the two lines is replaced by TABLES_DIR/NAME.md (in the NOT_CLEAN table, the WHY:<id> cells
of tapes already in the doc kept as they are, new tapes' cells from MANIFEST, sts2-envs regression/manifest.json).
With --check nothing is written; the exit code is 1 when a doc would change.
"""
import json, os, re, sys

args = [a for a in sys.argv[1:] if a != '--check']
check = '--check' in sys.argv
tables, manifest, docs = args[:3]
why = None
if manifest and os.path.exists(manifest):
    why = {e['id']: (e['expect'].get('why') or e.get('note') or '') for e in json.load(open(manifest, encoding='utf-8'))['entries']}

DOCS = ('MIGRATION-MEASURES.md', 'SCENARIO-INVENTORY.md', 'NEW-WORLD-GAPS.md')
BLOCK = re.compile(r'(^<!-- generated: (\w+) -->\n)(.*?)(^<!-- /generated: \2 -->$)', re.M | re.S)


def fix_why(text, old):
    """Fill the WHY:<manifest id> cells. A tape already in the doc keeps its cell (they are edited by hand where this
    measurement knows more than the manifest); a new one gets the manifest's why."""
    keep = dict(re.findall(r'^\| [A-Z] \| (`[^`]+`) \|[^|]*\|[^|]*\| (.*) \|$', old, re.M))

    def from_manifest(mid):
        if why is None:
            return 'see the regression manifest'
        w = re.sub(r'\s+', ' ', why.get(mid, '')).replace('|', '/')
        return (w[:150] + '…') if len(w) > 150 else (w or 'expected clean; worse in the last full run (see below)')
    return re.sub(r'^(\| [A-Z] \| (`[^`]+`) \|[^|]*\|[^|]*\| )WHY:(\S*)( \|)$',
                  lambda m: m[1] + (keep.get(m[2]) or from_manifest(m[3])) + m[4], text, flags=re.M)


changed = []
for name in DOCS:
    p = os.path.join(docs, name)
    s = open(p, encoding='utf-8').read()

    def rep(m):
        f = os.path.join(tables, m[2] + '.md')
        if not os.path.exists(f):
            sys.exit(f'{name}: no generated table {m[2]}')
        t = open(f, encoding='utf-8').read().rstrip() + '\n'
        if 'WHY:' in t:
            t = fix_why(t, m[3]).rstrip() + '\n'
        return m[1] + t + m[4]
    new = BLOCK.sub(rep, s)
    if new != s:
        changed.append(name)
        if not check:
            open(p, 'w', encoding='utf-8', newline='\n').write(new)
if check:
    print('out of date: ' + ', '.join(changed) if changed else 'docs up to date')
    sys.exit(1 if changed else 0)
print('updated: ' + ', '.join(changed) if changed else 'docs already up to date')
