import gzip, sys, io, re
# lexclean.py old.tsv.gz new.tsv.gz out.tsv.gz report.txt
# Cleans the web-built Lao list: joins spelling variants, drops misspellings, letter pieces, abbreviations, fragments.
oldp, newp, outp, rep = sys.argv[1:5]
def load(p):
    head, W, N = [], {}, {}
    for l in gzip.open(p, 'rt', encoding='utf-8'):
        x = l.rstrip('\n').split('\t')
        if x[0] == 'W': W[x[1]] = (int(x[2]), x[3])
        elif x[0] == 'N': N[(x[1], x[2])] = int(x[3])
        else: head.append(l.rstrip('\n'))
    return head, W, N
_, OW, _ = load(oldp)
head, W, N = load(newp)

def norm(w):
    w = w.replace('ເເ', 'ແ')            # ເເ -> ແ
    w = w.replace('ໍາ', 'ຳ')            # ໍ + າ -> ຳ
    w = w.replace('ຫນ', 'ໜ').replace('ຫມ', 'ໝ')  # ຫນ -> ໜ, ຫມ -> ໝ
    w = w.replace('ຫລ', 'ຫຼ')      # ຫລ -> ຫຼ (official spelling)
    return w

above = 'ັິີຶືົໍ'   # vowels above
below = 'ຸູ'
tones = '່້໊໋'
cons = set(chr(c) for c in range(0x0e81, 0x0eaf)) | {'ໜ', 'ໝ', 'ໞ', 'ໟ'}
marks = set(above + below + tones + 'ຼ໌')
lead = 'ເແໂໃໄ'

def bad(w):
    if any(not ('຀' <= c <= '໿') for c in w): return 'not Lao'
    for i in range(1, len(w)):
        a, b = w[i - 1], w[i]
        if a in marks and b in marks:
            if (a in above and b in above) or (a in below and b in below) or (a in tones and b in tones) or a == b:
                return 'letter pieces'
        if a in lead and b in lead: return 'letter pieces'
    if w[0] in marks or w[0] == 'ະ' or w[0] == 'າ' or w[0] == 'ຳ': return 'starts with a mark'
    if w[-1] in lead: return 'ends with a lead vowel'
    if len(w) <= 4 and all(c in cons for c in w) and len(w) >= 2: return 'abbreviation'
    if len(w) <= 2: return 'fragment'
    for i in range(1, len(w)):
        if w[i - 1] in tones and w[i] in above: return 'tone before vowel'
        if w[i - 1] in marks and w[i] == 'ຳ' and w[i - 1] not in tones: return 'letter pieces'
    if w[-1] == 'ຫ': return 'fragment'
    return None

# 1) join variants
W2, why = {}, {}
for w, (c, cap) in W.items():
    n = norm(w)
    if n in OW or w in OW:
        W2[n] = (W2.get(n, (0, cap))[0] + c, cap); continue
    r = bad(n)
    if r is None and c < 30: r = 'too rare'
    if r is None and n.count('ຣ') and c < 300: r = 'Thai-style ຣ spelling'
    if r:
        why.setdefault(r, []).append(n); continue
    W2[n] = (W2.get(n, (0, cap))[0] + c, cap)
# 2) pairs between kept words, top 12 followers each
P = {}
for (a, b), c in N.items():
    a, b = norm(a), norm(b)
    if a in W2 and b in W2 and a != b:
        P[(a, b)] = P.get((a, b), 0) + c
fol = {}
for (a, b), c in P.items(): fol.setdefault(a, []).append((b, c))
pairs = 0
with gzip.open(outp, 'wt', encoding='utf-8', newline='\n') as f:
    for h in head: f.write(h + '\n')
    for w, (c, cap) in sorted(W2.items(), key=lambda t: -t[1][0]): f.write('W\t%s\t%d\t%s\n' % (w, c, cap))
    for a, l in fol.items():
        for b, c in sorted(l, key=lambda t: -t[1])[:12]:
            f.write('N\t%s\t%s\t%d\n' % (a, b, c)); pairs += 1
with io.open(rep, 'w', encoding='utf-8') as r:
    r.write('kept %d words (%d were in the old list), %d pairs\n' % (len(W2), sum(1 for w in W2 if w in OW), pairs))
    for k, l in why.items(): r.write('\n%s: %d  e.g. %s\n' % (k, len(l), ' '.join(l[:40])))
