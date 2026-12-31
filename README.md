# Yes Virtual Printer

A Windows desktop virtual printer workbench (Avalonia 12 + .NET 10) that captures browser/desktop print jobs—via Windows' inbox `MS Publisher Imagesetter` V3 PostScript driver—and direct Raw TCP `127.0.0.1:9100` streams on a single loopback endpoint.

## Key Features

- **Unified loopback Raw 9100 ingress**: Listens strictly on `127.0.0.1` (default port `9100`) with SNMP disabled on the Windows Standard TCP/IP port and zero-margin color PostScript support (`MSGENBW.PPD`).
- **Deterministic protocol sniffing & rendering**:
  - **PostScript**: Renders out-of-the-box via bundled Ghostscript (`gsdll64.dll` via `Ghostscript.NativeAssets` / `Ghostscript.NET`) in an isolated child process (`--render-ps`, `-dSAFER`, 30s process-tree kill timeout)—no separate system Ghostscript install required.
  - **ZPL**: Estimates label dimensions from `^PW`/`^LL` and renders pages via the configurable Labelary HTTP API.
  - **ESC/POS, CPCL & PlainText**: Renders offline with SkiaSharp + ZXing.Net using bundled Roboto, Roboto Mono, and Noto Sans SC fonts.
- **Desktop workbench**: Multi-page preview, raw Hex/Text payload inspector, non-destructive re-rendering, PNG/raw export, and SQLite + immutable `.prn` storage (100-job FIFO retention, 100 MB payload cap).
- **Unprivileged runtime**: The desktop app runs as a standard user and requests UAC elevation on demand (`--admin-task`) only when registering or removing the Windows virtual printer.

## Installation

1. Download `YesVirtualPrinter-<version>-win-x64.msi` and `SHA256SUMS.txt` from [GitHub Releases](https://github.com/yescco/YesVirtualPrinter/releases).
2. *(Optional)* Verify the download checksum:
   ```powershell
   Get-FileHash .\YesVirtualPrinter-<version>-win-x64.msi -Algorithm SHA256
   Get-Content .\SHA256SUMS.txt
   ```
3. Run the MSI installer. It includes a self-contained `.NET 10` runtime and bundled Ghostscript libraries.
4. Launch **Yes Virtual Printer** and use the registration control in the status bar to add the Windows virtual printer (UAC elevation prompted on demand).

## Build & Packaging from Source

### Prerequisites

- Windows x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- WiX Toolset `6.0.2` and `WixToolset.UI.wixext/6.0.2`:
  ```powershell
  dotnet tool install --global wix --version 6.0.2
  wix extension add -g WixToolset.UI.wixext/6.0.2
  ```

### Commands

```powershell
# Build the solution
dotnet build YesVirtualPrinter.slnx -c Release

# Run the full test suite (Microsoft.Testing.Platform)
dotnet test --solution YesVirtualPrinter.slnx -c Release

# Publish self-contained win-x64 + ReadyToRun and build the MSI package
pwsh -File scripts/build-msi.ps1 -Version 1.0.0
```

The installer is written to `.artifacts/YesVirtualPrinter-<Version>-win-x64.msi`. Prerelease SemVer strings such as `1.0.0-rc.1` (with optional leading `v`) are supported: the full version is used for the MSI filename and assembly `InformationalVersion`, while the numeric `major.minor.patch` portion is injected into the Windows Installer `ProductVersion`.

## Documentation

- [Architecture Overview](docs/architecture.md)

## License & Third-Party Notices

Yes Virtual Printer is licensed under the **GNU Affero General Public License v3.0 (AGPLv3)**—see [LICENSE](LICENSE)—due to the bundled Artifex Ghostscript libraries (`Ghostscript.NativeAssets` / `Ghostscript.NET`). Full component attributions and licenses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
