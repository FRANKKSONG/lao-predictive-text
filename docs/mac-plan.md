# Predictive Text for Mac: plan

Goal: the same app as on Windows (floating suggestion bar near the cursor, grey inline text, karaoke → Lao,
English/Thai/Lao word guesses, Lao spelling check, Settings with the Lao tree map, learning from chats,
Claude/Jev), for Apple-chip Macs (M1 and newer) first. For Frank, a friend, and later the public.

## In short

1. **Split the app in two (done on Windows, no Mac needed).** The "brain" (karaoke rules, word lists,
   suggestions, spell check, learning) becomes its own part that runs on both Windows and Mac. The Windows app keeps
   working exactly the same.
2. **Build a small Mac "shell" around the same brain**: the floating bar, reading keys, finding the cursor,
   inserting text, Settings. This part is new code for Mac (Swift).
3. **One set of rules for both.** Every rule Frank teaches lands in the brain, so Windows and Mac always agree, and
   a Windows backup can be restored on the Mac.

## What can be reused, what is new

| Part | Now (Windows) | Mac |
|---|---|---|
| Karaoke → Lao (Karaoke.cs), suggestions (LaoSuggest.cs), Lao check (LaoChecker.cs), IPA (LaoIpa.cs) | C# | **same code** |
| Word lists (Lexicon, tsv.gz), learned words (Model.cs), Lao teachings (LaoMemory.cs, lao-teachings.json) | C# | **same code** |
| Learn from chats (ChatImport.cs), Claude/Jev (CloudLearner.cs) | C# | **same code**; keys in the Mac Keychain instead of Windows DPAPI |
| Lao/Thai word splitting (Segmenter.cs, Windows `icu.dll`) | ICU | **same code**, Mac's own ICU (`libicucore.dylib`, same functions) |
| English spelling fixes (Speller.cs, Windows spell checker) | Windows API | new: macOS spell checker (NSSpellChecker) |
| Reading keys (InputHooks.cs) | keyboard hook | new: CGEventTap (needs Accessibility + Input Monitoring permission) |
| Finding the cursor (CaretLocator.cs) | UI Automation | new: Accessibility API (AXUIElement: selected text range → bounds) |
| Floating bar (SuggestionWindow.cs) | layered window | new: non-activating floating NSPanel with blur (NSVisualEffectView) |
| Grey inline text (GlyphAtlas, ghost overlay) | overlay window | new: overlay panel at the cursor (hardest part, comes later) |
| Inserting text (Keyboard.Send, paste for Google Docs) | SendInput | new: CGEvent typing / Accessibility "set selected text" / paste fallback |
| Settings window + Lao tree map | WPF | new: SwiftUI (map redrawn with SwiftUI Canvas, same layout rules) |
| Installer | setup.exe | new: .dmg, drag to Applications, then a permissions screen |
| Local AI (llama.cpp) | Windows build | later: llama.cpp Mac build (fast on Apple chips) |

How the two talk: the brain is compiled for Mac with .NET NativeAOT into a library (`libptcore.dylib`, no .NET
install needed on the Mac). The Swift shell calls a few functions: "keys typed so far → suggestions", "picked this",
"convert this karaoke", "check this Lao".

## Phases

**Phase 0 — prepare on Windows (no Mac needed, about 1 session)**
- Move the brain files into a separate project `PredictiveText.Core` (plain .NET, nothing Windows-only). Replace the
  few Windows bits inside them (WPF timers in LaoMemory/Model saving, DPAPI keys, icu.dll name) with small switches.
- A command-line test runner for the core (the same karaoke / Lao check / word-guess tests).
- Optional: free GitHub macOS build machine runs those tests on a real Mac every time → proves the brain works on
  Mac before anyone owns one.
- Windows app: same features, all tests still pass, new installer.

**Phase 1 — first usable Mac version (needs a Mac to test, about 2–4 sessions)**
- Menu-bar app (icon at the top of the screen), start at login.
- Welcome screen that asks for the two permissions (Accessibility, Input Monitoring) with pictures of where to click.
- Reads typing, shows the bar near the cursor, ↓/→/Space to pick like Windows, inserts the pick.
- Karaoke → Lao (select text or as you type), English/Thai/Lao word completion and next words.
- Skips password fields (macOS "secure input").

**Phase 2 — Settings (about 2 sessions)**
- Pages like Windows: General, Languages, Appearance, Snippets, AI (Claude/Jev keys in Keychain), Learned words
  (Back up / Restore — a Windows backup works on the Mac), Learn from your chats.

**Phase 3 — the rest (about 2–3 sessions)**
- Grey inline text at the cursor, the Lao spelling-check fix item, the Lao words tech-tree map, Google Docs paste rule.

**Phase 4 — share it (about 1 session + Apple's waiting time)**
- Apple Developer account ($99/year): sign + notarize so it opens with no warning; .dmg download.
- Automatic updates (Sparkle), Intel Mac build if anyone needs it, local AI.

Without the $99 account it still works: each person opens it once via System Settings → Privacy & Security →
**Open Anyway**. Fine for a friend, not nice for the public.

## What Frank needs to have

- **A Mac to test on** from Phase 1: his own later, or a friend's M1 (macOS 13 Ventura or newer). Building the Mac
  app also needs Xcode (free) on that Mac.
- Phase 4: an Apple Developer account.
- Optional now: a GitHub account, for the free Mac test machine in Phase 0.

## Known hard spots (Mac limits, not bugs)

- **Permissions**: macOS makes every user allow Accessibility and Input Monitoring by hand once. Can't be skipped.
- **Finding the cursor**: native Mac apps report it well. Chrome/Brave and Electron apps (Discord, Messenger,
  WhatsApp desktop) report it only partly → the bar may sit at the text box or the mouse instead of exactly at the
  cursor (same trick list as the Windows CaretLocator, rebuilt for Mac).
- **Grey inline text**: needs the app's font and exact cursor spot; works in fewer apps than the bar.
- **Google Docs** garbles fast typed Lao on Mac too → the same paste rule.

## Start order when ready

1. Phase 0 on Windows (can start any time).
2. Borrow the friend's M1 for one evening to try Phase 1.
3. Then Phases 2–4 as needed.
