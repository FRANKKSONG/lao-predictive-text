"""
Writes handoff/lao-karaoke-knowledge.md: everything the karaoke → Lao converter knows (rules, spelling table,
word pairs, your own teachings, confirmed test sentences, known weak spots), for another AI to audit, plus
handoff/prompt-for-gemini.txt. Run from anywhere:  python tools/export-lao-knowledge.py
"""
import io, json, os, re, datetime

here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(here)
src = io.open(os.path.join(root, 'source', 'Karaoke.cs'), encoding='utf-8-sig').read()
csproj = io.open(os.path.join(root, 'source', 'PredictiveText.csproj'), encoding='utf-8-sig').read()
version = re.search(r'<Version>([^<]+)</Version>', csproj).group(1)
out_dir = os.path.join(root, 'handoff')
os.makedirs(out_dir, exist_ok=True)

def block(start_marker):
    i = src.index(start_marker)
    j = src.index('});', i)
    return src[i:j]

def strings(text):
    return re.findall(r'"((?:[^"\\]|\\.)*)"', text)

known = [s for s in strings(block('Known = BuildKnown(new[]')) if '=' in s]
phrases = strings(block('Phrases = BuildPhrases(new[]'))
def set_items(name):
    m = re.search(name + r' = new HashSet<string>\s*(?:\(StringComparer\.[A-Za-z]+\))?\s*\{(.*?)\};', src, re.S)
    return strings(m.group(1)) if m else []
keep = set_items('KeepAsTyped')
english_like = set_items('LooksEnglishButLao')
pets = set_items('PetNames')
counts = set_items('CountWords')
chat = strings(re.search(r'ChatWords = new HashSet<string>\s*\{(.*?)\};', src, re.S).group(1))

mem_path = os.path.join(os.environ.get('APPDATA', ''), 'PredictiveText', 'lao.json')
mem = None
if os.path.exists(mem_path):
    try:
        mem = json.load(io.open(mem_path, encoding='utf-8-sig'))
    except Exception:
        mem = None

tests = [l.rstrip('\n') for l in io.open(os.path.join(here, 'karaoke-tests.txt'), encoding='utf-8')]

def proper(w):
    return w.replace('ເເ', 'ແ').replace('ໍ່າ', '່ຳ').replace('ໍ້າ', '້ຳ').replace('ໍາ', 'ຳ')

