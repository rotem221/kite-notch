# Credits

This page is about the Mac. What the Windows version stands on, with one outside library for speech, is in [its own credits](../Windows/docs/CREDITS.md).

On the Mac, Kitte has no third-party code packages. Its code uses only the frameworks that come with macOS, and the brain is the Claude Code or Codex that the user installs. It shows no logo of theirs, only plain symbols from macOS.

While building Kitte we read the public source of [Freefall](https://github.com/walidboulanouar/freefall) to learn how a voice-and-screen agent can start acting early. Its license:

```text
MIT License

Copyright (c) 2026 Freefall contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The build and icon scripts (`build.sh`, `tools/make_icon.sh`) and `Info.plist.in` started from the app template in [bama](https://github.com/daveebbelaar/bama). Its license:

```text
MIT License

Copyright (c) 2026 Dave Ebbelaar

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The logo and the web page use two free fonts under the SIL Open Font License 1.1: [Bricolage Grotesque](https://github.com/ateliertriay/bricolage) and [Rubik](https://github.com/googlefonts/rubik). The page carries smaller copies of them, made by `tools/site/fonts.py`, with their licenses in [`site/fonts`](../site/fonts).

Kitte is an independent project. It is not made, approved or sponsored by Anthropic, OpenAI, Apple or Microsoft.
