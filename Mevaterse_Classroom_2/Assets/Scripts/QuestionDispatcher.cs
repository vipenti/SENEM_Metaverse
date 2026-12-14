using System;
using System.IO;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using Photon.Pun;

// Richiesta a POST /v2/classroom/reply (backend simlearn)
[System.Serializable]
public class ReplyRequest
{
    public string session_id;
    public string student_id;
    public string subject;
    public int personality;
    public int intelligence;
    public int interest;
    public int happiness;
    public float participation_level;
    public string transcript; // parole del professore (gia' trascritte una volta da prof_said)
    public string mode = "class"; // "class" (parla alla classe) o "followup" (risponde allo studente che ha la parola)
    public string voice; // voce Piper; null = default del server
}

public class QuestionDispatcher : MonoBehaviour
{
    private StudentHandler studentHandler;
    private bool isTextOnly = false;

    void Start()
    {
        studentHandler = GameObject.Find("StudentHandler").GetComponent<StudentHandler>();
        StartCoroutine(SimlearnBackend.LoadVoices());
    }

    // Testo del professore gia' trascritto (voce) o scritto (tasto T)
    public void AddTextQuestionRequest(string spokenText, SmartStudentController studentController, Personality personality, Intelligence intelligence, Interest interest, Happiness happiness, string mode = "class")
    {
        var requestData = new ReplyRequest
        {
            session_id = SimlearnBackend.SessionId,
            student_id = studentController.StudentId,
            subject = SessionManager.Instance.Subject,
            personality = (int)personality,
            intelligence = (int)intelligence,
            interest = (int)interest,
            happiness = (int)happiness,
            participation_level = SessionManager.Instance.ParticipationLevel,
            transcript = spokenText,
            mode = mode,
            voice = SimlearnBackend.VoiceFor(studentController.StudentId)
        };
        StartCoroutine(SendRequestToServer(requestData, studentController));
    }

    // ---------------- Stato della lezione ----------------

    // Il professore ha parlato: viene trascritto UNA volta, registrato nel trascritto della lezione
    // e poi instradato (alla classe, o allo studente che ha la parola).
    public void SubmitProfessorSpeech(AudioClip clip)
    {
        // conversione sincrona: il chiamante distrugge la clip subito dopo
        string json = JsonUtility.ToJson(new ProfSaidRequest { session_id = SimlearnBackend.SessionId, audio = Convert.ToBase64String(ConvertAudioClipToWav(clip)) });
        StartCoroutine(SubmitProfessorSpeechRoutine(json, true));
    }

    public void SubmitProfessorSpeech(string text)
    {
        StartCoroutine(SubmitProfessorSpeechRoutine(JsonUtility.ToJson(new ProfSaidRequest { session_id = SimlearnBackend.SessionId, text = text }), false));
    }

