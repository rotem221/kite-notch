# Helping with Kitte

Bug reports, ideas and pull requests are welcome, in English or in Hebrew.

- **A bug:** open an issue with what you asked, what happened, and your system and its version. Leave out private things: screenshots of your screen, names, messages.
- **A security problem:** please don't open an issue. Use "Report a vulnerability" in the repository's Security tab.
- **A change:** keep it small and about one thing. Every text people see is written in both languages, `say("עברית", "English")`; if you know only one, write it and say so. Run the tests first:

```bash
swift test --scratch-path "$HOME/Library/Developer/Kite Public/test" --filter KitteKitTests
```

- Approvals and blocked apps (`SafetyPolicy`) protect people. A change that loosens them needs a good reason and a test.
- Test sentences are made up, never taken from real mail or conversations.

What you contribute is shared under the project's license, [GPL-3.0](LICENSE).

## The web page

The page is in [`site`](site), in English and Hebrew. Its words are in [`tools/site/build.py`](tools/site/build.py), and those of the terms, privacy and accessibility pages in [`tools/site/words.py`](tools/site/words.py). When Kitte changes what it sends or keeps, change the privacy page too, and the terms if they are affected. After a change, run:

```bash
python3 tools/site/build.py
```

The film and the pictures are drawn from the app's own shapes and cards by [`tools/make_film.sh`](tools/make_film.sh).
