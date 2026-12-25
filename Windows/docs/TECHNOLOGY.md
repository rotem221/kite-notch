# Why C# and WPF

Decided on December 25, 2026, after checking the code and what is published. Two ways were weighed.

| | Swift core on Windows, native shell | C# core and shell (chosen) |
|---|---|---|
| Core that is used as is | about 10,500 lines and their tests. The 11 files that import `CoreGraphics` need only points, rectangles and transforms, so they would port easily | none: it is written again, and the Swift tests are ported as the proof |
| How shell and core meet | the Mac app uses 130 of the core's 191 types, in 815 places, directly and in the same thread. Across two languages all of this becomes a bridge that has to be written and kept | one language, one process, no bridge |
| Built and tested from this Mac | the core's tests run on the Mac, but nothing for Windows can be compiled here without a Windows SDK | the core's tests run here, and the **whole Windows app compiles here** (`EnableWindowsTargeting`), so mistakes of type and name are found before a PC is |
| Reaching Windows | Windows calls from Swift go through C headers or a generated projection that few people maintain | Windows calls, UI Automation and Windows Runtime come with the SDK |
| Two platforms over time | one core, two shells | two cores: a change in the Mac core has to be made here too. This is the price. It is kept low by same files, same names and same tests |
| Size | Swift runtime and Foundation beside a shell | .NET beside the app, so nothing has to be installed first |

**Would the answer be the same without the Mac?** Yes; this was weighed again on Windows' own merits. C# is Microsoft's main language for desktop apps, and UI Automation, Windows Runtime and the Win32 calls are all within its reach. C++ starts a little faster but takes longer to write and is easier to get wrong; in Kitte nearly all the waiting is for the brain, not for the language.

**WPF and not WinUI 3:** Kitte is made of floating, see-through windows that the mouse passes through and that never take the keyboard. WPF has made such windows for years. In WinUI 3 there is no official way: [the drawing is done where the window cannot see it, so clicks do not pass through see-through parts](https://github.com/microsoft/microsoft-ui-xaml/discussions/10746), and it takes workarounds that a Windows update can break. The price: one community test, on .NET 8, saw WinUI 3 start about half a second sooner. Kitte starts once, with the computer. (A side benefit: WPF also compiles on the Mac.) Microsoft [goes on developing WPF in .NET 10](https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net100).

## Speech in Hebrew

This was the open question, and it has an answer.

| What exists | Hebrew | As it is said | On the PC itself |
|---|---|---|---|
| Windows' own recogniser (`Windows.Media.SpeechRecognition`) | not found in any list of Microsoft's; it can only be asked on a PC | yes | partly |
| Windows AI Speech Recognition (preview, 2026) | no, English only at first | yes | yes |
| Azure Speech | yes | yes | no: a cloud account and a key |
| Whisper trained on Hebrew (ivrit.ai) | yes, very good | no: whole sentences | yes, but heavy without a graphics card |
| **`zipformer2-66m-streaming-he`** with sherpa-onnx (chosen) | **yes** | **yes**, in steps of 1.28 s | **yes**, 72 MB, processor only |

Its author reports 5.3 and 8.8 percent wrong words on ivrit.ai's two test sets for this very file, against 5.3 and 7.1 for the large Whisper. These are the author's numbers and were not measured by us. Two limits he names: English words inside a Hebrew sentence come out spelled by ear, and numbers come sometimes as words and sometimes as digits. Kitte's brain is already told that names arrive misheard.

**Tried here** (December 25, 2026, on the Mac, with seven sentences spoken by the Mac's own Hebrew voice, not by a person): the commands came out right, the name "קייט" too; "מייל לדנה" and "כרום" were misheard. About 0.03 s of processor time per second of speech. This says that it works, not how well it hears people.

**Sooner than 1.28 s:** Kitte listens with the same model four times over, each 0.32 s behind the one before, so new words come every 0.32 s. In the same trial "עצור" was heard after 0.80 s instead of 1.44 s, for about 0.1 s of processor time per second of speech.

English: `sherpa-onnx-streaming-zipformer-en-2023-06-26`, 73 MB, the same engine, steps of 0.32 s.

The files are fetched at the first run, from a fixed version, and their fingerprints are checked. Sound never leaves the PC.

Licences: the Hebrew model is CC BY 4.0 (Yakov Kolani, on data of ivrit.ai), the English one and sherpa-onnx are Apache 2.0. The credits page names them.

## Sources

- [zipformer2-66m-streaming-he](https://huggingface.co/ivrit-ai/zipformer2-66m-streaming-he)
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)
- [Windows AI Speech Recognition, announced at Build 2026](https://blogs.windows.com/windowsdeveloper/2026/06/02/build-2026-furthering-windows-as-the-trusted-platform-for-development/)
- [Which languages a PC's own recogniser has](https://learn.microsoft.com/uwp/api/windows.media.speechrecognition.speechrecognizer.supportedtopiclanguages)
