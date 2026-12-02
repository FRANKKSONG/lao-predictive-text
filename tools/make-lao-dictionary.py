# Builds source\Lexicon\lao-dictionary.txt.gz: real Lao words (one per line) from
#   tools\corpora\google-lao\lo_spellcheck_dict.txt   (Google language-resources, Apache-2.0)
#   tools\corpora\google-lao\lao-eng-dictionary.csv   (Ministry of Posts and Telecommunications of Laos, MIT)
# Old spellings become today's (ຫນ → ໜ, ຫມ → ໝ, ຫລ → ຫຼ, ເເ → ແ, ໍາ → ຳ), so they match what people type.
#   python -I tools\make-lao-dictionary.py
import csv, gzip, io, os

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = os.path.join(root, 'tools', 'corpora', 'google-lao')
dst = os.path.join(root, 'source', 'Lexicon', 'lao-dictionary.txt.gz')

def norm(w):
    w = w.strip().replace('ເເ', 'ແ').replace('ໍາ', 'ຳ')
    return w.replace('ຫນ', 'ໜ').replace('ຫມ', 'ໝ').replace('ຫລ', 'ຫຼ')

words = set()
for line in io.open(os.path.join(src, 'lo_spellcheck_dict.txt'), encoding='utf-8'):
    words.add(norm(line))
for row in csv.DictReader(io.open(os.path.join(src, 'lao-eng-dictionary.csv'), encoding='utf-8')):
    for w in row['LaoWord'].replace(',', ' ').split():
        words.add(norm(w))
words = sorted(w for w in words if w and all('຀' <= c <= '໿' for c in w))
with gzip.open(dst, 'wt', encoding='utf-8', newline='\n') as f:
    f.write('# Lao words from Google language-resources (Apache-2.0) and the MOPT Lao-English dictionary (MIT, E-Government Center, Ministry of Posts and Telecommunications of Laos)\n')
    for w in words: f.write(w + '\n')
print(len(words), 'words ->', os.path.getsize(dst) // 1024, 'KB')
