# Builds source\Lexicon\thai-dictionary.txt.gz: real Thai words (one per line) from
#   tools\corpora\pythainlp\words_th.txt   (PyThaiNLP project, CC0-1.0)
# Only single words in Thai script (no phrases with spaces, no abbreviations with dots).
#   python -I tools\make-thai-dictionary.py
import gzip, io, os

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = os.path.join(root, 'tools', 'corpora', 'pythainlp', 'words_th.txt')
dst = os.path.join(root, 'source', 'Lexicon', 'thai-dictionary.txt.gz')

words = sorted(set(w.strip() for w in io.open(src, encoding='utf-8')
                   if w.strip() and all('ก' <= c <= '๛' for c in w.strip())))
with gzip.open(dst, 'wt', encoding='utf-8', newline='\n') as f:
    f.write('# Thai words from PyThaiNLP words_th.txt (CC0-1.0), https://github.com/PyThaiNLP/pythainlp\n')
    for w in words: f.write(w + '\n')
print(len(words), 'words ->', os.path.getsize(dst) // 1024, 'KB')
