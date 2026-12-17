using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

public class QuestApi : MonoBehaviour
{
    public static QuestApi Instance { get; private set; }
    public string url = "http://localhost:5050/api/quest";

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public IEnumerator Generate(string idea, Action<QuestData> success, Action<string> failure)
    {
        string payload = JsonUtility.ToJson(new QuestRequest
        {
            idea = string.IsNullOrWhiteSpace(idea) ? "Find the treasure" : idea.Trim()
        });

        using (var request = new UnityWebRequest(url, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = 15;
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                failure?.Invoke("Backend unavailable. Using a local quest fallback.");
                yield break;
            }

            try
            {
                string json = request.downloadHandler.text;
                json = NormalizeLegacyReward(json);
                var quest = JsonUtility.FromJson<QuestData>(json);
                if (quest == null)
                {
                    failure?.Invoke("Backend returned an empty quest. Using a local quest fallback.");
                    yield break;
                }

                Debug.Log("QUEST TYPE RECEIVED: " + quest.type);
                quest.EnsureValid();
                success?.Invoke(quest);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Could not parse backend quest JSON: " + exception.Message);
                failure?.Invoke("Backend returned invalid quest data. Using a local quest fallback.");
            }
        }
    }

    private static string NormalizeLegacyReward(string json)
    {
        return Regex.Replace(
            json,
            "(\"reward\"\\s*:\\s*)\"[^\"\\r\\n]*?(\\d+)[^\"\\r\\n]*\"",
            match => match.Groups[1].Value + match.Groups[2].Value,
            RegexOptions.IgnoreCase);
    }

    [Serializable]
    private class QuestRequest
    {
        public string idea;
    }
}
