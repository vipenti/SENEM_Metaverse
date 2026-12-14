using System;
using System.IO;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using Photon.Pun;

[System.Serializable]
public class RequestData
{
    public string subject;
    public int personality;
    public int intelligence;
    public int interest;
    public int happiness;
    public float participation_level;
    public string audio;
    public string text; // testo gia' pronto: se valorizzato il server salta la trascrizione
    public string student_id; // per memoria personale e scambio diretto
    public string mode = "class"; // "class" (parla alla classe) o "followup" (risponde allo studente che ha la parola)

    public RequestData(string subject, int personality, int intelligence, int interest, int happiness, float participationLevel, string audio, string text = "", string studentId = "", string mode = "class")
    {
        this.text = text;
        this.student_id = studentId;
        this.mode = mode;
        this.subject = subject;
        this.personality = personality;
        this.intelligence = intelligence;
        this.interest = interest;
        this.happiness = happiness;
        this.participation_level = participationLevel;
        this.audio = audio;
    }
}

public class QuestionDispatcher : MonoBehaviour
{
    private StudentHandler studentHandler;
    private bool isTextOnly = false;

    void Start()
    {
        studentHandler = GameObject.Find("StudentHandler").GetComponent<StudentHandler>();
    }

    public void AddQuestionRequest(AudioClip audioClip, SmartStudentController studentController, Personality personality, Intelligence intelligence, Interest interest, Happiness happiness)
    {
        StartCoroutine(SendAudioToServer(audioClip, studentController, personality, intelligence, interest, happiness));
    }

    // Testo del professore gia' trascritto (voce) o scritto (tasto T)
    public void AddTextQuestionRequest(string spokenText, SmartStudentController studentController, Personality personality, Intelligence intelligence, Interest interest, Happiness happiness, string mode = "class")
    {
        RequestData requestData = new RequestData(
            SessionManager.Instance.Subject,
            (int)personality,
            (int)intelligence,
            (int)interest,
            (int)happiness,
            SessionManager.Instance.ParticipationLevel,
            "",
            spokenText,
            studentController.StudentId,
            mode
        );
        StartCoroutine(SendRequestToServer(requestData, studentController));
    }

    // ---------------- Stato della lezione ----------------

    // Il professore ha parlato: viene trascritto UNA volta, registrato nel trascritto della lezione
    // e poi instradato (alla classe, o allo studente che ha la parola).
    public void SubmitProfessorSpeech(AudioClip clip)
    {
        // conversione sincrona: il chiamante distrugge la clip subito dopo
        string json = "{\"audio\":\"" + Convert.ToBase64String(ConvertAudioClipToWav(clip)) + "\"}";
        StartCoroutine(SubmitProfessorSpeechRoutine(json, true));
    }

    public void SubmitProfessorSpeech(string text)
    {
        StartCoroutine(SubmitProfessorSpeechRoutine(JsonUtility.ToJson(new ProfSaidRequest { text = text }), false));
    }

    private IEnumerator SubmitProfessorSpeechRoutine(string json, bool fromAudio)
    {
        string spoken = null;
        using (var www = PostJson(ServerUrl + "/classroom/prof_said", json))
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
                while (spoken == null)
                {
                    using var poll = UnityWebRequest.Get($"{ServerUrl}/result/{res.task_id}");
                    yield return poll.SendWebRequest();
                    if (poll.result != UnityWebRequest.Result.Success)
                    {
                        Debug.LogError($"Trascrizione fallita: {poll.error}");
                        yield break;
                    }
                    var status = JsonUtility.FromJson<TaskStatusResponse>(poll.downloadHandler.text);
                    if (status.status == "completed") spoken = status.text ?? "";
                    else yield return new WaitForSeconds(0.5f);
                }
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
        var body = new StudentSaidRequest { student_id = student.StudentId, name = student.DisplayName, text = text, new_thread = newThread };
        StartCoroutine(FireAndForget(ServerUrl + "/classroom/student_said", JsonUtility.ToJson(body)));
    }

    // Nuova lezione: azzera trascritto e riassunto sul server
    public void ResetClassroom()
    {
        StartCoroutine(FireAndForget(ServerUrl + "/classroom/reset", "{}"));
    }

