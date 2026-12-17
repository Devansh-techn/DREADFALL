using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

/// <summary>
/// Versioned save container. The payload (the JSON of PlayerProfileData or RunStateData) is stored as a string
/// next to its SHA-256, so truncation, bit rot and hand-editing are detected instead of silently loaded.
/// </summary>
[Serializable]
public class SaveEnvelope
{
    public string format;
    public int schemaVersion;
    public string kind;
    public string writtenUtc;
    public string sha256;
    public string payload;
}

public enum FileState
{
    Missing,
    Valid,
    Invalid,
    Legacy,        // an M1 (pre-envelope) file in a recognisable M1 shape
    Unsupported    // written by a NEWER schema version than this build understands
}

public class DecodeResult
{
    public FileState state;
    public string reason = "";
    public string payload;
    public string rawText;
    public int schemaVersion;
}

public static class SaveCodec
{
    public const string Format = "aiqg-save";
    public const int CurrentSchemaVersion = 2;   // 2 = additive equipment, attributes, upgrades, shards and item loot (schema-1 files load unchanged)
    public const string KindProfile = "profile";
    public const string KindRun = "run";

    public static string Sha256Hex(string text)
    {
        return Sha256Hex(new UTF8Encoding(false).GetBytes(text));
    }

    public static string Sha256Hex(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(bytes);
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }

    public static byte[] Encode(string kind, string payloadJson)
    {
        SaveEnvelope env = new SaveEnvelope();
        env.format = Format;
        env.schemaVersion = CurrentSchemaVersion;
        env.kind = kind;
        env.writtenUtc = DateTime.UtcNow.ToString("o");
        env.sha256 = Sha256Hex(payloadJson);
        env.payload = payloadJson;
        return new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(env, true));
    }

    private static DecodeResult Fail(DecodeResult r, string reason)
    {
        r.state = FileState.Invalid;
        r.reason = reason;
        return r;
    }

    /// <summary>Classifies raw file bytes. Never throws.</summary>
    public static DecodeResult Decode(byte[] bytes, string expectedKind)
    {
        DecodeResult r = new DecodeResult();
        if (bytes == null || bytes.Length == 0) return Fail(r, "the file is empty");

        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (Exception e) { return Fail(r, "the file is not valid text (" + e.Message + ")"); }
        r.rawText = text;
        if (text.Trim().Length == 0) return Fail(r, "the file is blank");

        if (text.IndexOf("\"" + Format + "\"", StringComparison.Ordinal) < 0)
        {
            // Not one of ours. Only an M1-shaped file may be treated as legacy; anything else is invalid, never "empty defaults".
            if (LooksLikeLegacy(expectedKind, text)) { r.state = FileState.Legacy; return r; }
            return Fail(r, "unrecognised file content");
        }

        SaveEnvelope env;
        try { env = JsonUtility.FromJson<SaveEnvelope>(text); }
        catch (Exception e) { return Fail(r, "malformed JSON (" + e.Message + ")"); }

        if (env == null || env.format != Format) return Fail(r, "not a recognised save container");
        if (env.kind != expectedKind) return Fail(r, "wrong kind of save (expected " + expectedKind + ", found " + env.kind + ")");
        r.schemaVersion = env.schemaVersion;
        if (env.schemaVersion > CurrentSchemaVersion)
        {
            r.state = FileState.Unsupported;
            r.reason = "schema version " + env.schemaVersion + " is newer than this build supports (" + CurrentSchemaVersion + ")";
            return r;
        }
        if (env.schemaVersion < 1) return Fail(r, "invalid schema version " + env.schemaVersion);
        if (string.IsNullOrEmpty(env.payload)) return Fail(r, "the save has no payload");
        if (!string.Equals(Sha256Hex(env.payload), env.sha256, StringComparison.OrdinalIgnoreCase)) return Fail(r, "checksum mismatch (the file was truncated or altered)");

        r.state = FileState.Valid;
        r.payload = env.payload;
        return r;
    }

    private static bool LooksLikeLegacy(string kind, string text)
    {
        if (kind == KindProfile) return text.Contains("\"bankedGold\"") && text.Contains("\"level\"");
        if (kind == KindRun) return text.Contains("\"runId\"") && text.Contains("\"roomsTotal\"") && text.Contains("\"temporaryGold\"");
        return false;
    }
}