o = []
w = o.append
w('# Karaoke Lao → Lao script: what the converter knows')
w('')
w('Exported %s from Predictive Text %s. Made for an expert review of the rules below.' % (datetime.date.today().isoformat(), version))
w('')
w('**Who taught it:** Frank, a native Lao speaker who chats almost only in "karaoke" Lao (Lao written in English letters).')
w('Everything in "Rules from Frank" and in the test sentences was confirmed by him. Treat those as ground truth for how')
w('people really type in chat; question them only if they break Lao spelling, and then say why.')
w('')
w('**What it is:** a Windows app shows suggestions while you type. When you type karaoke Lao it offers each word in Lao')
w('script (with every tone), and when you select a karaoke sentence it rewrites the whole sentence in Lao script.')
w('No internet, no AI model: rules, a word list and the tables below.')
w('')
w('## 1. How a sentence is read')
w('')
w('1. **Pieces.** Text is split at punctuation and digits; letters and spaces form a phrase. ALL CAPS is read as lowercase.')
w('   A "2" right after a word repeats it (lai2 = ຫຼາຍໆ). A word right after a number prefers counting words')
w('   (%s), and a space is put between the number and the Lao (2 ປີ, 9 ໂມງ).' % ', '.join(counts))
w('2. **Sound key.** Each typed piece is normalized: lowercase; ua → wa; a final f is the final p (arf = ອາບ: Lao words never end in ຟ/ຝ);')
w('   ee/ii → i, oo/ou → u, ue/eu → u, aa → a, ae → e, oe → e, aw/ow/au → ao, ew → eo, iw → io, iy → i; "ay"/"aiy" (ending in ຍ) is')
w('   kept apart from "ai" (ໃ/ໄ); ar/or/er before a consonant or the end are long a/o/e (the r is silent: par ພາ, war ຫວາ, bor ບໍ່);')
w('   an r between consonants is the vowel o (krb = ກອບ). kh/th/ph/ny stay apart from k/t/p/y but are close.')
w('3. **Lao word list.** About 57,000 Lao words with frequencies (Leipzig corpora + Lao Wikipedia + chat words), each')
w('   spelled out by rule (ກ k, ຂ/ຄ kh, ງ ng, ຈ j, ສ/ຊ s, ຍ ny, ດ d, ຕ t, ຖ/ທ th, ນ n, ບ b, ປ p, ຜ/ພ ph, ຝ/ຟ f, ມ m, ຢ y, ລ l, ວ w,')
w('   ຫ/ຮ h; finals ກ k ງ ng ດ t ນ n ບ p ມ m ຍ y ວ w; ົວ and a ວ between consonants = ua; ເ-ືອ = uea; silent ຫ before a sonorant).')
w('   Candidates are found by consonant skeleton and scored by edit distance (cheap swaps: k/kh, t/th/d, p/ph/b, y/ny, a/u, i/y).')
w('4. **Best reading.** Dynamic programming over the letters: a Lao word may join typed words ("sa bai") or split one')
w('   ("khobjai"), at a cost. 12 readings are kept at each point. Score = how close the sound is × length + how common')
w('   the word is + chat-word bonus + the spelling table (section 3) + word pairs (section 4) + the rules in section 2.')
w('   The best reading is shown, plus the runner-up with one word read the other way.')
w('5. **Learning.** Every conversion Frank picks is counted (spelling → word, and word pairs). Picked meanings get a')
w('   bonus (0.5·ln(1+picks)); pairs he picked add up to +2; pairs he taught outright count +3 (more than built-in pairs, +2).')
w('')
w('## 2. Rules from Frank (confirmed)')
w('')
rules = [
    'Shortcuts are normal: kh = ຂ້ອຍ (I; ເຂົາ = cute "I"), ph = ເພິ່ນ (or ໃຜ by context), br = ບໍ່ (or ບໍ), y = ຍັງ (ຫຍັງ after ເຮັດ/ເປັນ/ກິນ…), j = ຈະ (ເຈົ້າ, ເຈ້), c = ຊິ, kl = ກຳລັງ, dh = ໄດ້/ໃດ, t = ທີ່/ທີ, h = ເຮັດ, khj = ເຂົາເຈົ້າ/ຂະເຈົ້າ, jmz = ຈັ່ງແມ່ນຊາດ, z = ແຊັດ (chat).',
    'Default ຂ້ອຍ for kh; but when pet names (babii, bii, buii, baby, babe…) are in the message it is a chat with a loved one, so kh = ເຂົາ.',
    'ka / ga (as typed) = informal ກະ; kor / gor = ກໍ.',
    '"br" ending a question: chat writes ບໍ່ (ກິນເບຍບໍ່?), formal ບໍ is the alternative.',
    'Question/feeling endings come at the end of a sentence or right before a name/pet name: ຫວາ (wa/war), ຫວະ (wah), ແຫຼະ (lae), ນຶ/ນື້ (nue, northern for ບໍ), ເບາະ (bc), ຕີ້ (ty), ເດ (day/dey), ເດີ້ (der), ເນາະ (nc/nor), ລະ (la/lah), ນະ (na/nah).',
    'ph is always the soft p (ພ ຜ), never ປ or ບ. A plain p is ປ, or ພ/ຜ by context ("par kun" ພາກັນ); ບ is typed b.',
    'An r after a vowel makes it long: par/phar = ພາ, war = ຫວາ, kar = ກ້າ (long, higher). "ah" at the end is short: lah ລະ, nah ນະ.',
    'Short vs long: ut/ud = ອັດ, ard/art/aat/aad = ອາດ.',
    'Spelled-out tee/tii/ti is the hard t (ຕີ້ ຕິ ຕີ, like Thai ตี); the shortcut t is ທີ່ / ທີ (vun t 2 = ວັນທີ 2).',
    'No tone is written in karaoke; context decides. When nothing decides, tones go in stages: plain → ່ → ້ (ພໍ, ພໍ່, ພໍ້); ໊ ໋ are mostly for expressions.',
    'Formal Lao never puts a tone mark on a syllable ending in ກ ດ ບ (ຕົດ, never ຕົ່ດ). Slang like ເລີ່ດ exists but is not offered.',
    'Lao words do not end in ຟ/ຝ: a final f is gen-Z cuteness for the final p (arf/arff = ອາບ).',
    'ເເ (two ເ) is the same as ແ; ໍ + າ is ຳ. Output always uses ແ and ຳ.',
    'Thai, not Lao: ພີ່ on its own (Lao: ອ້າຍ older brother, ເອື້ອຍ older sister; ນ້ອງຊາຍ/ນ້ອງສາວ younger), ຄັບ, ຈ້າ. ພີ່ນ້ອງ (cousins) is Lao.',
    'Thai borrowings that are used in chat: ຈັກກະຈີ້ (tickle; Lao ກະດຽມ), ໄອ້ສັດ, ເລີ (as a question ending), ເຈ້ (older sister).',
    '"1" stays 1 (shortcut); only neung/nueng become ໜຶ່ງ.',
    'Colors: "see" + a color is ສີ…; ສີອອນ = pink, ອ່ອນ after a color = light (ສີຟ້າອ່ອນ).',
    'English words in a Lao message stay English (office, idea, gym, MV, okie). "game" = ເກມ, "beer" = ເບຍ.',
    'Capitalized word = a name: spaces around it (Yoh hyu… = ໂຢ ເຮັດຫຍັງຢູ່…). Lowercase names cannot be told apart.',
    'Stretched letters (nahh, hunn, happpp) mean the same word; stretch is not kept.',
]
for i, r in enumerate(rules, 1):
    w('%d. %s' % (i, r))
