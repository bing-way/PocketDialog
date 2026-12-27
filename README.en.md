# PocketDialog

**Open a file from a phone camera. Send an export back from Save As.**

[Download the Windows x64 preview · 3.2 MB](https://github.com/bing-way/PocketDialog/releases/download/v0.2.0/PocketDialog-0.2.0-Windows-x64.zip) · [Watch the 22-second demo](https://github.com/bing-way/PocketDialog/releases/download/v0.2.0/PocketDialog.mp4) · [Release notes](https://github.com/bing-way/PocketDialog/releases/tag/v0.2.0) · [中文](README.md)

![Local walkthrough of a three-page PDF and a return receipt](media/demo.gif)

Imagine a desktop form that accepts **one PDF under 100 KB**. You have three sheets of paper. In the Windows file picker, press **Ctrl + Alt + J**. On your phone, scan the QR code, capture or choose the pages, sort and rotate them, and set the size limit. The phone builds a PDF and checks its final byte count. After approval on the PC, PocketDialog fills the original dialog with the path. You choose when to click **Open**.

The shortcut also works in supported **Save As** dialogs. PocketDialog suggests a fresh local folder, waits for the exported file to settle, then asks before offering the file to the paired browser. Save the download before starting the next transfer.

## Try it without a phone

The current app and browser UI are in Simplified Chinese. The video shows a local browser simulation using real Windows file dialogs.

1. Extract the entire ZIP, keeping the `engine` folder next to `PocketDialog.exe`. Run the executable and choose **本机走一遍** (local walkthrough).
2. In the browser choose **多张照片合成 PDF** (photos to PDF), then **用三张示例材料体验** (use three samples). Choose **小于 100 KB**, build the PDF and press **发给电脑确认**.
3. Check that both six-digit codes match. Choose **接收并填入** on the PC, review the filename in the original dialog and click **Open**.
4. Choose **接着试另存为** to try sending a sample receipt back to the same browser. Approve the transfer, receive the file in the browser, then save it.

For a real phone, choose **连接手机** on the PC and select the private IPv4 adapter on your trusted network. Bring up a supported file dialog and press the shortcut. The phone needs a browser. No phone app, account or public relay is required.

## Boundaries

- Windows x64 and .NET Framework 4.8. This preview is unsigned. Standard Windows file dialogs are supported selectively. Custom dialogs and elevated apps may need a manual fallback.
- Loopback is the default. Pairing is for one browser page, lasts up to ten minutes and requires approval for each file. The file limit is 128 MiB. Photo PDFs allow up to 12 pages. Review legibility after compression.
- The PC keeps received files and staged exports in `%LOCALAPPDATA%\PocketDialog`. Closing the app ends the connection and releases the shortcut. It does not remove your files.
- The QR fragment carries a fresh key. File data and names use [NaCl secretbox](https://pkg.go.dev/golang.org/x/crypto/nacl/secretbox). The initial page and scripts load over HTTP, so an active network attacker could replace them. Use only on a trusted LAN with non-sensitive files. Never publish the pairing URL or QR code.
- Tested locally with real Windows dialogs, Edge, Chromium and mobile-sized Chromium views. Physical Android and iOS devices, camera capture and device-to-device Wi-Fi have **not** been verified yet.

## Build and test

On Windows x64, use .NET Framework 4.8 and Go 1.26 or newer. The build uses vendored Go modules and bundled browser scripts.

```powershell
.\build.ps1 -OutputDir "$PWD\out"
.\package.ps1 -BuildDir "$PWD\out" -ZipPath "$PWD\PocketDialog-preview.zip"
.\test\verify.ps1
```

[Verification notes](test/README.md) · [Third-party dependencies](THIRD_PARTY.md) · [Report compatibility](https://github.com/bing-way/PocketDialog/issues)

Please share the desktop app, Windows version, phone browser and failing step. Keep QR codes, full paths and personal files out of issue reports.
