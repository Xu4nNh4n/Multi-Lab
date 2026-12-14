# Source references

RoALT by inspectsoftware, commit 3731c68c92486b3323f6c0ea786364c5b2551d06:
https://github.com/inspectsoftware/RoALT

Its screenshots and source were read as references for the native WinForms
layout and documented Windows scheduling/startup-settings techniques. RoALT
binaries, dependencies, installer and scripts are not executed or bundled.
The Event-name Mutex and shared-login file protection in version 0.29.0 also
use RoALT's multi-instance implementation as a source reference. The local
C# implementation does not read or import RoALT's vault. The explicit cookie
vault added locally in 0.32 is independent and only stores cookies pasted by
the user. Version 0.33 also references the upstream dashboard spacing, card
hierarchy and theme states; its native controls are implemented in this repo.
Original reference text/images under artifacts/roalt-performance-3731c68 are
kept for this local source study. The C# implementation is maintained here.

MIT License

Copyright (c) 2026 inspectsoftware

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
