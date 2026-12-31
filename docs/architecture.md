# Yes Virtual Printer — Architecture Overview

A 3-minute guide to how **Yes Virtual Printer** captures Windows browser/app print jobs and direct thermal/receipt printer streams on a single loopback Raw 9100 endpoint and renders them in a desktop workbench.

---

## 1. Core Idea: V3 PostScript Driver + Raw 9100 Port

Windows ships a signed, inbox V3 PostScript driver (**`MS Publisher Imagesetter`**, backed by `PSCRIPT5.DLL` / `prnge001.inf` / `MSGENBW.PPD`). Despite the legacy name, `MSGENBW.PPD` declares `*ColorDevice: True` with zero unprintable hardware margins (`*ImageableArea` = `0 0 W H`), avoiding the legacy physical-printer margins hardcoded in `MSGENCOL.PPD` (`MS Publisher Color Printer`). Registering a Windows printer with this driver on a **Standard TCP/IP Raw 9100** port bound to **`127.0.0.1:<Port>`** (with **SNMP disabled**) gives one unified ingress for three workflows:

1. **Browser & Desktop Printing**: Windows GDI/XPS print jobs pass through `PSCRIPT5.DLL`, producing standard PostScript delivered over TCP `127.0.0.1:9100`.
2. **Win32 Spooler `RAW` Passthrough**: Thermal/label apps sending raw `ZPL`, `ESC/POS`, or `CPCL` with `RAW` datatype bypass driver rendering and arrive verbatim on TCP `127.0.0.1:9100`.
3. **Direct TCP Printing**: POS/label clients open a socket directly to `127.0.0.1:9100` and stream bytes (with EOF or idle-timeout framing).

Disabling SNMP polling on the Windows TCP port (`SNMP Enabled = 0`) prevents the Windows Print Spooler from marking the virtual printer offline when no SNMP agent is present. Main desktop execution stays unprivileged; UAC elevation (`--admin-task`) is invoked on demand only for explicit printer registration or removal.

If `Add-PrinterDriver -Name 'MS Publisher Imagesetter'` fails on minimal Windows installs where the inbox driver is only staged in DriverStore, `WindowsSpoolerAdminService` falls back to locating `DriverStore\FileRepository\prnge001.inf_*\prnge001.inf`, running `pnputil.exe /add-driver` and `rundll32.exe printui.dll,PrintUIEntry /ia /m "MS Publisher Imagesetter" /f <infPath> /q`, and retrying PowerShell printer registration.

---

## 2. System Flow & `PrintJob` Lifecycle

### End-to-End Print & Workbench Flow

```mermaid
flowchart LR
    B[Browser / Desktop App<br/>V3 MS Publisher Imagesetter] --> SP[Windows Print Spooler<br/>Raw TCP 9100, SNMP Off]
    D[Direct TCP Client / Win32 RAW<br/>ZPL · ESC/POS · CPCL · Text] --> L
    SP --> L[RawTcpPrintListener<br/>127.0.0.1:Port]
    L --> F[PrintStreamFramer<br/>EOF + 500ms Idle Timeout + 100MB Cap]
    F -->|FrameOutput| P[PrintJobPipeline<br/>Bounded Concurrency = 2]
    P -->|1. Persist First| S[(SQLite + raw.prn<br/>100-Job FIFO)]
    P -->|2. Sniff & Dispatch| SN{ProtocolSniffer}
    SN -->|PostScript| GS[Bundled gsdll64.dll / gswin64c<br/>--render-ps -dSAFER · 30s Tree-Kill]
    SN -->|Zpl| LB[Labelary HTTPS API<br/>15s/Page]
    SN -->|EscPos / Cpcl / PlainText| SK[Offline SkiaSharp + ZXing]
    GS & LB & SK -->|PNG Pages| S
    S --> UI[Avalonia 12 Workbench<br/>Preview · Hex/Text · Re-Render · Export]
```

### `PrintJob` Lifecycle State Machine

```mermaid
stateDiagram-v2
    [*] --> Queued: Valid frame (1..100MB)\nraw.prn + SQLite row persisted
    Queued --> Rendering: Pipeline slot acquired
    Rendering --> Succeeded: 1..N PNG pages written\nPageCount & Pages updated
    Rendering --> Failed: Missing GS / Timeout / HTTP Error\nErrorCode + ErrorMessage recorded\nraw.prn stays immutable
    Succeeded --> Rendering: User Re-Render (new RenderParameters)\nOld PNGs replaced, raw.prn preserved
    Failed --> Rendering: User Re-Render (fixed path/params)\nraw.prn preserved
    Succeeded --> [*]: Evicted by 100-job FIFO\nDB row + .prn + .png deleted
    Failed --> [*]: Evicted by 100-job FIFO\nDB row + .prn deleted
```

---

## 3. Assembly Topology (Unidirectional Dependencies)

The solution separates domain logic, I/O infrastructure, presentation, and composition into four production assemblies:

