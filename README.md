# MSFS Flight Companion

A Windows desktop companion for Microsoft Flight Simulator 2024. It reads live telemetry through SimConnect and uses it to run checklists, track ATC and flight-attitude instructions, work out which taxiway or runway you are on, and keep a flight logbook.

The app is built from independent modules. No module references another module; the WPF host (`FlightCompanion.Desktop`) is the only place where they are connected.

> Status: work in progress. Latest commit: `1c99e3a` ("flight logger").

## Features

| Feature | What it does |
| --- | --- |
| SimConnect telemetry | Read-only snapshots (position, altitudes, speeds, attitude, headings, fuel, engines, on-ground) with auto-reconnect |
| Flight logbook and hangar | Start/End log from live telemetry: engine-on time, air time, distance, refuelling, fuel cost, expenses and income, saved to JSON |
| Checklists | Loads checklist JSON files; optional per-line auto-check against a SimVar or LVar |
| Instruction steps | Ordered steps (heading, airspeed, altitude, vertical speed) tracked against the simulator, with carry-over, linked (gating) targets and auto-advance |
| ATC instructions | One fixed JSON clearance format; split into steps, merged with your own sequence (ATC wins on conflict), applied only when you ask |
| Airport lookup | Offline database of about 72,700 airports, heliports and seaplane bases (OurAirports, embedded in the assembly) |
| Taxiway and runway awareness | Names the taxiway or runway you are on, using the airport layout from the loaded simulator scenery |
| Radio exchange | Pilot PTT: whisper and Qwen sort the transmission, the app applies instructions and looks up values, then a text reply is logged |
| SimBrief | Fetches the latest plan (callsign, type, registration, flight rules, departure, arrival, alternate, route) and remembers the SimBrief ID; used by the logbook |
| Push-to-talk and microphone | Joystick button polling with learn/bind; 16 kHz mono capture into memory while the button is held |
| Debug log | One plain-text file per run, mirrored on screen |
| Model service client | Sends push-to-talk recordings to a separate model service and plays the voice it returns; profiles for this PC and the model PC |

Not built yet: waypoint and taxi instruction categories, and the real speech and language engines behind the model service (it currently returns stub answers; the clearance JSON format is already the intended output of that step).

## Solution layout

| Project | Target | Responsibility |
| --- | --- | --- |
| `FlightCompanion.Logging` | net10.0 | `DebugLog`: debug log file, one per run, newest 15 kept, on-screen mirror event |
| `FlightCompanion.SimConnect` | net10.0-windows (x64) | `SimConnectReader`, `TelemetrySnapshot`, airport facility reads, on-demand SimVar/LVar reads |
| `FlightCompanion.SimBrief` | net10.0 | `SimBriefClient`: the only outbound internet call in the app |
| `FlightCompanion.Ptt` | net10.0-windows | `PttController`, `WinmmButtonSource`: button polling, learn/bind, press and release events |
| `FlightCompanion.Mic` | net10.0-windows | `MicRecorder` (NAudio), `AudioClip`, `ClipPlayer` |
| `FlightCompanion.Airports` | net10.0 | `AirportDatabase`, `AirportTracker`: which airport is the aircraft in (with hysteresis) |
| `FlightCompanion.Taxiways` | net10.0 | `AirportLayout`, `GroundTracker`: which runway or taxiway, from position and heading |
| `FlightCompanion.Checklist` | net10.0 | `ChecklistLoader`, `ChecklistSession`, `AutoCheckRunner`, `ConfirmEvaluator` |
| `FlightCompanion.Instructions` | net10.0 | `InstructionSequence`, `InstructionMonitor`, `AtcClearance`, `AtcSplitter`, `AtcMerger`, `AtcPlan` |
| `FlightCompanion.Logbook` | net10.0 | `FlightSession` (measures a flight), `LogbookStore` (hangar.json, logbook.json) |
| `FlightCompanion.ModelClient` | net10.0 | `HttpModelClient`, `ModelClientConfig`: talks to the model service (speech to text, ATC parsing, voice) |
| `FlightCompanion.Model.Contracts` | net10.0 | Messages and routes shared by the companion and the model service (lives in `model-pc/`) |
| `FlightCompanion.ModelHost` | net10.0 (web) | The model service itself, run on the model PC (lives in `model-pc/`) |
| `FlightCompanion.Desktop` | net10.0-windows (WPF) | Host window: one panel per module, the debug log, and the wiring between modules |

### Design rules

- Modules never log and never read each other's types. They raise events or take plain values, and the host writes to `DebugLog`.
- Only `MainWindow` wires modules together, for example PTT pressed starts the microphone, and each telemetry snapshot feeds the airport lookup, ground tracker, instructions and logbook.
- SimConnect pitch and bank are sign-inverted on purpose (MSFS reports them opposite to aviation convention).
- The field order of the struct in `SimData.cs` must match the order of the data definition in `SimConnectReader.cs`.
- All timing lives in `AppTiming.cs` and is read by the host. Change a value there and rebuild.

## Model service

