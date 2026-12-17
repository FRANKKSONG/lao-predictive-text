# ຄໍານໍາ - Lao Predictive Text (Beta 0.38.72)

Word suggestions and inline completion for all of Windows, in English, Thai and Lao. It learns how you write and keeps everything on your PC.

## Install

1. Run `installer\PredictiveText-Setup-0.38.72-beta.exe` and click **Yes** on the admin prompt (it installs to Program Files).
   If Windows says "Windows protected your PC", click **More info → Run anyway** (the app isn't signed by a known publisher).
   Setup works on any Windows 10/11 PC; if the PC doesn't have Microsoft's .NET 8 Desktop Runtime yet, setup downloads
   it from Microsoft and installs it first (about 55 MB, needs internet once).
2. Optional, only on your own PC, to show suggestions in Start/Search (on someone else's PC, skip this: trusting the
   certificate lets whoever made it sign programs that PC will trust): click **Trust certificate…** → **Install Certificate** → **Local Machine** →
   **Place all certificates in the following store** → **Browse** → **Trusted Root Certification Authorities** → **Finish**,
   then **Check again**.
3. Click **Install**. The welcome screen opens when it's done.

Start/Search support needs uiAccess: Windows only runs it for signed apps in Program Files whose certificate is trusted.
The certificate is self-signed and made on this PC; its private key stays in your Windows user certificate store.

To uninstall, use **Settings → Apps → Installed apps → ຄໍານໍາ - Lao Predictive Text → Uninstall**.

## Beta for testers

The first start shows a **welcome screen** (dark by default) in 7 steps, after a short ສະບາຍດີ animation (click or any key skips it): a short animation of how it works, light or
dark look, which languages to turn on (English recommended; someone already using the app keeps their languages), the
keys with a **Try it here** box that uses the real suggestions, how to teach it your own words (with an animation), a few cautions, and how
to report problems, with a note on security and privacy. **Settings → General → Show the welcome screen again** reopens it.
A new install starts with the developer's own learned words (words used 2+ times, with which words follow which) and Lao
teachings; they show in Learned words and can be forgotten like any other.
This beta has no AI features. It goes online for two things only: checking GitHub for a new version, and counting how many PCs use it (see Privacy). Both have a switch in **Settings → General**.
**Settings → General → App language** switches every screen between English and ລາວ. The Lao texts are in
`source\Ui\lao-ui.tsv`, one `English<TAB>Lao` line each: fix any of them and rebuild.
**Settings → Report a problem** has one optional box and **Export report**: it saves a Markdown file in `Documents\ຄໍານໍາ reports` (app version, Windows version, settings without snippets, the app's error log; never typed text) and shows it, to send to anousone.singsouvong@gmail.com. Nothing is sent by the app itself.

## Use it

- Type anywhere. The suggestion bar shows up under (or above) your cursor.
- **Bar below the text:** press **↓** to move into it, **← / →** to pick, **Space** to insert, and **↑** to go back.
- **Bar above the text:** the same, but **↑** moves into it and **↓** goes back.
- **Grey text after the cursor** ("dinos|aur"): press **→** to finish the word.
- **Fix sentence** (English): when it spots mistakes, the bar shows each fix on its own (e.g. "teh → the", "could of → could have", "their → there"), so you see what would change and pick only the ones you want, plus "Fix all (3)" when there are several. It uses the spell checker built into Windows plus a few rules (i → I, capitals after a full stop, "the the", dont → don't, spacing), and grammar the way checkers worked before AI: common mistakes (could of → could have, a hour → an hour, she go → she goes, they was → they were, more better → better) a past time with a present verb (I go there yesterday → I went there yesterday), and words that sound alike, picked by the words around them from real English text (their / there / they're, your / you're, its / it's, then / than, to / too, weather / whether, quiet / quite, piece / peace ...). It only changes what it's sure of, and only in English sentences (never karaoke Lao). Settings → English spelling: British (colour, organise) or American (color, organize).
- To open Settings, open **Predictive Text** from Start. It runs hidden in the background.

Turn off the Windows built-in bar so you don't get two: Settings → Time & language → Typing → turn off **Show text suggestions when typing on the physical keyboard**.

## Settings window

- **General**: on/off, start with Windows, tray icon (off by default), bar position, inline completion, next-word guessing, number of suggestions, pause in fullscreen apps, ignored apps.
- **Appearance**: Acrylic / Blur / Solid, light/dark, tint color, opacity, accent, corners, spacing (Compact / Standard / Roomy), distance from the text, shadow (None / Soft / Windows), text size, grey-text strength, show/hide the → key hint. A live preview updates as you change these.
- **Snippets**: triggers like `;email` that fill in your text. `{date}`, `{time}` and `{clipboard}` are supported.
- **Learned words**: search or forget words, teach it from a text file, or forget everything.

## Learn with Claude (online, optional; not in the beta)

Turned off in the beta builds (`source\Features.cs`: `Ai = false`). With it on, Settings → AI → **Learn online (Claude, Jev)**: off unless you turn it on, and only while you're online. Two key slots,
both stored encrypted for your Windows account: a Claude API key (console.anthropic.com) and a Jev key (TypeSafe,
console.typesafe.ai). Ranking with Jev, Claude Haiku 5.5 or Claude Opus 5.5; learning with Haiku or Opus. The model ranks the Lao options the bar offers for a karaoke word by how
sure it is (its pick is marked ✦), and learns from the words you pick: other spellings and word pairs, saved into your
Lao words (logged in claude-learned.json; "Undo what it learned" takes it all back). Sent: only the karaoke word, its Lao
options and the few words before it; never English text, password boxes or ignored apps.

## Learn from your chats

Settings → Learned words → **Learn from your chats**: pick the folder of an Instagram or Facebook data download. It
counts which words you and your friends use and which word comes after which (English, karaoke, Lao, Thai); only those
counts are kept (chat-import.json, so **Take it back** can undo it), never the messages. Words need 3 uses to count.
That also feeds **karaoke autocomplete**: typing "saba" offers ສະບາຍ / ສະບາຍດີ in the bar and the grey rest of the
karaoke word inline.

## Move to another PC

Every install starts with the Lao teachings built in (spellings, word pairs and rankings taught in the Lao words map;
`tools\make-lao-teachings.py` copies them from lao.json into `source\Lexicon\lao-teachings.json`; never typing counts).
Your own learned words travel separately: Settings → Learned words → **Back up…** saves model.json, lao.json,
chat-import.json, claude-learned.json and settings.json into one zip; **Restore…** on the other PC loads it and restarts.
API keys aren't in it (Windows locks them to the PC and account): paste them again. The backup has counts from your
chats, so don't share it.

## Languages

Settings → **Languages** has English, Thai and Lao each on their own: word suggestions, the next-word guess and the grey
inline word can be turned off per language (the switches in General still turn them off everywhere). English also has
"Offer to fix the sentence"; Lao has "Karaoke to Lao" and "Check Lao spelling".

## Thai and Lao

These languages have no spaces between words, so it uses the word breaker built into Windows (ICU) to find words as you type. It ships with a starter list of common words and learns the rest from you. Picking a Thai/Lao word doesn't add a space, and it then guesses the next word.

**Thai to Lao**: Thai letters get Lao in the bar instead of Thai suggestions: the word Lao people say (อะไร → ຫຍັງ), or the same word in Lao spelling (โรงเรียน → ໂຮງຮຽນ, เฮ็ดหยัง → ເຮັດຫຍັງ). Selected Thai text works too. Choose **Turn into Lao** (the default) or **Predict Thai** on the welcome screen or in Settings → **Languages**. The words are in `source\ThaiLao.cs`, the checks in `tools\thai-tests.txt`.

**Karaoke to Lao**: type Lao in English letters ("kh y bah hrd barn"), then select it: the bar offers it in Lao script (ຂ້ອຍຍັງບໍ່ຮອດບ້ານ), plus the next most likely reading. It knows chat shortcuts (kh, ph, br, y, c, kl, hg hn…) and words that go together, keeps English words as typed, and can be turned off in Settings. While you type a karaoke sentence the bar also offers each word in Lao with all its tones (haeng → ແຮງ, ແຫ່ງ, ແຫ້ງ, ແຮ້ງ); right after a Lao word (or when you click or arrow onto one) it offers that word's other tones to swap in.

**Check Lao spelling**: when what you've written in Lao has a mistake, the last item in the bar fixes it (ໃປ → ໄປ, ນ່າຮັກ → ໜ້າຮັກ, ຕົ່ດ → ຕົດ, ມວ່ນ → ມ່ວນ, ຫນ → ໜ, ລາຄາ100ກີບ → ລາຄາ 100 ກີບ). Click a Lao word or select Lao text to fix just that. The rules come from the Ministry of Education textbook ໄວຍາກອນລາວປັດຈຸບັນ (2022): the 30 words with ໃ, tone marks on ກ ດ ບ endings, letters typed in pieces (ເເ, ໍ + າ), its list of common misspellings, spacing around numbers and punctuation, and ບໍ່? / ບໍ? at the end of a question. It can be turned off in Settings.

**Fix ໄ / ໃ as you type**: ໃ in a word that isn't one of the 30 ໃ words becomes ໄ once the word is typed (ໃປ → ໄປ, ໃດ້ → ໄດ້; ໃຈ, ໃຫ້, ໃຫຍ່ stay). And the everyday ໃ words get ໃ right away when typed with ໄ (ໄຈ → ໃຈ, ຢູ່ໄນ → ຢູ່ໃນ): ໃຈ ໃນ ໃຊ້ ໃສ່ ໃດ ໃຜ ໃກ້ ໃຫ້ ໃຫຍ່ ໃໝ່ ໃບ (ໃບ only once the next letters show a ໃບ word: ໃບໄມ້, ໃບຂັບຂີ່; ໄບເດັນ, ໄບເບິນ stay). It waits while the letters could still be a real ໄ word (ໄດ → ໄດ້), never touches words that are right with ໄ (ໄຂ່, ໄຂ້, ໄຫຼ, ໄໝ, ໄຕ້, ຮ້ອງໄຫ້), and a fix you change back by hand stays. Tests: `tools\maimuan-tests.txt`.

In Lao text the bar stays out of the way: no suggestions while the cursor is inside Lao text (only at the end of a sentence or paragraph), and a correct Lao word gets no tone options when you click it; only mistakes get a fix. An empty box's grey hint ("Aa", "Message…") is ignored.

Microsoft Office (Word, PowerPoint, Outlook, OneNote, Excel…) and Google Docs/Sheets/Slides garble Lao typed in one fast burst. In Word the Lao goes straight into Word's selection through Word itself (no keys, no clipboard, one Ctrl+Z); elsewhere it goes in by pasting; whatever you had copied is put back right after and the pasted text is kept out of clipboard history (Win+V).

**Lao words map** (Settings): the spellings you type and the Lao words they mean, as a tech tree from left to right: click a word and its branches (what comes next, longer words, how you type it, what a spelling means) open in a new column, as deep as you like; every column stays visible, the path you took glows gold, the mouse wheel scrolls left/right and you can drag to look around. Hover a branch to rank it closer (▲) or further (▼) or remove it (✕); "+ add" adds a meaning, a spelling or a word before/after. Your ranking of the words after a word is what the converter and the next-word guesses use first. Type Lao letters in its search box (ຫຼ) to see what the bar suggests for them and rank, add or remove those words; your order leads in the bar, also when you have typed more of the word. The tree always shows what the bar itself would suggest (the same code), and Teach it has "Doesn't mean it" to unlearn a wrong meaning (saphai ≠ ສະໄພ້). Click a word to make another meaning the usual one, remove or add meanings and word pairs, or teach a spelling or a whole sentence (ph muk kin y hun → ເພິ່ນມັກກິນຫຍັງຫັ້ນ). Fixing a word in your text (click it, pick another tone) teaches it too. It also learns from every conversion you pick (kept in lao.json: words and counts only).

**Spelling on click** (off by default: Settings → General → Suggestions when you click a word): click or arrow onto a word and the bar offers fixes (English spelling, Lao tones, karaoke in Lao); picking one replaces the whole word. Off, the bar only shows while you type, never over text you are reading or editing, and not while you type inside a word.

## Privacy

- It never shows or learns in password boxes, fullscreen apps/games, or ignored apps.
- It only learns plain words: anything with digits is skipped.
- Data lives in `%APPDATA%\PredictiveText\` (`model.json` = learned words, `settings.json`).
- Setup only installs the app itself (and, if missing, Microsoft's .NET 8 runtime, run only after Windows confirms
  Microsoft's signature on it). No ads. What you type never leaves the PC.
- **Counting:** so the developer knows how many PCs use the app, it downloads a tiny file from this GitHub page once when installed,
  once per version and once a week while it runs, and GitHub's download counter goes up by one. No name, no ID and nothing you
  type is sent (GitHub sees the internet address of the request, as with any download). Nothing is counted until the welcome
  screen has told you about it. Turn it off: **Settings → General → Count this PC**. The code is `source\UsageCount.cs`.
- The built-in word lists are unpacked once into `%LOCALAPPDATA%\PredictiveText\lexicon\` (about 9 MB, rebuilt after each update) and read straight from there (memory-mapped), so they take almost none of the app's own memory. Each file is checked when it's opened; a damaged one is rebuilt.

## Credits

The starter word lists (words, how often they're used and which words follow which; no sentences are shipped) come from:

- English, Thai and Lao: the [Leipzig Corpora Collection](https://wortschatz.uni-leipzig.de) (CC BY).
- Thai and Lao: Wikipedia (CC BY-SA).
- Lao: [SEA-CommonCrawl](https://huggingface.co/datasets/sailor2/sea-commoncrawl) by the Sailor2 team (ODC-BY), Lao web text from Common Crawl.
- Lao dictionary words (which words are real): Google [language-resources](https://github.com/google/language-resources) Lao spelling list (Apache-2.0) and the Lao-English dictionary by the E-Government Center, Ministry of Posts and Telecommunications of Laos (MIT), built with `tools\make-lao-dictionary.py`.
- Lao font: [Noto Sans Lao](https://fonts.google.com/noto/specimen/Noto+Sans+Lao) by Google (SIL Open Font License 1.1), built into the app (the suggestion bar uses Windows' own Lao font unless Settings → Appearance → Lao font in the bar is set to Noto Sans Lao).
- Thai dictionary words: [PyThaiNLP](https://github.com/PyThaiNLP/pythainlp) `words_th.txt` (CC0), built with `tools\make-thai-dictionary.py`.

## Build

Needs the .NET 8 SDK. One command builds the app and the installer:

```
powershell -ExecutionPolicy Bypass -File tools\build.ps1
```

`tools\make-icon.ps1` regenerates `source\app.ico`.
