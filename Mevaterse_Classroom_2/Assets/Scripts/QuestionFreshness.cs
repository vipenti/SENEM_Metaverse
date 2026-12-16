using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

// Domande che invecchiano in coda.
// Le domande vengono generate tutte nello stesso istante (quando il professore parla), in parallelo:
// due studenti possono chiedere la stessa cosa, e quando li chiami magari hai già risposto parlando con un altro.
//  - ClassTimeline: contatore di "cose dette in classe" (professore o studenti), per sapere se una domanda è vecchia
//  - QuestionSimilarity: confronto a parole (senza LLM) per scartare le domande quasi identiche
//  - QuestionFreshness.Recheck: quando chiami uno studente con una domanda vecchia chiede al server se è ancora
//    sensata. Usa POST /v2/queue/recheck se il server lo ha; altrimenti (404) la rigenera con /v2/classroom/reply,
//    che conosce già il trascritto della lezione (circa 2 s).

public static class ClassTimeline
{
    // Sale ogni volta che in classe viene detto qualcosa (parlato del professore trascritto, battuta di uno studente)
    public static int Turn { get; private set; }
    public static void Advance() { Turn++; }
    public static void Reset() { Turn = 0; } // nuova lezione (le statiche sopravvivono tra un Play e l'altro nell'editor)
}

public static class QuestionSimilarity
{
    // Parole che non dicono nulla sul contenuto (italiano + inglese), già senza accenti
    private static readonly HashSet<string> Stop = new HashSet<string>(
        ("prof professore professoressa scusi scusa allora quindi pero perche come cosa cose quale quali quando dove chi " +
         "il lo la i gli le un uno una di a da in con su per tra fra del dello della dei degli delle al allo alla ai agli " +
         "alle dal dallo dalla dai dagli dalle nel nello nella nei negli nelle sul sullo sulla sui sugli sulle col coi " +
         "e ed o od ma se che non si ci ne mi ti vi lo sono sei e era erano essere stato stata ha hanno ho hai abbiamo " +
         "avere fa fanno fare puo possono potrebbe potremmo deve devono dovrebbe viene vengono molto piu meno anche " +
         "ancora gia sempre mai tutto tutti tutte questo questa questi queste quello quella quelli quelle cioe tipo " +
         "esempio senso modo caso volta parte bene ok vero davvero praticamente esattamente secondo lei voi noi io tu " +
         "the a an of to in on for with is are was were be been it this that these those what how why when which who " +
         "do does did can could would should will not and or but if so than then there here about into from as at by")
        .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

    private const int StemLength = 6;      // "calcolare" e "calcola" -> "calcol"
    private const int MinWords = 3;        // sotto le 3 parole utili non si giudica
    public const float Threshold = 0.6f;   // parole in comune / parole della domanda più corta

    public static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>();
        if (string.IsNullOrEmpty(text)) return words;
        string plain = RemoveAccents(text.ToLowerInvariant());
        var sb = new StringBuilder();
        foreach (char c in plain + " ")
        {
            if (char.IsLetterOrDigit(c)) { sb.Append(c); continue; }
            if (sb.Length > 0)
            {
                string w = sb.ToString();
                sb.Clear();
                if (w.Length < 3 || Stop.Contains(w)) continue;
                words.Add(w.Length > StemLength ? w.Substring(0, StemLength) : w);
            }
        }
        return words;
    }

    // 0..1: quante parole utili ha in comune con l'altra, rispetto alla più corta delle due
    public static float Score(string a, string b)
    {
        var wa = Words(a);
        var wb = Words(b);
        int min = Mathf.Min(wa.Count, wb.Count);
        if (min < MinWords) return 0f;
        int common = 0;
        foreach (string w in wa) if (wb.Contains(w)) common++;
        return (float)common / min;
    }

    public static bool SameQuestion(string a, string b) => Score(a, b) >= Threshold;

