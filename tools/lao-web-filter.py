import sys, json, re, io, zlib
# cc_filter.py in.jsonl out.txt maxLines
# Keeps clean Lao lines from the web text: mostly Lao letters, sensible length, no repeats.
src, dst, cap = sys.argv[1], sys.argv[2], int(sys.argv[3])
lao = re.compile('[຀-໿]')
split = re.compile(r'(?<=[.!?ຯ])\s+|\n')
seen = set()
docs = kept = dropped = 0
with io.open(dst, 'w', encoding='utf-8', newline='\n') as out:
    for line in io.open(src, encoding='utf-8', errors='replace'):
        try:
            t = json.loads(line).get('text') or ''
        except Exception:
            continue
        docs += 1
        for s in split.split(t):
            s = s.strip()
            if len(s) < 12 or len(s) > 400:
                dropped += 1; continue
            letters = sum(1 for c in s if not c.isspace() and not c.isdigit() and c not in '.,!?:;()"\'-')
            if letters == 0: continue
            if len(lao.findall(s)) / letters < 0.85 or '�' in s:
                dropped += 1; continue
            h = zlib.crc32(s.encode('utf-8'))
            if h in seen:
                dropped += 1; continue
            seen.add(h)
            out.write('%d\t%s\n' % (kept, s))
            kept += 1
            if kept >= cap: break
        if kept >= cap: break
print('docs', docs, 'kept', kept, 'dropped', dropped)