```mermaid
flowchart TB
    App[YesVirtualPrinter.App<br/>DI Composition · Program · --admin-task CLI]
    UI[YesVirtualPrinter.UI<br/>Avalonia Views & ViewModels · Skia Bitmap Display]
    Infra[YesVirtualPrinter.Infrastructure<br/>TCP Listener · SQLite · Ghostscript · Labelary · UAC/Spooler]
    Core[YesVirtualPrinter.Core<br/>Models · Contracts · Sniffer · Framer · Offline Renderers · Command Builders]

    App --> UI
    App --> Infra
    App --> Core
    UI --> Core
    Infra --> Core
```

| Assembly | Responsibility | Forbidden Dependencies |
| :--- | :--- | :--- |
| `YesVirtualPrinter.Core` | Domain records, port interfaces, `ProtocolSniffer`, `PrintStreamFramer`, `ZplDimensionEstimator`, offline `ESC/POS` / `CPCL` / `PlainText` SkiaSharp+ZXing renderers, pure command builders (`GhostscriptCommandBuilder`, `AdminTaskCommandBuilder`). | `Infrastructure`, `UI`, `App`, `Avalonia`, `Microsoft.Data.Sqlite` |
| `YesVirtualPrinter.Infrastructure` | Loopback `RawTcpPrintListener`, `PrintJobPipeline`, `SqliteJobRepository`, `JsonSettingsStore`, `GhostscriptPathLocator`, `BundledGhostscriptRenderExecutor`, `PostScriptGhostscriptRenderer`, `ZplLabelaryRenderer`, `ProcessRunner`, `WindowsSpoolerAdminService`, `UninstallCleanupService`, `UacPrinterManager`. | `UI`, `App` |
| `YesVirtualPrinter.UI` | Avalonia 12 views & MVVM view models (`MainWindow`, `PreviewCanvasView`, `RawPayloadInspectorView`, `ReRenderPanelView`, `PrinterStatusBarView`). | `Infrastructure`, `App` |
| `YesVirtualPrinter.App` | Application entry point (`Program.cs`), `--admin-task` CLI branch (`register`/`unregister`/`status`/`cleanup-uninstall`), `--render-ps` child render branch, `AppComposition` DI container wiring. | *(Composition Root)* |

---

## 4. Protocol Sniffer Priority & Render Dispatch

`ProtocolSniffer.Sniff` evaluates non-empty payloads deterministically in strict priority order:

| Priority | Protocol | Detection Rules | Renderer & Mechanism |
| :---: | :--- | :--- | :--- |
| 1 | `PostScript` | Skips BOM / `CTRL-D` / ASCII whitespace / UEL (`ESC%-12345X`) & `@PJL` headers; matches `@PJL ENTER LANGUAGE=POSTSCRIPT` or `%!PS`. | `PostScriptGhostscriptRenderer` — resolves via `GhostscriptPathLocator` (explicit `gswin64c.exe` > bundled `Ghostscript.NativeAssets` `gsdll64.dll` > system `PATH` / `Program Files` / `Scoop`). Bundled rendering spawns `YesVirtualPrinter.App.exe --render-ps ...` (`BundledGhostscriptRenderExecutor` + `Ghostscript.NET`, prepending `argv[0]` `-gs` token so `gsapi_init_with_args` preserves `-dSAFER`), keeping `INV-05` process isolation, 30s tree-kill, and concurrency 2. |
| 2 | `Zpl` | Skips BOM / whitespace / `@PJL`; matches leading `^XA`, `~DG`, `~DY`, or `^XA ... ^XZ` command pair. | `ZplLabelaryRenderer` — estimates physical size from `^PW`/`^LL` (fallback `4x6 in @ 8dpmm`), fetches pages via configurable Labelary API (HTTPS default: `https://api.labelary.com`, `X-Total-Count`). |
| 3 | `Cpcl` | Skips BOM / CRLF; first line matches `^!\s+\d+\s+\d+\s+\d+\s+\d+\s+\d+` (5 integer header tokens). | `CpclSkiaRenderer` — offline byte-stream parser (safe for binary `CG` images containing `0x0A`) + SkiaSharp & ZXing.Net. |
| 4 | `EscPos` | Matches valid ESC/POS command sequences (`ESC @`, `ESC a`, `ESC E`, `ESC !`, `ESC -`, `ESC *`, `GS !`, `GS V`, `GS v 0`, `GS k`, `GS ( k`, `GS B`). Isolated `0x1B` bytes without valid commands do not match. | `EscPosSkiaRenderer` — offline parser + SkiaSharp & ZXing.Net (`80mm`/`58mm`, `GB18030`/`UTF-8`). |
| 5 | `PlainText` | Deterministic fallback for any valid non-empty payload matching none of the above. | `PlainTextSkiaRenderer` — monospace `GB18030`/`UTF-8` rendering paired with full Hex/Text inspection. |

---

## 5. System Invariants (`INV-01` .. `INV-08`)