Speech to text, ATC parsing and all spoken voice come from a separate service in `model-pc/`. It can run on this PC for testing or on a second PC; the companion only changes the profile in `model-client.json`. See `model-pc/README.md`. The engines are placeholders for now.

## Requirements

- Windows 10/11 (x64)
- .NET 10 SDK
- Microsoft Flight Simulator 2024 with the MSFS SDK installed (for the two SimConnect files)

## Build and run

1. Once: `powershell -ExecutionPolicy Bypass -File .\setup.ps1`
   Copies `SimConnect.dll` and `Microsoft.FlightSimulator.SimConnect.dll` from the SDK into `libs\` (gitignored), then builds. If the SDK is not in `C:\MSFS 2024 SDK`, pass `-SdkRoot "<your SDK folder>"`.
2. Start MSFS, then: `dotnet run --project src/FlightCompanion.Desktop`

### Install as a desktop app

`build-install.cmd` builds, publishes a Release copy to `D:\Dev\MSFSFlightCompanion-Export` (change with `install-shortcut.ps1 -OutDir`) and creates a "Flight Companion" shortcut on the Desktop and in the Start menu. Close the app before running it.

### Helper scripts

| Script | Purpose |
| --- | --- |
| `setup.ps1` | One-time SDK file copy and first build |
| `build-install.cmd` | Build, publish and create shortcuts |
| `install-shortcut.ps1` | Publish and create shortcuts only |
| `commit-push.cmd` / `commit-push.ps1` | Stage everything not gitignored, commit (blank message = timestamp) and push |
| `make-dev-shortcuts.ps1` | Creates launcher shortcuts in `D:\Dev` (it also expects `build.cmd` and `install.cmd`, which are not in the repo) |

## Data and files

Everything the app saves is in `%LOCALAPPDATA%\MSFSFlightCompanion`:

| Path | Content |
| --- | --- |
| `logs\debug-*.log` | Debug log, one file per run |
| `checklists\*.json` | Your checklist files |
| `ptt-bindings.json` | Push-to-talk button binding |
| `model-client.json` | Model service profiles (`local`, `modelPc`) and which one is active |
| `hangar.json`, `logbook.json` | Aircraft and finished flights. A file that cannot be read is renamed to `*.corrupt-<timestamp>` and never overwritten |

Microphone audio is kept in memory only (maximum 20 seconds per recording) and is never written to disk.

## Timing

Defaults in `AppTiming.cs`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `DataInterval` | 5 s | Shared rate for the three data settings below |
| `SimConnectPoll` | 5 s | Telemetry snapshot rate (airport lookup follows it) |
| `GroundPoll` | 1 s | Snapshot rate while on the ground, so taxiway and runway follow the aircraft |
| `InstructionCheck` | 5 s | How often instructions are compared with the latest snapshot |
| `ChecklistAutoCheck` | 5 s | One checklist line is checked per tick |
| `PttButtonPoll` | 5 ms | Controller read rate (keep this short or short presses are missed) |
| `PttDeviceScan` | 2 s | Refresh of attached controllers |

## Checklist files

Put `*.json` files in the `checklists` folder. A file with any error is rejected as a whole and every problem is listed. Ids must be unique across files.

```json
{
  "schemaVersion": 1,
  "id": "example-aircraft",
  "title": "Example aircraft",
  "aircraftMatch": ["EXAMPLE"],
  "sections": [
    {
      "id": "before-start",
      "name": "Before start",
      "items": [
        {
          "id": "battery",
          "challenge": "Battery",
          "response": "ON",
          "note": "Optional note",
          "confirm": { "kind": "simvar", "name": "ELECTRICAL MASTER BATTERY", "unit": "bool", "operator": "eq", "value": 1 }
        }
      ]
    }
  ]
}
```

`confirm` is optional. `kind` is `simvar` or `lvar`; `operator` is one of `eq`, `ne`, `gt`, `ge`, `lt`, `le` (default `eq`). Without a `confirm` block, auto-check stops on that line until you press Checked.

## ATC clearance format

Every source of ATC input (manual form, BeyondATC log, speech) must produce one fixed JSON format, `schemaVersion` 1. Parsing is strict: unknown names are errors, values are tidied and validated, and a clearance that fails validation is rejected. Units are feet, knots, feet per minute, degrees magnetic and frequency in kHz. A field that is absent means ATC did not instruct it; only `callsign` is required.

```json
{
  "schemaVersion": 1,
  "callsign": "N250JD",
  "source": "speech",
  "rawText": "November two five zero juliet delta, turn right heading two seven zero, climb and maintain five thousand, squawk four five two one",
  "attitude": { "headingDeg": 270, "turn": "right", "level": { "feet": 5000, "kind": "altitude" }, "levelAction": "climb" },
  "config": { "squawk": "4521" }
}
```

The ATC panel can copy and paste this JSON. The clearance is split into ordered steps (permission, ground, setup, manoeuvre, waypoints, runway and approach, handoff), compared with your own instruction sequence, and applied to it only when you confirm.

## Notes

- Airports that exist only in an add-on scenery pack are not in the offline database. The taxiway and runway layout comes from the simulator itself, so it does match loaded add-on scenery.
- There is no test project yet.
