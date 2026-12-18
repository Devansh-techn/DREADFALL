using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Adaptive-difficulty backend call. Sends the just-completed expedition's performance metrics to the Node/Express
/// backend (same host/port as QuestApi), which analyses them with a GenAI model and returns two multipliers to apply
/// to the NEXT expedition's generation. The game is fully playable with neutral multipliers (1f, 1f) whenever the
/// backend or the AI call is unavailable or returns anything that does not validate. No API key lives in this file
/// or anywhere in the Unity project: the backend holds it.
///
/// No coroutine anywhere in this path. The request is driven entirely by UnityWebRequestAsyncOperation.completed,
/// and a persistent Update() watchdog (ticks as long as this DontDestroyOnLoad singleton is alive, independent of
/// any coroutine scheduler) guarantees failure fires within TimeoutSeconds even if the request itself never calls
/// back. Only the most recently started request's result is ever applied; an older request that completes late is
/// discarded as stale.
/// </summary>
public class DifficultyApi : MonoBehaviour
{
    public static DifficultyApi Instance { get; private set; }
    public string url = "http://127.0.0.1:5050/api/difficulty";

    private const float MinMult = 0.7f;
    private const float MaxMult = 1.4f;
    private const float TimeoutSeconds = 16f;

    private int requestCounter = 0;
    private int latestRequestId = 0;

    private class PendingRequest
    {
        public int id;
        public UnityWebRequest request;
        public float deadline;
        public Action<float, float> success;
        public Action failure;
        public bool done;
    }

    private readonly List<PendingRequest> pending = new List<PendingRequest>();

    public static DifficultyApi EnsureInstance()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("DifficultyApi");
        DontDestroyOnLoad(go);
        return go.AddComponent<DifficultyApi>();
    }

    void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// success(enemyCountMult, hazardDensityMult) fires only for a validated, in-range, non-stale response.
    /// failure() fires for any network error, timeout, watchdog abort, or parse/validation failure; the caller
    /// is expected to apply the neutral default (1f, 1f) in that case.
    /// </summary>
    public void RequestDifficulty(ExpeditionSummary summary, Action<float, float> success, Action failure)
    {
        if (summary == null) { failure?.Invoke(); return; }

        int id = ++requestCounter;
        latestRequestId = id;

        string payload = JsonUtility.ToJson(new DifficultyRequest
        {
            deaths = summary.deaths,
            expeditionSeconds = summary.expeditionSeconds,
            damageTaken = summary.damageTaken,
            flasksUsed = summary.flasksUsed,
            enemies = summary.enemies,
            bossDefeated = summary.bossDefeated,
            roomsReached = summary.roomsReached,
            roomsTotal = summary.roomsTotal
        });

        var request = new UnityWebRequest(url, "POST");
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.timeout = 15;

        Debug.Log("[Roguelite] Difficulty request #" + id + " starting -> " + url);

        var pr = new PendingRequest
        {
            id = id,
            request = request,
            deadline = Time.realtimeSinceStartup + TimeoutSeconds,
            success = success,
            failure = failure,
            done = false
        };
        pending.Add(pr);

        var op = request.SendWebRequest();
        op.completed += _ => Complete(pr);
    }

    void Update()
    {
        if (pending.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var pr = pending[i];
            if (pr.done) { pending.RemoveAt(i); continue; }
            if (now > pr.deadline)
            {
                pr.done = true;
                bool stale = pr.id != latestRequestId;
                Debug.LogWarning("[Roguelite] Difficulty request #" + pr.id + " watchdog-aborted after " +
                    TimeoutSeconds + "s with no response." + (stale ? " (stale)" : ""));
                try { pr.request.Abort(); } catch (Exception) { /* already completing; ignore */ }
                if (!stale) pr.failure?.Invoke();
                pending.RemoveAt(i);
            }
        }
    }

    private void Complete(PendingRequest pr)
    {
        if (pr.done) return; // watchdog already handled this one
        pr.done = true;
        pending.Remove(pr);

        bool stale = pr.id != latestRequestId;
        var request = pr.request;

        if (request.result != UnityWebRequest.Result.Success)
        {
            Debug.LogWarning("[Roguelite] Difficulty request #" + pr.id + " failed: result=" + request.result +
                ", error=" + request.error +
                ", httpCode=" + request.responseCode +
                ", body=" + (request.downloadHandler != null ? request.downloadHandler.text : "<none>") +
                (stale ? " (stale)" : ""));
            if (!stale) pr.failure?.Invoke();
            request.Dispose();
            return;
        }

        try
        {
            string json = request.downloadHandler.text;
            var resp = JsonUtility.FromJson<DifficultyResponse>(json);
            if (resp == null || !IsFinite(resp.enemyCountMult) || !IsFinite(resp.hazardDensityMult))
            {
                Debug.LogWarning("[Roguelite] Difficulty request #" + pr.id + " returned invalid data. Using neutral difficulty." +
                    (stale ? " (stale)" : ""));
                if (!stale) pr.failure?.Invoke();
                return;
            }
            float enemyMult = Mathf.Clamp(resp.enemyCountMult, MinMult, MaxMult);
            float hazardMult = Mathf.Clamp(resp.hazardDensityMult, MinMult, MaxMult);
            Debug.Log("[Roguelite] Difficulty request #" + pr.id + " succeeded: httpCode=" + request.responseCode +
                ", enemyCountMult=" + enemyMult + ", hazardDensityMult=" + hazardMult +
                (stale ? " (stale, discarded)" : ""));
            if (!stale) pr.success?.Invoke(enemyMult, hazardMult);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Roguelite] Difficulty request #" + pr.id + " JSON parse failed: " + exception.Message +
                (stale ? " (stale)" : ""));
            if (!stale) pr.failure?.Invoke();
        }
        finally
        {
            request.Dispose();
        }
    }

    private static bool IsFinite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

    [Serializable]
    private class DifficultyRequest
    {
        public int deaths;
        public float expeditionSeconds;
        public int damageTaken;
        public int flasksUsed;
        public int enemies;
        public bool bossDefeated;
        public int roomsReached;
        public int roomsTotal;
    }

    [Serializable]
    private class DifficultyResponse
    {
        public float enemyCountMult;
        public float hazardDensityMult;
    }
}