    private IEnumerator FireAndForget(string url, string json)
    {
        using var www = PostJson(url, json);
        yield return www.SendWebRequest();
        if (www.result != UnityWebRequest.Result.Success)
            Debug.LogWarning($"{url}: {www.error}");
    }

    private static UnityWebRequest PostJson(string url, string json)
    {
        var www = new UnityWebRequest(url, "POST")
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
            downloadHandler = new DownloadHandlerBuffer()
        };
        www.SetRequestHeader("Content-Type", "application/json");
        return www;
    }

    private const string ServerUrl = "http://127.0.0.1:5000";

    [Serializable] private class ProfSaidRequest { public string text; }
    [Serializable] private class ProfSaidResponse { public string status; public string text; public string task_id; }
    [Serializable] private class StudentSaidRequest { public string student_id; public string name; public string text; public bool new_thread; }

    private IEnumerator SendAudioToServer(AudioClip audioClip, SmartStudentController studentController, Personality personality, Intelligence intelligence, Interest interest, Happiness happiness)
    {
        byte[] audioData = ConvertAudioClipToWav(audioClip);

        RequestData requestData = new RequestData(
            SessionManager.Instance.Subject,
            (int)personality,
            (int)intelligence,
            (int)interest,
            (int)happiness,
            SessionManager.Instance.ParticipationLevel,
            Convert.ToBase64String(audioData)
        );

        return SendRequestToServer(requestData, studentController);
    }

    private IEnumerator SendRequestToServer(RequestData requestData, SmartStudentController studentController)
    {
        string jsonData = JsonUtility.ToJson(requestData);
        Debug.Log("Dati JSON inviati: " + jsonData);

        var www = new UnityWebRequest("http://127.0.0.1:5000/generate_audio_response", "POST")
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonData)),
            downloadHandler = new DownloadHandlerBuffer()
        };
        www.SetRequestHeader("Content-Type", "application/json");

        using(www){
            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"Errore nella richiesta al server: {www.error}");
                yield break;
            }

            string jsonResponse = www.downloadHandler.text;
            Debug.Log("Risposta JSON ricevuta (task ID): " + jsonResponse);

            var taskResponse = JsonUtility.FromJson<TaskResponse>(jsonResponse);
            string taskId = taskResponse.task_id;

            bool isCompleted = false;
            string audioBase64 = null;
            string answerText = null;
            bool endExchange = false;
            bool isFollowup = requestData.mode == "followup";

            while (!isCompleted)
            {
                var statusRequest = UnityWebRequest.Get($"http://127.0.0.1:5000/result/{taskId}");
                yield return statusRequest.SendWebRequest();

                if (statusRequest.result == UnityWebRequest.Result.Success)
                {
                    var statusResponse = JsonUtility.FromJson<TaskStatusResponse>(statusRequest.downloadHandler.text);

                    if (statusResponse.status == "completed")
                    {
                        audioBase64 = statusResponse.audio;
                        answerText = statusResponse.text;
                        endExchange = statusResponse.end;
                        isCompleted = true;
                    }
                    else
                    {
                        Debug.Log("Task ancora in corso, attendo...");
                        yield return new WaitForSeconds(1);
                    }
                }
                else
                {
                    Debug.LogError($"Errore nella richiesta di stato del task: {statusRequest.error}");
                    yield break;
                }
            }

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

        try
        {
            byte[] audioData = Convert.FromBase64String(audioBase64);
            Debug.Log("Lunghezza dei byte audio ricevuti: " + audioData.Length);

            // Create a temporary file to store the audio
            string tempFilePath = Path.Combine(Application.persistentDataPath, "tempAudio.wav");
            File.WriteAllBytes(tempFilePath, audioData);

            // Load the audio file as an AudioClip
            www = UnityWebRequestMultimedia.GetAudioClip("file://" + tempFilePath, AudioType.WAV);
        }
        catch (Exception ex)
        {
            Debug.LogError("Errore nella conversione dell'audio Base64 in AudioClip: " + ex.Message);
            callback(null);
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
