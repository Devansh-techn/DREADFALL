# DREADFALL Difficulty Server

Minimal local backend for DREADFALL's adaptive-difficulty feature. No API keys, no paid inference
service, no network call leaves your machine — it calls a model running locally in Ollama.

## Hardware check (RTX 4050, 6 GB VRAM)

**Recommended model: `llama3.2:3b-instruct-q4_K_M`**
- ~2.0 GB on disk, ~3–4 GB VRAM at runtime with this server's short prompt/context — comfortable headroom under
  your 6 GB, leaving room for Unity/Windows/whatever else is running.
- This task (read ~8 numbers, return 2 floats as JSON) is simple; a 3B instruct model is already more than enough
  capacity — no reason to reach for a 7B+ model here, and a smaller model means faster turnaround on the Summary
  screen.
- Strong, widely-used JSON-mode reliability with Ollama's `format: "json"` option.

**Alternative: `phi3.5:3.8b-mini-instruct-q4_K_M`** (~2.2 GB) if you want to compare instruction-following quality
at a similar footprint — also fits well within 6 GB.

Avoid anything 7B+ unquantized on a 6 GB card for this; it'll either OOM or spill to CPU and get slow for no
benefit on a task this narrow.

## Setup

1. Install Ollama: https://ollama.com
2. Pull the model:
   ```
   ollama pull llama3.2:3b-instruct-q4_K_M
   ```
3. Install dependencies:
   ```
   npm install
   ```
4. Start the server:
   ```
   node server.js
   ```
   Listens on `http://localhost:5050` — the exact host/port Unity's `DifficultyApi.cs` (and the older `QuestApi.cs`)
   already expect. No Unity-side change needed.

To use a different pulled model without editing code:
```
set DREADFALL_DIFFICULTY_MODEL=phi3.5:3.8b-mini-instruct-q4_K_M
node server.js
```

## Endpoint

```
POST /api/difficulty
← {"deaths":0|1,"expeditionSeconds":float,"damageTaken":int,"flasksUsed":int,
   "enemies":int,"bossDefeated":bool,"roomsReached":int,"roomsTotal":int}
→ {"enemyCountMult":float,"hazardDensityMult":float}
```

Always responds `200` with a JSON body, even on failure — on any Ollama error, timeout (12s), malformed request,
non-JSON model output, or an out-of-range/non-finite value, it returns the neutral default
`{"enemyCountMult":1,"hazardDensityMult":1}` instead of an error status, so a flaky local model never breaks a run.
Values are clamped server-side to `[0.7, 1.4]`; Unity clamps independently again on its side.

```
GET /api/difficulty/health
→ {"ok":true,"model":"llama3.2:3b-instruct-q4_K_M"}
```
Quick check that the server itself is up (does not call Ollama).

## Scope

This server does exactly one thing: turn expedition stats into `enemyCountMult`/`hazardDensityMult`. It does not
generate story, quests, dialogue, or any other content, and it never talks to anything but `localhost:11434`
(Ollama) and whatever calls it on `localhost:5050` (Unity).
