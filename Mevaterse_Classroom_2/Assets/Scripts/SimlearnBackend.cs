using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;

// Backend condiviso con la versione web (repo simlearn, endpoint /v2/...).
// URL: variabile d'ambiente SENEM_BACKEND_URL o argomento "-backend http://host:5000"; default http://127.0.0.1:5000.
// Sessione: una per stanza Photon ("unity-<nome stanza>", o quella data dal server col codice docente), cosi' tutti i client della stanza condividono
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

    // Con il login a codice (StudySession) la sessione la dà il server (POST /v2/session) e passa agli altri
    // client nelle proprietà della stanza; senza, è "unity-<nome stanza>" come prima.
    public static string SessionId
    {
        get
        {
            if (PhotonNetwork.InRoom)
            {
                if (PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(StudySession.RoomKey, out object sid) &&
                    sid is string s && s.Length > 0) return s;
                return SessionIdFor(PhotonNetwork.CurrentRoom.Name);
            }
            return StudySession.SessionId ?? SessionIdFor("offline");
        }
    }

    // Sessione della stanza che si chiamerà così (la home carica le slide prima di creare la stanza)
    public static string SessionIdFor(string roomName)
    {
        string id = "unity-" + Regex.Replace(roomName ?? "", "[^A-Za-z0-9_-]", "_");
        return id.Length > 64 ? id.Substring(0, 64) : id;
    }

    // Voce Piper stabile per studente, scelta tra quelle installate sul server (null = voce di default del server).
    // Se si sa il genere dello studente, solo tra le voci dello stesso genere (prima una ragazza poteva avere "riccardo").
    public static string VoiceFor(string studentId, bool? female = null)
    {
        if (voices == null || voices.Length == 0) return null;
        var candidates = new System.Collections.Generic.List<string>();
        if (female.HasValue)
            foreach (string v in voices) if (VoiceIsFemale(v) == female) candidates.Add(v);
        if (candidates.Count == 0) candidates.AddRange(voices);
        int h = 0;
        foreach (char c in studentId ?? "") h = unchecked(h * 31 + c);
        return candidates[(h & 0x7fffffff) % candidates.Count];
    }

    // Genere di una voce Piper dal nome del parlante ("it_IT-paola-medium"); null se non si sa
    private static readonly string[] FemaleSpeakers = { "paola", "giulia", "maria", "anna", "sara", "chiara", "elena", "francesca", "laura", "lucia" };
    private static readonly string[] MaleSpeakers = { "riccardo", "marco", "luca", "giovanni", "paolo", "giuseppe", "andrea", "matteo", "francesco", "antonio" };
    public static bool? VoiceIsFemale(string voice)
    {
        string v = (voice ?? "").ToLowerInvariant();
        foreach (string n in FemaleSpeakers) if (v.Contains("-" + n)) return true;
        foreach (string n in MaleSpeakers) if (v.Contains("-" + n)) return false;
        return null;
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
