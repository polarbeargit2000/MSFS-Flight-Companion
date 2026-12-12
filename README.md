# MSFS Flight Companion (rewrite baseline)

Five independent modules and one host. No module references another module; only the Desktop host connects them.

| Project | Target | Responsibility | Key types |
|---|---|---|---|
| `FlightCompanion.Logging` | net10.0 | Plain-text debug log, one file per run, on-screen mirror event | `DebugLog` |
| `FlightCompanion.SimConnect` | net10.0-windows (x64) | Read-only SimConnect telemetry at 1 Hz with auto-reconnect | `SimConnectReader`, `TelemetrySnapshot`, `AircraftIdentity` |
| `FlightCompanion.SimBrief` | net10.0 | Fetch and parse the latest SimBrief plan | `SimBriefClient`, `SimBriefPlan` |
| `FlightCompanion.Ptt` | net10.0 | Joystick button polling (winmm), learn/bind, press and release events | `PttController`, `WinmmButtonSource` |
| `FlightCompanion.Mic` | net10.0-windows | 16 kHz mono microphone capture into memory, plus a debug clip player | `MicRecorder`, `AudioClip`, `ClipPlayer` |
| `FlightCompanion.Desktop` | net10.0-windows (WPF) | Host window: one panel per module, the debug log, and the PTT -> microphone link | `MainWindow`, `Panels/*` |

Rules
- Modules never log; they raise events and the host writes to `DebugLog`.
- Only `MainWindow` wires modules together (PTT pressed -> mic start, released -> mic stop).
- SimConnect pitch/bank are sign-inverted on purpose (MSFS reports them opposite to aviation convention).
- The SimConnect data structure field order in `SimData.cs` must match the `Def(...)` order in `SimConnectReader.cs`.

Build and run
1. `powershell -ExecutionPolicy Bypass -File .\setup.ps1` (once, copies the SimConnect DLLs into `libs\`).
2. `dotnet build`, then `dotnet run --project src/FlightCompanion.Desktop` (start MSFS first for telemetry).
3. `build-test-install.cmd` publishes to `D:\Dev\MSFSFlightCompanion-Export` and creates shortcuts.

Runtime data lives in `%LOCALAPPDATA%\MSFSFlightCompanion` (`logs\`, `ptt-bindings.json`).
There is no test project in this baseline.
