# Internet Data Usage Viewer (v3.0)

A lightweight, zero-dependency Windows desktop tool (146.00 KB single `.exe`) for inspecting internet data usage across all network sources (Wi-Fi, Ethernet, Hotspots, Cellular) on **Windows 8, Windows 8.1, Windows 10, and Windows 11**.

## Download & Run
1. Download [`release/Internet Usage Viewer.zip`](release/Internet%20Usage%20Viewer.zip) (or [`dist/Internet Usage Viewer.exe`](dist/Internet%20Usage%20Viewer.exe)).
2. Extract and run `Internet Usage Viewer.exe` — no Python, external DLLs, PowerShell subprocesses, or extra runtime installations are required.

## Key Features
- **Fast Native WinRT Engine (~4.3s 30-Day Sync):** Calls Windows `NetworkInformation` APIs directly in-process via C# (`System.Runtime.WindowsRuntime.dll`), scanning recent 30-day EventLog-active & connected profiles on launch with **↻ Sync 30d** and an on-demand **Deep Sync 60d** full profile sweep.
- **True Windows 8 / 8.1 / 10 / 11 Support:** Built natively on `.NET Framework 4.x` WPF with an explicit OS guard (`OsGuard.cs`) and manifest rejecting Windows 7 and older.
- **Custom Date Ranges & DST-Safe Accuracy:** Pick any `First Day` and `Last Day`, or use quick presets (`Today`, `7 Days`, `14 Days`, `30 Days`, `60 Days`, `This Month`, `Last Month`, `All History`). Automatically chunks `> 58`-day WinRT requests, splits across Daylight Saving Time transitions, and auto-backfills >30-day selections if needed.
- **Local Persistent History Vault:** Archives daily usage into `%LOCALAPPDATA%\InternetUsageViewer\history_v1.json` so history stays queryable beyond Windows' built-in ~60-day SRUM retention (with an optional **Auto-Archive Daily** sign-in toggle).
- **Multi-Select Internet Source / Wi-Fi Filter:** View **All** sources, toggle **Multiple** Wi-Fi networks/adapters, or double-click a chip/row (or click `Only`) to isolate a **Single** source instantaneously.
- **Interactive Charts, Units & Themes:** Vector daily Upload/Download stacked bar chart with hover tooltips, Source Share donut chart, Dark/Light theme switcher, `Both` / `Windows GiB` / `ISP GB` unit toggle, **Copy Summary**, and **Export CSV**.

## Build From Source (Windows)
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

## License — Personal & Non-Commercial Use Only
This project is licensed strictly for **personal, non-commercial use only**. Commercial use, resale, corporate/business deployment, or redistribution for profit is **not permitted** by anyone without prior written permission. See [LICENSE](LICENSE) for full terms.
