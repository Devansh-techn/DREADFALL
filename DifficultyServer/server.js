// DREADFALL adaptive-difficulty backend.
//
// Runs entirely on localhost. Analyses a completed expedition's performance stats with a locally-hosted Ollama model
// and returns two multipliers for the next expedition's generation. No API keys, no paid inference service, no
// network call leaves this machine: Ollama itself runs locally and is reached at http://localhost:11434.
//
// Setup (see README.md for details):
//   1. Install Ollama: https://ollama.com
//   2. ollama pull llama3.2:3b-instruct-q4_K_M
//   3. npm install
//   4. node server.js        (listens on http://localhost:5050, same port Unity's QuestApi/DifficultyApi expect)

const express = require("express");

const PORT = 5050;
const OLLAMA_URL = "http://localhost:11434/api/generate";
const MODEL = process.env.DREADFALL_DIFFICULTY_MODEL || "llama3.2:3b-instruct-q4_K_M";
const OLLAMA_TIMEOUT_MS = 12000;

// Server-side validation range. Unity independently clamps again on its side — neither end trusts the other.
const MIN_MULT = 0.7;
const MAX_MULT = 1.4;
const NEUTRAL = { enemyCountMult: 1, hazardDensityMult: 1 };

const app = express();
app.use(express.json());

function isFiniteNumber(v) {
  return typeof v === "number" && Number.isFinite(v);
}

function clamp(v, lo, hi) {
  return Math.min(hi, Math.max(lo, v));
}

/// Builds the prompt sent to the local model. Deliberately narrow scope: analyse these numbers, return this JSON
/// shape, nothing else. The model never sees story/dialogue content and is never asked to produce any.
function buildPrompt(stats) {
  return [
    "You are a difficulty-tuning assistant for a single-player 3D roguelite game called DREADFALL.",
    "You will be given statistics from the player's just-completed expedition (run).",
    "Decide how the NEXT expedition's generation should be adjusted, as two multipliers:",
    "- enemyCountMult: multiplies how many enemies are generated per room.",
    "- hazardDensityMult: multiplies how many environmental hazards (traps) are generated per hazard room.",
    "",
    "Guidance:",
    "- Strong performance (extracted successfully, low damage taken, few flasks used, fast clear) -> increase both multipliers (e.g. 1.05-1.3).",
    "- Average performance -> keep both near 1.0.",
    "- Poor performance (died, high damage taken, many flasks used, slow clear, few rooms reached) -> decrease both multipliers slightly (e.g. 0.75-0.95).",
    "- Never recommend a multiplier below 0.7 or above 1.4.",
    "",
    "Expedition statistics (JSON):",
    JSON.stringify(stats),
    "",
    "Respond with ONLY a JSON object of exactly this shape, no other text:",
    '{"enemyCountMult": <number>, "hazardDensityMult": <number>}'
  ].join("\n");
}

async function askOllama(stats) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), OLLAMA_TIMEOUT_MS);
  try {
    const res = await fetch(OLLAMA_URL, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        model: MODEL,
        prompt: buildPrompt(stats),
        stream: false,
        format: "json",
        options: { temperature: 0.2 }
      }),
      signal: controller.signal
    });
    if (!res.ok) {
      console.warn("[difficulty] Ollama returned HTTP " + res.status);
      return null;
    }
    const data = await res.json();
    // data.response is the model's raw text; with format:"json" it should already be a JSON string.
    let parsed;
    try {
      parsed = JSON.parse(data.response);
    } catch (e) {
      console.warn("[difficulty] Model response was not valid JSON: " + e.message);
      return null;
    }
    return parsed;
  } catch (e) {
    console.warn("[difficulty] Ollama call failed: " + e.message);
    return null;
  } finally {
    clearTimeout(timeout);
  }
}

function validate(parsed) {
  if (!parsed || typeof parsed !== "object") return null;
  const { enemyCountMult, hazardDensityMult } = parsed;
  if (!isFiniteNumber(enemyCountMult) || !isFiniteNumber(hazardDensityMult)) return null;
  return {
    enemyCountMult: clamp(enemyCountMult, MIN_MULT, MAX_MULT),
    hazardDensityMult: clamp(hazardDensityMult, MIN_MULT, MAX_MULT)
  };
}

app.post("/api/difficulty", async (req, res) => {
  const stats = req.body || {};
  const requiredNumeric = ["expeditionSeconds", "damageTaken", "flasksUsed", "enemies", "roomsReached", "roomsTotal"];
  const malformed = requiredNumeric.some((k) => stats[k] !== undefined && typeof stats[k] !== "number");
  if (malformed) {
    // Still respond 200 with the neutral default: a malformed request from Unity should never break the run.
    return res.json(NEUTRAL);
  }

  const raw = await askOllama(stats);
  const validated = validate(raw);
  if (!validated) {
    console.warn("[difficulty] Falling back to neutral multipliers for this request.");
    return res.json(NEUTRAL);
  }
  res.json(validated);
});

app.get("/api/difficulty/health", (req, res) => {
  res.json({ ok: true, model: MODEL });
});

app.listen(PORT, () => {
  console.log("[difficulty] DREADFALL difficulty server listening on http://localhost:" + PORT);
  console.log("[difficulty] Using Ollama model: " + MODEL + " at " + OLLAMA_URL);
});