    private IEnumerator SubmitProfessorSpeechRoutine(string json, bool fromAudio)
    {
        string spoken = null;
        using (var www = SimlearnBackend.PostJson("/v2/classroom/prof_said", json))
        {
            yield return www.SendWebRequest();
            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"Errore nell'invio del parlato del professore: {www.error}");
                yield break;
            }
            var res = JsonUtility.FromJson<ProfSaidResponse>(www.downloadHandler.text);
            if (res.status == "completed") spoken = res.text;
            else if (!string.IsNullOrEmpty(res.task_id))
            {
                string body = null;
                yield return SimlearnBackend.PollResult(res.task_id, b => body = b);
                if (body == null)
                {
                    Debug.LogError("Trascrizione fallita.");
                    yield break;
                }
                spoken = JsonUtility.FromJson<TaskStatusResponse>(body).text ?? "";
            }
        }

        if (string.IsNullOrWhiteSpace(spoken))
        {
            Debug.Log("Trascrizione vuota: nessuno studente coinvolto.");
            yield break;
        }
        if (fromAudio)
            Logger.Instance.LogInfo($"<color=#7FD4FF>Tu (trascritto)</color>: <i>{spoken}</i>");

        studentHandler.RouteProfessorSpeech(spoken);
    }

    // Lo studente ha effettivamente detto la sua battuta in classe
    public void PostStudentSaid(SmartStudentController student, string text, bool newThread)
    {
        var body = new StudentSaidRequest { session_id = SimlearnBackend.SessionId, student_id = student.StudentId, name = student.DisplayName, text = text, new_thread = newThread };
        StartCoroutine(FireAndForget(SimlearnBackend.PostJson("/v2/classroom/student_said", JsonUtility.ToJson(body))));
    }

    // Nuova lezione: azzera trascritto e riassunto sul server
    public void ResetClassroom()
    {
        var www = UnityWebRequest.Delete($"{SimlearnBackend.Url}/v2/classroom/{SimlearnBackend.SessionId}");
        StartCoroutine(FireAndForget(www));
    }

    private IEnumerator FireAndForget(UnityWebRequest www)
    {
        using (www)
        {
            yield return www.SendWebRequest();
            if (www.result != UnityWebRequest.Result.Success)
                Debug.LogWarning($"{www.url}: {www.error}");
        }
    }

    [Serializable] private class ProfSaidRequest { public string session_id; public string text; public string audio; }
    [Serializable] private class ProfSaidResponse { public string status; public string text; public string task_id; }
    [Serializable] private class StudentSaidRequest { public string session_id; public string student_id; public string name; public string text; public bool new_thread; }

    private IEnumerator SendRequestToServer(ReplyRequest requestData, SmartStudentController studentController)
    {
        bool isFollowup = requestData.mode == "followup";
        string taskId;
        using (var www = SimlearnBackend.PostJson("/v2/classroom/reply", JsonUtility.ToJson(requestData)))
        {
            yield return www.SendWebRequest();
            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"Errore nella richiesta al server: {www.error} {www.downloadHandler.text}");
                if (isFollowup) studentHandler.DeliverFollowup(null, "", studentController, true);
                yield break;
            }
            taskId = JsonUtility.FromJson<TaskResponse>(www.downloadHandler.text).task_id;
        }

        string body = null;
        yield return SimlearnBackend.PollResult(taskId, b => body = b);
        if (body == null)
        {
            if (isFollowup) studentHandler.DeliverFollowup(null, "", studentController, true);
            yield break;
        }
        var statusResponse = JsonUtility.FromJson<TaskStatusResponse>(body);
        string audioBase64 = statusResponse.audio;
        string answerText = statusResponse.text;
        bool endExchange = statusResponse.end;

        if (!string.IsNullOrEmpty(audioBase64))
        {
            Debug.Log("Audio Base64 ricevuto: " + audioBase64);
            StartCoroutine(ConvertBase64ToAudioClip(audioBase64, audioClip =>
            {
                if (audioClip != null && isFollowup)
                {
                    studentHandler.DeliverFollowup(audioClip, answerText, studentController, endExchange);
                }
                else if (audioClip != null)
                {
                    studentHandler.AddAudioToQueue(audioClip, studentController);
                    studentHandler.AddTextToQueue(answerText, studentController);
                }
                else
                {
                    Debug.LogError("Errore nella conversione dell'audio in AudioClip.");
                }
            }));

        }
        else if (string.IsNullOrEmpty(answerText))
        {
            // Lo studente ha scelto di stare zitto (battuta, frase di passaggio, niente da chiedere)
            Debug.Log($"{studentController.DisplayName} resta in silenzio.");
            if (isFollowup)
                studentHandler.DeliverFollowup(null, "", studentController, true);
        }
        else
        {
            Debug.LogError("Risposta audio non valida o mancante.");
        }
    }

    // Converted to coroutine to handle the asynchronous conversion with UnityWebRequest
    private IEnumerator ConvertBase64ToAudioClip(string audioBase64, Action<AudioClip> callback)
    {
        if (string.IsNullOrEmpty(audioBase64))
        {
            callback(null);
            yield break;
        }

        UnityWebRequest www = null;
        string tempFilePath = null;

        try
        {
            byte[] audioData = Convert.FromBase64String(audioBase64);
            Debug.Log("Lunghezza dei byte audio ricevuti: " + audioData.Length);

            // Create a temporary file to store the audio
            tempFilePath = Path.Combine(Application.persistentDataPath, $"tempAudio_{Guid.NewGuid():N}.wav"); // risposte in parallelo
            File.WriteAllBytes(tempFilePath, audioData);

            // Load the audio file as an AudioClip
            www = UnityWebRequestMultimedia.GetAudioClip("file://" + tempFilePath, AudioType.WAV);
        }
        catch (Exception ex)
        {
            Debug.LogError("Errore nella conversione dell'audio Base64 in AudioClip: " + ex.Message);
            callback(null);
            yield break;
        }

        using(www)
        {
            yield return www.SendWebRequest();

            if (www.result == UnityWebRequest.Result.ConnectionError || www.result == UnityWebRequest.Result.ProtocolError)
            {
                Debug.LogError(www.error);
                callback(null);
                yield break;
            }

            AudioClip audioClip = DownloadHandlerAudioClip.GetContent(www);
            try { File.Delete(tempFilePath); } catch (IOException) { }
            callback(audioClip);
        }
    }

    // Funzione per convertire l�audio in formato WAV
    private byte[] ConvertAudioClipToWav(AudioClip clip)
    {
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            int hz = clip.frequency;
            int channels = clip.channels;
            int samples = clip.samples;

            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples * channels * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(hz);
            writer.Write(hz * channels * 2);
            writer.Write((short)(channels * 2));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(samples * channels * 2);

            float[] data = new float[samples * channels];
            clip.GetData(data, 0);

            foreach (float s in data)
            {
                short value = (short)(s * short.MaxValue);
                writer.Write(value);
            }

            return stream.ToArray();
        }
    }

    public void SetIsTextOnly(bool value)
    {
        this.isTextOnly = value;
    }

    [Serializable]
    private class TaskResponse
    {
        public string task_id;
    }

    [Serializable]
    private class TaskStatusResponse
    {
        public string status;
        public string audio;
        public string text;
        public bool end; // lo studente chiude lo scambio diretto
    }
}
