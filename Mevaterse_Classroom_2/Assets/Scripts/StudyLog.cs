using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

// Eventi della lezione per lo studio: POST /v2/log {"session_id", "events":[...]} (1-50 eventi per chiamata).
// Si mandano solo dal client che ha aperto la sessione (StudySession.Owner), anche con il codice prova
// (il server risponde recorded:false). Raccolti e spediti ogni FlushSeconds, o subito a 50; lesson_end subito.
//
// Formato (sezione 6 di docs/VR_INTEGRATION.md): {"type", "student_id" (facoltativo), "ts" (ISO 8601), "data":{...}}.
// Il server accetta SOLO questi tipi (un altro dà 400):
//   hand_raised    student_id, data {question_id, position}          alza la mano (position = n° in coda, da 1)
//   student_spoke  student_id, data {question_id, via, waited_ms, text}   PARTE l'audio dello studente
//                  via = "next" (Spazio/A: il primo in coda), "number" (tasti 1-9), "point" (mirato col mouse,
//                  con lo sguardo o col controller), "called" (chiamato senza mano alzata: risponde alla domanda del prof),
//                  "followup" (replica dentro uno scambio già aperto)
//                  waited_ms = da quando ha alzato la mano (next/number/point), da quando il prof ha finito di
//                  parlare (called/followup)
//   hands_lowered  data {raised, preparing}                          il prof abbassa tutte le mani (in Unity non c'è)
//   slide_change   data {from, to}                                   indici delle slide, da 0
//   lesson_end     data {duration_ms, unanswered}                    unanswered = mani ancora alzate
//   status         data {what, ...}                                  il resto:
//                  {what:"recheck", student_id, question_id, action:"keep"|"drop"|"rewrite"}
//                  {what:"hand_lowered", student_id, question_id, reason}: abbassa la mano da solo, senza parlare;
//                  reason = "tired" (aspettava da troppo), "same_question" (un altro ha appena detto la stessa cosa),
//                  "recheck_drop" (chiamato, ma la domanda non ha più senso)
// question_id = il question_id del risultato del server se c'è, altrimenti il task_id di reply/answer/recheck.
// Facoltativi (sezione 7):
//   POST /v2/log/segment {session_id, audio, duration_ms, slide, ts}   ogni clip del prof (stesso base64 di prof_said)
//   POST /v2/log/pdf     multipart: session_id + file                  il PDF della lezione, una volta sola
public class StudyLog : MonoBehaviour
{
    private const float FlushSeconds = 3f;
    private const int MaxBatch = 50;
    private const int MaxBacklog = 2000;   // server irraggiungibile a lungo: i più vecchi si perdono

    private static StudyLog instance;
    private readonly List<JObject> pending = new List<JObject>();
    private float lastFlush;
    private bool sending;