- **`INV-01` (Loopback Isolation)**: TCP listener binds strictly to `IPAddress.Loopback` (`127.0.0.1`), never `0.0.0.0` or `IPAddress.Any`.
- **`INV-02` (Zero Raw Payload Loss)**: Every valid job (`1 .. MaxPayloadBytes`) persists its `.prn` file and SQLite `Queued` record *before* rendering begins; `.prn` bytes remain immutable across render failures or re-renders.
- **`INV-03` (Payload Size Hard Cap)**: Streams exceeding `MaxPayloadBytes` (default `104,857,600` bytes / 100 MB) abort immediately, emit a rejection notice, and leave no partial `.prn` file on disk.
- **`INV-04` (Bounded FIFO Retention)**: Exceeding `MaxHistoryJobs` (default `100`) deletes the oldest jobs (`SequenceNumber ASC`) from SQLite along with their `.prn` and `.png` directories, leaving zero orphan rows or files.
- **`INV-05` (PostScript Sandbox & Process-Tree Kill)**: Every Ghostscript invocation uses `ArgumentList` with `-dSAFER`; exceeding `PostScriptTimeout` (default `30s`) terminates the entire process tree (`Kill(entireProcessTree: true)`).
- **`INV-06` (SNMP Disabled on Windows TCP Port)**: Standard TCP/IP Raw 9100 port registration explicitly disables SNMP (`SNMP Enabled = 0`) so Print Spooler keeps the printer online.
- **`INV-07` (Unprivileged Main Process, On-Demand UAC)**: Desktop app runs as a standard user; UAC elevation (`ShellExecute` `runas` -> `--admin-task`) occurs only when the user registers or unregisters the Windows printer.
- **`INV-08` (Deterministic Fallback)**: Any non-empty payload within size limits that fails to match PS/ZPL/CPCL/ESC-POS deterministically renders as `PlainText` with full Hex inspection.

---

## 6. Deployment & WiX v6 MSI Packaging

- **Self-Contained `win-x64` + ReadyToRun Multi-File Publish**: `scripts/build-msi.ps1` publishes `YesVirtualPrinter.App` (`-c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -p:PublishSingleFile=false`), placing `.NET 10` (`coreclr.dll`), SkiaSharp (`libSkiaSharp.dll`), SQLite (`e_sqlite3.dll`), bundled Ghostscript (`gsdll64.dll`), and `THIRD_PARTY_NOTICES.md` alongside `YesVirtualPrinter.App.exe`.
- **WiX v6 Installer (`installer/YesVirtualPrinter.Installer/Package.wxs`)**: Builds `.artifacts/YesVirtualPrinter-<Version>-win-x64.msi` (`Scope="perMachine"`, `WixUI_InstallDir`, Start Menu + Desktop shortcuts, and `License.rtf` noting bundled Ghostscript AGPLv3 and `THIRD_PARTY_NOTICES.md`).
- **Upgrade & Uninstall Semantics**: Install deploys application binaries only (no automatic printer registration). `MajorUpgrade` preserves existing Windows printer registrations and `%LocalAppData%\YesVirtualPrinter` data across upgrades, and `Package.wxs` persists `InstallDir` in `HKLM\Software\YesVirtualPrinter` (`RegistrySearch` -> `INSTALLFOLDER`) so upgrades preserve custom install paths. On full uninstall (`REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE`), the private non-overridable property `yvp_user_data_dir` unconditionally captures `[LocalAppDataFolder]YesVirtualPrinter` in user context after `CostFinalize` and runs deferred elevated `CleanupOnUninstall` (`--admin-task cleanup-uninstall --data-dir "[yvp_user_data_dir]"`) before `RemoveFiles` to unregister the printer/port best-effort and remove user data (allowing both `jobs/` and `updates/` subdirectories while enforcing reparse-point checks on both).
- **In-App GitHub Releases Updater**: `GitHubAppUpdateService` checks the hardcoded official `yescco/YesVirtualPrinter` repository (`UpdateUrlPolicy`, HTTPS-only, manual bounded redirect validation, `User-Agent` required, GitHub API headers stripped on asset redirects). `AutoCheckForUpdates`, `IncludePrereleases`, and `SkippedUpdateVersion` live in `settings.json`; startup checks run silently without cooldown, while manual checks in `WorkbenchStatusFooter` ignore skipped versions. Downloads stream into `%LocalAppData%\YesVirtualPrinter\updates\` with fail-closed `SHA256SUMS.txt` verification (constant-time comparison). Confirming **重启并安装** stops the TCP listener, drains active renders (`WaitForIdleAsync`), and spawns an unprivileged detached `powershell.exe` handoff (`UpdateHandoffCommandBuilder`, environment-variable arguments only, preserving `INV-07`) that waits for process exit, runs `msiexec /i "<msi>" /passive /norestart`, and relaunches either the upgraded app or the fallback executable on UAC cancellation/failure.