    private static string RemoveAccents(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

public class QuestionFreshness : MonoBehaviour
{
    public enum Verdict { Keep, Rewrite, Drop }

    // Spento per ora (Viviana): il ricontrollo scartava ~70% delle domande ("niente, mi avete già risposto").
    // Con false lo studente chiamato fa la sua domanda così com'è; true = ricontrolla le domande vecchie.
    public static bool Enabled = false;

    public class Result
    {
        public Verdict verdict = Verdict.Keep;
        public string text;      // nuova domanda (Rewrite) o battuta facoltativa (Drop)
        public AudioClip clip;   // audio della nuova domanda / della battuta, se c'è
        public string questionId; // id della nuova battuta, se il server lo manda (log dello studio)
    }

    private const float TimeoutSeconds = 15f;
    private static bool recheckMissing; // il server non ha /v2/queue/recheck: uso subito il ripiego

    // Nuova lezione: riprova /recheck (il server potrebbe essere stato aggiornato nel frattempo)
    public static void ResetForNewLesson()
    {
        recheckMissing = false;
        QuestionDispatcher.answerMissing = false;
        QuestionDispatcher.classifyMissing = false;
        ClassTimeline.Reset();
    }

    private QuestionDispatcher dispatcher;

    void Start()
    {
        GameObject qd = GameObject.Find("QuestionDispatcher");
        if (qd != null) dispatcher = qd.GetComponent<QuestionDispatcher>();
    }

    public IEnumerator Recheck(SmartStudentController student, System.Action<Result> done)
    {
        Result result = null;
        Coroutine work = StartCoroutine(RecheckRoutine(student, r => result = r));
        float start = Time.realtimeSinceStartup;
        while (result == null && Time.realtimeSinceStartup - start < TimeoutSeconds) yield return null;
        if (result == null)
        {
            StopCoroutine(work);
            Debug.LogWarning($"[recheck] {student.DisplayName}: nessuna risposta in {TimeoutSeconds} s, tengo la domanda.");
            result = new Result();
        }
        done(result);
    }

    private IEnumerator RecheckRoutine(SmartStudentController student, System.Action<Result> done)
    {
        string body = null;
        if (!recheckMissing)
        {
            bool missing = false;
            yield return PostAndWait("/v2/queue/recheck", JsonUtility.ToJson(BuildRequest(student)), b => body = b, () => missing = true);
            if (missing)
            {
                recheckMissing = true;
                Debug.Log("[recheck] /v2/queue/recheck non c'è sul server: rigenero le domande con /v2/classroom/reply.");
            }
            else if (body == null)
            {
                done(new Result()); // errore di rete: meglio la domanda vecchia che niente
                yield break;
            }
        }

        if (recheckMissing)
        {
            // Ripiego: stessa richiesta di quando ha alzato la mano. Il server ora conosce anche quello che è stato
            // detto nel frattempo, quindi fa un'altra domanda o resta zitto (testo vuoto).
            var reply = new ReplyRequest
            {
                session_id = SimlearnBackend.SessionId,
                student_id = student.StudentId,
                subject = SessionManager.Instance.Subject,
                personality = (int)student.personality,
                intelligence = (int)student.intelligence,
                interest = (int)student.interest,
                happiness = (int)student.happiness,
                participation_level = SessionManager.Instance.ParticipationLevel,
                characteristics = student.Profile,
                transcript = student.QuestionTrigger ?? "",
                mode = "class",
                voice = student.Voice
            };
            yield return PostAndWait("/v2/classroom/reply", JsonUtility.ToJson(reply), b => body = b, null);
            if (body == null) { done(new Result()); yield break; }
            var r = JsonUtility.FromJson<RecheckResponse>(body);
            if (string.IsNullOrEmpty(r.text) || string.IsNullOrEmpty(r.audio)) { done(new Result { verdict = Verdict.Drop }); yield break; }
            AudioClip clip = null;
            yield return dispatcher.ConvertBase64ToAudioClip(r.audio, c => clip = c);
            done(clip != null ? new Result { verdict = Verdict.Rewrite, text = r.text, clip = clip, questionId = r.question_id } : new Result());
            yield break;
        }

        var res = JsonUtility.FromJson<RecheckResponse>(body);
        Verdict verdict = res.action == "drop" ? Verdict.Drop : res.action == "rewrite" ? Verdict.Rewrite : Verdict.Keep;
        AudioClip audio = null;
        if (!string.IsNullOrEmpty(res.audio)) yield return dispatcher.ConvertBase64ToAudioClip(res.audio, c => audio = c);
        if (verdict == Verdict.Rewrite && (audio == null || string.IsNullOrEmpty(res.text))) verdict = Verdict.Keep;
        done(new Result { verdict = verdict, text = res.text, clip = audio, questionId = res.question_id });
    }

    private RecheckRequest BuildRequest(SmartStudentController s)
    {
        return new RecheckRequest
        {
            session_id = SimlearnBackend.SessionId,
            student_id = s.StudentId,
            name = s.DisplayName,
            question = s.PendingQuestionText ?? "",
            trigger = s.QuestionTrigger ?? "",
            turns_since = Mathf.Max(0, ClassTimeline.Turn - s.QuestionStamp),
            subject = SessionManager.Instance.Subject,
            personality = (int)s.personality,
            intelligence = (int)s.intelligence,
            interest = (int)s.interest,
            happiness = (int)s.happiness,
            participation_level = SessionManager.Instance.ParticipationLevel,
            characteristics = s.Profile,
            voice = s.Voice
        };
    }

    // POST + eventuale attesa del task. onBody riceve il JSON finale (null se errore); onMissing se l'endpoint non esiste.
    private static IEnumerator PostAndWait(string path, string json, System.Action<string> onBody, System.Action onMissing)
    {
        string first;
        using (var www = SimlearnBackend.PostJson(path, json))
        {
            yield return www.SendWebRequest();
            if (StudySession.CheckRevoked(www)) { onBody(null); yield break; }
            if (www.responseCode == 404 || www.responseCode == 405)
            {
                if (onMissing != null) { onMissing(); yield break; }
            }
            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[recheck] {path}: {www.error} {www.downloadHandler.text}");
                onBody(null);
                yield break;
            }
            first = www.downloadHandler.text;
        }

        var head = JsonUtility.FromJson<RecheckResponse>(first);
        if (head.status == "completed" || string.IsNullOrEmpty(head.task_id)) { onBody(first); yield break; }

        string body = null;
        yield return SimlearnBackend.PollResult(head.task_id, b => body = b, 0.3f, TimeoutSeconds);
        onBody(body);
    }

    [Serializable]
    private class RecheckRequest
    {
        public string session_id;
        public string student_id;
        public string name;
        public string question;   // la domanda già pronta (testo; l'audio ce l'ha il client)
        public string trigger;    // le parole del professore che gliel'hanno fatta venire in mente
        public int turns_since;   // quante battute sono state dette in classe da allora
        public string subject;
        public int personality, intelligence, interest, happiness;
        public float participation_level;
        public StudentProfile characteristics;   // le 12 caratteristiche (vedi ReplyRequest)
        public string voice;
    }

    [Serializable]
    private class RecheckResponse
    {
        public string status;
        public string task_id;
        public string action;   // "keep" | "rewrite" | "drop"  (solo /recheck)
        public string text;
        public string audio;
        public string question_id;   // id della battuta nuova (server con il log dello studio)
    }
}
