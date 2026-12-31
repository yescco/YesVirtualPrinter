# Third-Party Open-Source Software Notices

Yes Virtual Printer incorporates or bundles the following third-party open-source software components. All respective copyrights and license terms remain with their original authors.

---

## Bundled PostScript Rendering Engine (AGPLv3 / Artifex Commercial License)

### Ghostscript / Ghostscript.NativeAssets (`10.8.2`)
- **Bundled Native Libraries**: `gsdll64.dll`, `gpdldll64.dll` (Artifex Ghostscript / GhostPDL)
- **Copyright**: Copyright (C) Artifex Software, Inc.
- **License**: GNU Affero General Public License v3.0 (AGPLv3) or Artifex Commercial License
- **Website**: https://www.ghostscript.com/
- **Notice**: Yes Virtual Printer bundles the native Ghostscript library (`gsdll64.dll` / `gpdldll64.dll`) via `Ghostscript.NativeAssets` to render PostScript print jobs out-of-the-box without requiring a separate system Ghostscript installation. Under the AGPLv3, the full source code of Yes Virtual Printer and any modifications are provided under compatible open-source terms, or commercial licensing may be obtained directly from Artifex Software, Inc.

### Ghostscript.NET (`1.3.8`)
- **Copyright**: Copyright (C) Josip Habjan / Artifex Software, Inc.
- **License**: GNU Affero General Public License v3.0 (AGPLv3) or Artifex Commercial License
- **Repository**: https://github.com/ArtifexSoftware/Ghostscript.NET

---

## Core Application, UI, Graphics, Storage & Diagnostics Dependencies

### Avalonia UI (`12.2.2`)
- **Packages**: `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Skia`
- **License**: MIT License
- **Website**: https://avaloniaui.net/

### SkiaSharp (`3.119.4`)
- **License**: MIT License
- **Repository**: https://github.com/mono/SkiaSharp

### ZXing.Net (`0.16.11`)
- **License**: Apache License 2.0
- **Repository**: https://github.com/micjahn/ZXing.Net

### CommunityToolkit.Mvvm (`8.4.2`)
- **License**: MIT License
- **Repository**: https://github.com/CommunityToolkit/dotnet

### Microsoft.Data.Sqlite & SQLitePCLRaw (`10.0.16`)
- **Packages**: `Microsoft.Data.Sqlite`, `SQLitePCLRaw.*` (SQLite native engine `e_sqlite3`)
- **License**: MIT License (`Microsoft.Data.Sqlite`, `SQLitePCLRaw`) and Public Domain (SQLite)
- **Repository**: https://github.com/dotnet/efcore

### .NET Runtime & Microsoft.Extensions (`10.0.x`)
- **Packages**: .NET 10 Runtime, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Logging`, `System.Text.Encoding.CodePages`
- **License**: MIT License
- **Repository**: https://github.com/dotnet/runtime

---

## Bundled Fonts

### Roboto (`Roboto-Regular.ttf`, `Roboto-Medium.ttf`, `Roboto-Bold.ttf`)
- **Copyright**: Copyright (C) Google LLC
- **License**: Apache License 2.0
- **Repository**: https://github.com/googlefonts/roboto-2

### Roboto Mono (`RobotoMono-Regular.ttf`, `RobotoMono-Medium.ttf`, `RobotoMono-Bold.ttf`)
- **Copyright**: Copyright 2015 The Roboto Mono Project Authors
- **License**: SIL Open Font License 1.1
- **Repository**: https://github.com/googlefonts/RobotoMono

### Noto Sans SC (`NotoSansSC-Regular.otf`, `NotoSansSC-Bold.otf`)
- **Copyright**: Copyright (C) Google LLC / Adobe
- **License**: SIL Open Font License 1.1
- **Repository**: https://github.com/notofonts/noto-cjk
