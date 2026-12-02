# Packs Frank's learned words into the app, so every new install starts with them:
#   python -I tools\make-starter-words.py %APPDATA%\PredictiveText\model.json source\Lexicon\starter-words.json.gz
# Only words, pairs and three-word runs used 2+ times (one-off typos and rare words stay out). Counts only, no text.
import gzip, io, json, sys

src, dst = sys.argv[1], sys.argv[2]
m = json.load(io.open(src, encoding='utf-8-sig'))
words = {w: v['C'] for w, v in m.get('Words', {}).items() if v.get('T', 0) != 0 and v.get('C', 0) >= 2}
nxt = {}
for a, d in m.get('Next', {}).items():
    if a not in words: continue
    kept = {b: c for b, c in d.items() if c >= 2 and b in words}
    if kept: nxt[a] = kept
nxt2 = {}
for ab, d in m.get('Next2', {}).items():
    parts = ab.split(' ')
    if len(parts) != 2 or parts[0] not in words or parts[1] not in words: continue
    kept = {c: n for c, n in d.items() if n >= 2 and c in words}
    if kept: nxt2[ab] = kept
with gzip.open(dst, 'wt', encoding='utf-8') as f:
    json.dump({'Words': words, 'Next': nxt, 'Next2': nxt2}, f, ensure_ascii=False, separators=(',', ':'))
print(len(words), 'words,', sum(len(v) for v in nxt.values()), 'pairs,', sum(len(v) for v in nxt2.values()), 'three-word runs')