w('')
w('## 3. Spelling table (%d spellings; first meaning = the usual one)' % len(known))
w('')
w('| typed | Lao (usual first) |')
w('|---|---|')
for k in known:
    key, val = k.split('=', 1)
    w('| %s | %s |' % (key, ' · '.join(proper(x) for x in val.split('|'))))
w('')
w('## 4. Word pairs (%d phrases; neighbours here get +2)' % len(phrases))
w('')
w(' · '.join(proper(p) for p in phrases))
w('')
w('## 5. Other lists')
w('')
w('- **Kept as typed (English/chat):** ' + ', '.join(keep))
w('- **Look English but are Lao spellings:** ' + ', '.join(english_like))
w('- **Pet names (make kh = ເຂົາ):** ' + ', '.join(pets))
w('- **Chat words (always count as common):** ' + ' '.join(chat))
w('')
if mem:
    w('## 6. What Frank taught it himself (Settings)')
    w('')
    sp = mem.get('Spellings', {})
    if sp:
        w('**His spellings:** ' + '; '.join('%s = %s' % (k, ' · '.join(proper(x) for x in v)) for k, v in sp.items()))
        w('')
    pr = mem.get('Pairs', [])
    if pr:
        w('**Word pairs he taught:** ' + ' · '.join(proper(p).replace('|', ' ') for p in pr))
        w('')
    used = mem.get('Used', {})
    if used:
        top = sorted(used.items(), key=lambda kv: -kv[1])[:60]
        w('**His most picked readings (spelling → word, times):** ' + '; '.join('%s → %s ×%d' % (k.split('\t')[0], proper(k.split('\t')[1]), v) for k, v in top))
        w('')
w('## 7. Test sentences (confirmed by Frank; all pass now)')
w('')
w('Format: `karaoke => expected | also acceptable`.')
w('')
w('```')
for t in tests:
    if t.strip() and not t.startswith('#'):
        w(t)
w('```')
w('')
w('## 8. Known weak spots')
w('')
weak = [
    'Lowercase names are read as words ("j mi br pai ty" should be ເຈ້ມິບໍ່ໄປຕີ້: ມິ is a name). Needs a list of common nicknames.',
    'Short shortcuts with several meanings rely on word pairs; with no known pair the most common meaning wins.',
    'Only ae (ແ) vs e (ເ) is kept apart when comparing sounds; ue/eu (ຶ ື) vs u (ຸ ູ) and uea (ເ-ືອ) still merge.',
    'Tone lists include spellings made up from the tone rules (shown after every real word).',
    'Audit: of the 1,500 most common Lao words, typed the plain way, 1,026 come first and 1,367 are in the top 3.',
    'Already applied from the first Gemini review: ~440 spellings, ~190 word pairs, 13 fixes, ຫນ/ຫມ/ຫລ → ໜ/ໝ/ຫຼ, fewer word-list pieces (ພະ ທະ…), ແ kept apart from ເ, final s/z → t, a bonus for typed words that make one dictionary word, counting words after numbers, and words before "2".',
]
for x in weak:
    w('- ' + x)