    private static StudyLog I
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("StudyLog");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<StudyLog>();
            }
            return instance;
        }
    }

    public static bool On => StudySession.Owner;

    // ---------------------------------------------------------------- eventi

    public static void HandRaised(SmartStudentController s, string questionId, int position) =>
        Add("hand_raised", s, new JObject { ["question_id"] = questionId, ["position"] = position });

    public static void StudentSpoke(SmartStudentController s, string questionId, string via, long waitedMs, string text) =>
        Add("student_spoke", s, new JObject
        {
            ["question_id"] = questionId, ["via"] = via,
            ["waited_ms"] = waitedMs >= 0 ? new JValue(waitedMs) : JValue.CreateNull(), ["text"] = text,
        });

    // Uno studente abbassa la mano da solo senza parlare (hands_lowered è "il prof abbassa tutte le mani")
    public static void HandLowered(SmartStudentController s, string questionId, string reason) =>
        Add("status", null, new JObject
        {
            ["what"] = "hand_lowered", ["student_id"] = s.StudentId, ["question_id"] = questionId, ["reason"] = reason,
        });

    // Ricontrollo di una domanda in coda prima di farla (/v2/queue/recheck)
    public static void Recheck(SmartStudentController s, string questionId, string action) =>
        Add("status", null, new JObject
        {
            ["what"] = "recheck", ["student_id"] = s.StudentId, ["question_id"] = questionId, ["action"] = action,
        });

    private static int slide;
    public static void SlideChange(int from, int to)
    {
        slide = to;
        Add("slide_change", null, new JObject { ["from"] = from, ["to"] = to });
    }

    // Fine lezione: spedisce subito tutto quello che resta (la sessione si chiude subito dopo)
    public static void LessonEnd(int unanswered)
    {
        if (!On) return;
        Add("lesson_end", null, new JObject { ["duration_ms"] = StudySession.ElapsedMs, ["unanswered"] = unanswered });
        I.FlushAll(StudySession.SessionId);
    }

    // Nuova lezione: si riparte dalla slide 0 e il PDF si può mandare di nuovo
    public static void StartLesson()
    {
        slide = 0;
        pdfSentFor = null;
    }

    private static string Now => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static void Add(string type, SmartStudentController student, JObject data)
    {
        if (!On) return;
        var ev = new JObject { ["type"] = type };
        if (student != null) ev["student_id"] = student.StudentId;
        ev["ts"] = Now;
        ev["data"] = data;
        StudyLog log = I;
        log.pending.Add(ev);
        if (log.pending.Count > MaxBacklog) log.pending.RemoveRange(0, log.pending.Count - MaxBacklog);
        if (log.pending.Count >= MaxBatch) log.Flush();
    }

    // ---------------------------------------------------------------- invio

    void Update()
    {
        if (pending.Count > 0 && !sending && Time.unscaledTime - lastFlush > FlushSeconds) Flush();
    }

    private void Flush()
    {
        if (sending || pending.Count == 0 || !On) return;
        StartCoroutine(Send(StudySession.SessionId, Take(), requeue: true));
    }

    private void FlushAll(string sid)
    {
        while (pending.Count > 0) StartCoroutine(Send(sid, Take(), requeue: false));
    }

    private List<JObject> Take()
    {
        int n = Mathf.Min(MaxBatch, pending.Count);
        var batch = pending.GetRange(0, n);
        pending.RemoveRange(0, n);
        return batch;
    }

    private IEnumerator Send(string sid, List<JObject> batch, bool requeue)
    {
        sending = requeue;
        lastFlush = Time.unscaledTime;
        var body = new JObject { ["session_id"] = sid, ["events"] = new JArray(batch) };
        using (var req = SimlearnBackend.PostJson("/v2/log", body.ToString(Formatting.None)))
        {
            req.timeout = 10;
            yield return req.SendWebRequest();
            if (requeue) sending = false;
            if (StudySession.CheckRevoked(req)) yield break;
            if (req.result == UnityWebRequest.Result.ConnectionError && requeue && sid == StudySession.SessionId)
            {
                pending.InsertRange(0, batch); // server irraggiungibile: riprovo al prossimo giro
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
                Debug.LogWarning($"[studio] /v2/log: {req.responseCode} {req.error} {req.downloadHandler.text}");
        }
    }

    // ---------------------------------------------------------------- facoltativi (sezione 7)

    // Audio di una clip del professore: stessa stringa base64 mandata a /v2/classroom/prof_said
    public static void Segment(string audioBase64, long durationMs)
    {
        if (!On || string.IsNullOrEmpty(audioBase64)) return;
        var body = new JObject
        {
            ["session_id"] = StudySession.SessionId, ["audio"] = audioBase64,
            ["duration_ms"] = durationMs, ["slide"] = slide, ["ts"] = Now,
        };
        I.StartCoroutine(I.Post(SimlearnBackend.PostJson("/v2/log/segment", body.ToString(Formatting.None))));
    }

    // Il PDF della lezione: una volta sola per sessione (il primo; un cambio PDF in aula non si rimanda)
    private static string pdfSentFor;
    public static void Pdf(string path)
    {
        if (!On || string.IsNullOrEmpty(path) || pdfSentFor == StudySession.SessionId) return;
        byte[] pdf;
        try { pdf = File.ReadAllBytes(path); }
        catch (Exception e) { Debug.LogWarning($"[studio] PDF non letto per /v2/log/pdf: {e.Message}"); return; }
        pdfSentFor = StudySession.SessionId;
        var form = new List<IMultipartFormSection>
        {
            new MultipartFormDataSection("session_id", StudySession.SessionId),
            new MultipartFormFileSection("file", pdf, Path.GetFileName(path), "application/pdf"),
        };
        var req = UnityWebRequest.Post($"{SimlearnBackend.Url}/v2/log/pdf", form);
        req.timeout = 120;
        I.StartCoroutine(I.Post(req));
    }

    private IEnumerator Post(UnityWebRequest req)
    {
        using (req)
        {
            yield return req.SendWebRequest();
            if (StudySession.CheckRevoked(req)) yield break;
            if (req.result != UnityWebRequest.Result.Success)
                Debug.LogWarning($"[studio] {req.url}: {req.responseCode} {req.error} {req.downloadHandler.text}");
        }
    }
}
