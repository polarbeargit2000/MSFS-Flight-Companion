# Model service (model-pc)

Everything the model PC runs lives in this folder. It is self-contained: copy the whole folder (without `bin` and `obj`) to the model PC.

The same service runs in both set-ups. While testing it runs on the MSFS PC and the companion talks to `127.0.0.1`; in production it runs on the model PC and the companion talks to that PC's address. Nothing else differs.

## What is here

| Path | Purpose |
| --- | --- |
| `config/modelhost.json` | Ports, token, which engine does what, voices. The one file you tune |
| `prompts/` | System prompts for ATC parsing and callout phrasing |
| `FlightCompanion.Model.Contracts` | Messages and routes shared with the companion (also compiled by the companion) |
| `FlightCompanion.ModelHost` | The HTTP service and its engine adapters |
| `run.cmd` | Starts the service |

## API (contract version 1)

| Route | In | Out |
| --- | --- | --- |
| `GET /v1/health` | nothing | engine names and readiness |
| `POST /v1/atc/parse` | multipart: `audio` (16-bit WAV) and `context` (JSON) | transcript and ATC clearance JSON |
| `POST /v1/speak` | JSON: text and voice role | `audio/wav` |
| `POST /v1/narrate` | JSON: kind and facts | `audio/wav`, spoken words in `X-Spoken-Text` |

All voice comes from this service. The companion only plays what it receives. Voice roles are `instructor` and `atc`. Errors come back as JSON `{code, message}`.

## Test on the MSFS PC

1. Run `run.cmd`. It listens on `http://127.0.0.1:5810` with no token.
2. In the companion, Model panel, profile `local`, press Check connection.
3. Use the Speak buttons to hear the voices. Tick "Send each PTT recording" to send radio calls.

Today every engine is a stub: speech to text returns the sentence in `stt.stubTranscript`, parsing returns a sample clearance, and the voice is a tone (higher for instructor, lower for ATC). This proves the whole path before any model is installed.

## Move to the model PC

1. Copy this folder. Install the .NET 10 SDK there. Install the engines there too (they are not part of this folder).
2. In `config/modelhost.json` change only two things: `server.bind` to `http://0.0.0.0:5810` (or the Tailscale address) and `server.token` to a long random string. The service refuses to start on a non-local address without a token.
3. Allow TCP port 5810 in the Windows firewall for the Tailscale network only. Run `run.cmd`.
4. On the MSFS PC, edit `%LOCALAPPDATA%\MSFSFlightCompanion\model-client.json`: set the `modelPc` profile's `baseUrl` and the same `token`. Pick `modelPc` in the Model panel.

Engine endpoints in the config stay on `127.0.0.1`, because the engines run on the same PC as the service.

## Adding the real engines

Each engine is one class behind an interface in `FlightCompanion.ModelHost/Engines/Interfaces.cs`, chosen by name in `EngineFactory.cs`. Planned names: `whispercpp` (stt), `ollama` (llm, parse and narrate), `piper` (tts). Only the adapters change; the API, the companion and the config layout stay the same.

## Rules

- Change a message only by adding optional members. Anything else raises `ModelApi.ContractVersion`; the companion reports a mismatch in the health check.
- The companion validates every clearance with its own strict format check. The service never needs to be trusted.
- The audio limit (`server.maxAudioSeconds`, default 30 s) is above the companion's 20 s recording limit.
