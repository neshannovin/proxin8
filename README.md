# FlowProxy Studio

Native Windows 11 desktop application (.NET 8, WPF, C# 12) for proxy collection, multi-gate validation, deterministic geo-coherent browser identity management, human-like behaviour simulation, and multi-stage visit flow execution.

## Prerequisites (Build Machine Only)

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- PowerShell 7+ (`pwsh`)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (for building the offline installer)
- Optional: Windows SDK (`signtool.exe`) for Authenticode signing

End users require **no** .NET runtime, Python, Node, or dev tools.

## Quick Build & Publish

1. **Fetch pinned Chromium binaries** (one-time, stored under `resources/browsers`):
   ```powershell
   pwsh .\build\fetch-browsers.ps1
   ```
2. **Format, test, publish, and build installer**:
   ```powershell
   pwsh .\build\publish.ps1
   ```
   Outputs:
   - Self-contained single-file app: `dist\publish\FlowProxy.App.exe`
   - Headless CLI: `dist\publish\cli\FlowProxy.Cli.exe`
   - Offline installer: `dist\installer\FlowProxyStudio-Setup-1.0.0-x64.exe`

## Code Signing

```powershell
pwsh .\build\sign.ps1 `
  -TargetPath .\dist\installer\FlowProxyStudio-Setup-1.0.0-x64.exe `
  -CertificatePath .\cert.pfx `
  -CertificatePassword "your-password"
```

## Runtime Data & Logs

All runtime data is stored exclusively under `%LOCALAPPDATA%\FlowProxy\`:
- `config.json` — application settings (schema-versioned)
- `flowproxy.db` — SQLite WAL database
- `logs\` — Serilog JSON rolling logs (20 MB, 5 retained)
- `profiles\` — deterministic per-proxy browser profiles
- `screenshots\` — per-stage PNG screenshots

## Troubleshooting

- **Browser executable not found**: Ensure `resources\browsers` was populated via `build\fetch-browsers.ps1` before running `build\publish.ps1`. At runtime, `BrowserFactory` automatically sets `PLAYWRIGHT_BROWSERS_PATH` to `<installDir>\browsers`.
- **GeoLite2 mmdb**: Place `GeoLite2-City.mmdb` and `GeoLite2-ASN.mmdb` in `%LOCALAPPDATA%\FlowProxy\` or `resources\` for full offline MaxMind GeoIP2 lookups; built-in fallback tables are used otherwise.
- **SmartScreen warning**: Sign both `dist\publish\FlowProxy.App.exe` and the final Inno Setup `.exe` using `build\sign.ps1` with an EV/OV code-signing certificate.