w('')
w('## 9. How to answer (please follow exactly)')
w('')
w('Reply with ONE Markdown file. Use these fenced blocks (leave a block out if you have nothing for it). One item per')
w('line; `#` starts a note. Lao in proper Unicode (ແ not ເເ, ຳ not ໍາ).')
w('')
w('````')
w('```spellings')
w('# typed=lao usual|other|other   # why / example sentence')
w('khao jai=ເຂົ້າໃຈ   # understand: "jao khao jai br" = ເຈົ້າເຂົ້າໃຈບໍ່')
w('```')
w('```pairs')
w('# Lao words that go together, space separated (2+ words)   # note')
w('ເຂົ້າ ໃຈ')
w('```')
w('```fix-spellings')
w('# a table entry whose Lao is wrong: typed=wrong => right   # why')
w('```')
w('```remove')
w('# entries to drop: spelling=word or a pair "ກ ຂ"   # why (Thai, misspelled, nonsense)')
w('```')
w('```tests')
w('# karaoke => expected | acceptable   (new sentences that should work)')
w('```')
w('```rules')
w('# numbered rules about Lao spelling, tones, vowel length, karaoke habits, each with 2+ examples')
w('```')
w('```algorithm')
w('# concrete changes to how sentences are read (section 1), most useful first, with examples it would fix')
w('```')
w('```questions-for-frank')
w('# things only a native chatter can answer')
w('```')
w('````')
io.open(os.path.join(out_dir, 'lao-karaoke-knowledge.md'), 'w', encoding='utf-8').write('\n'.join(o) + '\n')

prompt = '''You are an expert in the Lao language: its script, spelling rules, tones (consonant classes, live and dead
syllables, tone marks), vowel length, and how Lao people write Lao in English letters ("karaoke Lao") when they chat.

The attached file, lao-karaoke-knowledge.md, describes a converter that turns karaoke Lao into Lao script. It was taught
by a native Lao speaker; his rules (section 2) and test sentences (section 7) are confirmed and must keep working.

Please audit it with your knowledge of Lao and suggest a better system:

1. Check every entry of the spelling table (section 3) and the word pairs (section 4): wrong Lao spellings, Thai words
   that aren't used in Lao, misspellings, nonsense pairs, missing common meanings, wrong "usual first" order.
2. Add what's missing: the common karaoke spellings Lao people use in chat (several per word where people vary),
   common words, slang and set phrases, and word pairs that tell ambiguous spellings apart. Aim for the few hundred
   words that matter most in everyday chat. Give an example sentence for anything unusual.
3. Check the rules (sections 1 and 2) against Lao spelling and tone rules; point out mistakes and missing rules
   (with examples), especially about tones, vowel length, final consonants and consonant classes.
4. Look at the weak spots (section 8) and propose concrete changes to the algorithm (section 1) that would fix them,
   most useful first, each with the sentences it would fix.
5. Write new test sentences (karaoke => Lao) that the converter should get right, covering what you added.
6. List questions only a native chatter can answer.

Rules for your answer:
- Do not contradict the confirmed rules or tests; if you think one is wrong for formal Lao, say so in "questions-for-frank".
- Only suggest spellings and words you are confident are real, current Lao. Mark anything uncertain with "# unsure".
- Use proper Unicode Lao (ແ not ເເ, ຳ not ໍາ).
- Reply with ONE Markdown file named gemini-review.md, using exactly the fenced blocks described in section 9.
- At the end of the file, add a short note addressed to Claude summarizing what you changed and why.
'''
io.open(os.path.join(out_dir, 'prompt-for-gemini.txt'), 'w', encoding='utf-8').write(prompt)
print('wrote', os.path.join(out_dir, 'lao-karaoke-knowledge.md'), len(known), 'spellings', len(phrases), 'phrases', len(tests), 'test lines')
