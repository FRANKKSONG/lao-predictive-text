# Copies what Frank taught in Settings (Lao words map, Teach it) into the app, so every install starts with it:
#   python -I tools\make-lao-teachings.py %APPDATA%\PredictiveText\lao.json source\Lexicon\lao-teachings.json <version>
# His teachings (spellings, word pairs, rankings, removals) and his karaoke picks used 2+ times (Used, UsedPairs).
# Bump <version> each time: installs that already merged an older copy merge the new one once.
import io, json, sys

src, dst, version = sys.argv[1], sys.argv[2], int(sys.argv[3])
d = json.load(io.open(src, encoding='utf-8-sig'))

# Broken entries that must not ship (typos in the text, not words).
BROKEN = {'ຫຼະ້ຳ'}
FIX = {'ຫຼັັກ': 'ຫຼັກ'}
# Waiting for Frank: "luk sout" was taught as ຫຼັກການ (maybe meant ຫຼັກສູດ).
HOLD = {'luk sout'}

def word(w): return FIX.get(w, w)
def words(l): return [word(w) for w in l if w not in BROKEN]
def pair(p): a, b = p.split('|', 1); return word(a) + '|' + word(b)

out = {
    'BuiltIn': version,
    'Used': {k: v for k, v in d.get('Used', {}).items() if v >= 2 and k.split('\t')[-1] not in BROKEN},
    'UsedPairs': {k: v for k, v in d.get('UsedPairs', {}).items() if v >= 2 and not any(w in BROKEN for w in k.split('|'))},
    'Spellings': {k: words(v) for k, v in d.get('Spellings', {}).items() if k not in HOLD and words(v)},
    'Pairs': [pair(p) for p in d.get('Pairs', []) if not any(w in BROKEN for w in p.split('|'))],
    'RemovedPairs': [pair(p) for p in d.get('RemovedPairs', [])],
    'RemovedMeanings': d.get('RemovedMeanings', []),
    'PairOrder': {word(k): words(v) for k, v in d.get('PairOrder', {}).items() if words(v)},
    'CompletionOrder': {k: words(v) for k, v in d.get('CompletionOrder', {}).items() if words(v)},
    'CompletionRemoved': {k: words(v) for k, v in d.get('CompletionRemoved', {}).items() if words(v)},
}
io.open(dst, 'w', encoding='utf-8', newline='\n').write(json.dumps(out, ensure_ascii=False, indent=1))
print('spellings %d, pairs %d, removed pairs %d, rankings %d + %d' % (len(out['Spellings']), len(out['Pairs']), len(out['RemovedPairs']), len(out['PairOrder']), len(out['CompletionOrder'])))
