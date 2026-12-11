# KSeF Stamper: notes for Claude

C# command-line tool that stamps the QR codes required by KSeF (the Polish e-invoicing system) on invoice PDFs, in batches. It is called by the author's "Connector" program, which waits for the log files Stamper writes.

This repository is public. Never commit real invoices, customer names or local paths.

## Where things are

- `Stamper/Program.cs`: arguments, configuration, main loop, result logging
- `Stamper/Stamp.cs`: all PDF and QR work (`Stamp`, `PlaceQR`, `MaskDate`)
- `Stamper/StepfileLogger.cs`: `*.done` / `*.fail` files for the Connector
- `Stamper/Stamper.xml`: default configuration; the `config` argument selects another file (intended use: one file per layout)
- `Stamper/doc/Opis.md`: user documentation; `Stamper/Spis zmian.txt`: changelog, newest entry last
- `Publish-Release.ps1`: builds Release into `Releases/<version>/`, zips it and publishes a GitHub release with tag `v<version>`; the notes come from the version's entry in `Spis zmian.txt`. `-DryRun` only builds and zips. The author runs the real publish.

## Conventions

- Code comments, program messages, documentation, changelog and commit messages are in Polish. The author talks to Claude in English.
- C# is indented with tabs. Each method has a comment above it describing its purpose and arguments (`//Argumenty:`).
- Line endings are CRLF. Encodings differ, so keep each file's own:
  - **windows-1250**: `Stamper/doc/Opis.md`, `Stamper/Spis zmian.txt`, `Stamper/Testy/*.txt`
  - UTF-8 with BOM: `*.cs`, `*.csproj`, `*.sln`, `*.config`, `*.ps1` (Windows PowerShell 5.1 needs the BOM for Polish characters)
  - UTF-8 without BOM: `Readme.md`, `Uwagi.txt`, `Stamper.xml`, `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`
- `sed -i` in Git Bash strips the CRs, and shell heredocs can mangle backslashes in paths. After a scripted edit, check `git diff`.
- For a new version, update `Properties/AssemblyInfo.cs`, `Spis zmian.txt` and, if behaviour changed, `Opis.md`.

## Build

.NET Framework 4.7.2, old-style csproj with `packages.config`, Visual Studio 2022 (no .NET 10 SDK). From PowerShell in the repository root:

```powershell
$ms = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe'
& $ms KSeF-Stamper.sln /t:Restore /p:RestorePackagesConfig=true
& $ms KSeF-Stamper.sln /p:Configuration=Release
```

`Stamper.xml` is copied to the output folder with "Copy if newer" (the author's choice), so a copy edited in `bin` stays until the project's file changes.

Deploy the whole output folder, including `Stamper.exe.config` (it holds the generated binding redirects).

## Dependencies and licences

Stamper is MIT since 2.2.0 (up to 2.1.1: AGPLv3, because of iText). Use only dependencies whose licence allows this, and list them in `THIRD-PARTY-NOTICES.txt`.

- **PDFsharp-GDI is pinned to 6.2.4**, the last stable MIT version. 6.5.0 and later are AGPL/commercial: do not upgrade, and do not copy fixes from them. If a fix is needed, patch the 6.2.4 source and build it.
- `PdfSharp.Cryptography`, `PdfSharp.WPFonts` and `System.Security.Cryptography.Pkcs` are deliberately not referenced. They are only needed for signing, and Pkcs 8.0.1 has known vulnerabilities.
- QRCoder comes from NuGet and may be upgraded; check the licence first.
- The Microsoft 10.0.x packages are used through their `lib\net462` builds. They do not need .NET 10.
- The author wants dependencies to stay patchable because of the EU Cyber Resilience Act (main obligations from 11 December 2027).

## Behaviour to preserve

- Steps for each invoice, in this order: stamp, second copy (`ccopy`), delete the source (`RemoveSourcePdf`). The copy is made from the result file. `Steps` flags track requested and completed steps, and `LogStepResults` relies on their order.
- **One log write per invoice.** A `*.done` file that appears twice disrupts the Connector.
- If the result PDF exists, the outcome is always `*.done`. A failed copy or delete only adds `UWAGA:` lines.
- The PDF is written to `*.pdf.tmp` in the `result` folder (not in `%TEMP%`; the author's decision) and then replaces the target with `MoveFileEx`.
- The source is never deleted when `source` is the same folder as `result` or `ccopy`.
- Exit codes: 0; 1 when no invoice was stamped; -1 for a critical error.
- The certificate code (QR II) is added only to `OFFLINE` invoices.
- The mask is drawn before the QR codes, so it cannot cover them. It hides the text but does not remove it from the file.
- `last-page`: 0 = first page, 1 = last page, -1 = new page added at the end. With `-1` for INVOICE, use `1` for CERTIFICATE to put both codes on the added page.
- Pages are drawn with `XGraphicsPdfPageOptions.Append`, which wraps the existing content in q/Q. WebView2 PDFs need this.

Known limits: damaged PDFs (bad xref, junk before the header) give `*.fail`; there is no special handling of pages with `/Rotate` or an offset page box.

## Testing

There are no unit tests. Stamp the sample PDFs and check the results:

```powershell
Stamper\bin\Release\Stamper.exe ..\..\Testy\cmd.txt options verbose
```

- Relative paths are resolved from the folder of `Stamper.exe`. Results go to `Stamper/Testy/results` (ignored by Git).
- Git keeps only the 25 official KSeF samples (`FA_*_Przykład*`) in `Testy/pdfs`. The author also keeps real invoices there, which are ignored.
- `Stamper.xml` and `Testy/cmd.txt` often contain the author's local test settings. Do not commit changes to them unless asked.
- After changing a PDF or QR library, compare text and layout with the previous build, and decode the QR codes to check that they match the links in `cmd.txt`. QRCoder 1.9.0 splits a link into several segments, so a decoder must support that.
- Some sample names differ in case between Git and the disk (`Fa_` / `FA_`). Use `git add -u` for them, not a glob.
