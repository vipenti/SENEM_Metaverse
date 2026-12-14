using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;

// Backend condiviso con la versione web (repo simlearn, endpoint /v2/...).
// URL: variabile d'ambiente SENEM_BACKEND_URL o argomento "-backend http://host:5000"; default http://127.0.0.1:5000.
// Sessione: una per stanza Photon ("unity-<nome stanza>"), cosi' tutti i client della stanza condividono
// slide, trascritto della lezione e riassunto.
public static class SimlearnBackend
{
    private static string url;
    private static string[] voices;
    private static bool voicesRequested;

    public static string Url
    {
        get
        {
            if (url != null) return url;
            string fromArgs = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-backend") fromArgs = args[i + 1];
            url = (fromArgs ?? Environment.GetEnvironmentVariable("SENEM_BACKEND_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
            return url;
        }
    }

    public static string SessionId
    {
        get
        {
            string room = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom.Name : "offline";
            string id = "unity-" + Regex.Replace(room ?? "", "[^A-Za-z0-9_-]", "_");
            return id.Length > 64 ? id.Substring(0, 64) : id;
        }
    }

    // Voce Piper stabile per studente, scelta tra quelle installate sul server (null = voce di default del server)
    public static string VoiceFor(string studentId)
    {
        if (voices == null || voices.Length == 0) return null;
        int h = 0;
        foreach (char c in studentId ?? "") h = unchecked(h * 31 + c);
        return voices[(h & 0x7fffffff) % voices.Length];
    }

    public static IEnumerator LoadVoices()
    {
        if (voicesRequested) yield break;
        voicesRequested = true;
        using var req = UnityWebRequest.Get(Url + "/v2/voices");
        req.timeout = 5;
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
        {
            voicesRequested = false; // riprova alla prossima occasione
            yield break;
        }
        voices = JsonUtility.FromJson<VoicesResponse>(req.downloadHandler.text)?.voices;
        Debug.Log($"[backend] voci disponibili: {(voices == null ? 0 : voices.Length)}");
    }

    public static UnityWebRequest PostJson(string path, string json)
    {
        var www = new UnityWebRequest(Url + path, "POST")
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
            downloadHandler = new DownloadHandlerBuffer()
        };
        www.SetRequestHeader("Content-Type", "application/json");
        return www;
    }

    // Attende un task Celery (GET /v2/result/<id>); onDone riceve il JSON completo, null se fallito
    public static IEnumerator PollResult(string taskId, Action<string> onDone, float interval = 0.5f, float timeout = 180f)
    {
        float start = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - start < timeout)
        {
            using var poll = UnityWebRequest.Get($"{Url}/v2/result/{taskId}");
            yield return poll.SendWebRequest();
            if (poll.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[backend] /v2/result: {poll.error}");
                onDone(null);
                yield break;
            }
            string body = poll.downloadHandler.text;
            var status = JsonUtility.FromJson<StatusOnly>(body);
            if (status.status == "completed") { onDone(body); yield break; }
            if (status.status == "failed")
            {
                Debug.LogError($"[backend] task fallito: {status.error}");
                onDone(null);
                yield break;
            }
            yield return new WaitForSeconds(interval);
        }
        Debug.LogError("[backend] task scaduto");
        onDone(null);
    }

    [Serializable] private class VoicesResponse { public string[] voices; }
    [Serializable] private class StatusOnly { public string status; public string error; }
}
