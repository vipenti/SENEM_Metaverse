using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

// Login con codice docente e sessione registrata per lo studio (sistema di Marco sul server simlearn unito,
// guida docs/VR_INTEGRATION.md del branch feature/study).
//
//   POST /v2/code        {"code"}                      -> {"kind","study","class_saved","class"}   403 / 409
//   POST /v2/roster/save {"code","client":"vr","class"} -> 201 classe salvata / 409 già salvata da altri
//   POST /v2/session     {"code","client":"vr","config"} -> {"session_id","kind"}
//
// Una classe per codice, condivisa tra web e VR (esperimento: stesso docente, stessa classe nelle due sessioni):
// il primo client che usa il codice la fissa, l'altro la carica. class_saved = true: la classe arriva dal server e
// nella home non si cambia. false: il docente la configura nella home e "Crea lezione" la salva (formato senem-class).
//
// Il session_id ricevuto sostituisce "unity-<argomento>" in tutte le chiamate (SimlearnBackend.SessionId) e
// passa agli altri client nelle proprietà della stanza Photon (RoomKey).
// Codice studio (S-...): la lezione viene registrata. Codice prova (T-...): il server non registra niente.
//
// ACCESO di default: il server unito (feature/study-classroom) accetta su /v2/slide solo session_id dati da
// /v2/session, quindi "unity-<argomento>" non funziona più. Si spegne (solo per un server vecchio) con:
//   - argomento "-nostudy" sulla riga di comando, oppure variabile d'ambiente SENEM_STUDY=0
//   - nell'editor: menu SENEM > Login con codice docente (studio), togliendo la spunta
public static class StudySession
{
    public const string RoomKey = "sid";   // proprietà della stanza con il session_id del server
    private const string PrefsKey = "SENEM.StudyOff";   // 1 = spento

    // ---------------------------------------------------------------- opzione

    private static bool? enabled;
    public static bool Enabled
    {
        get
        {
            if (enabled.HasValue) return enabled.Value;
            bool on = PlayerPrefs.GetInt(PrefsKey, 0) != 1 && Environment.GetEnvironmentVariable("SENEM_STUDY") != "0";
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a == "-study") on = true;
                if (a == "-nostudy") on = false;
            }
            enabled = on;
            return on;
        }
    }

#if UNITY_EDITOR
    [UnityEditor.MenuItem("SENEM/Login con codice docente (studio)")]
    private static void ToggleInEditor()
    {
        bool on = PlayerPrefs.GetInt(PrefsKey, 0) == 1;   // era spento: lo accendo
        PlayerPrefs.SetInt(PrefsKey, on ? 0 : 1);
        PlayerPrefs.Save();
        enabled = null;
        Debug.Log($"[studio] login con codice docente {(on ? "ACCESO" : "spento")} (vale dal prossimo Play)");
    }

    [UnityEditor.MenuItem("SENEM/Login con codice docente (studio)", true)]
    private static bool ToggleInEditorCheck()
    {
        UnityEditor.Menu.SetChecked("SENEM/Login con codice docente (studio)", PlayerPrefs.GetInt(PrefsKey, 0) != 1);
        return true;
    }
#endif

    // ---------------------------------------------------------------- codice

    public static string Code { get; private set; }
    public static string Kind { get; private set; }          // "study" | "test" | null (non verificato)
    public static bool Verified => Kind != null;
    public static bool IsStudy => Kind == "study";
    public static bool Recorded => IsStudy;                   // con il codice prova il server non registra
    public static JObject Study { get; private set; }         // blocco "study" così com'è arrivato
    public static List<StudentSpec> FixedClass { get; private set; }   // classe già salvata per questo codice
    public static bool HasFixedClass => Verified && FixedClass != null && FixedClass.Count > 0;
    public static string ClassSavedBy { get; private set; }             // "web" / "vr", se il server lo dice
    public const int MaxClass = 42;                                      // limite di /v2/roster/save
    public static JToken Participation => Study?["participation"];
    public static string StudySubject => (string)(Study?["subject"] ?? Study?["topic"] ?? Study?["title"]);
    // lo studio può chiedere che la lezione abbia le slide
    public static bool SlidesRequired => IsStudy && Study?["slidesRequired"]?.Type == JTokenType.Boolean && (bool)Study["slidesRequired"];

    public enum CodeResult { Ok, Invalid, NotConfigured, Unreachable }

    public static string Normalize(string code) => (code ?? "").Trim().ToUpperInvariant();

    public static IEnumerator CheckCode(string rawCode, Action<CodeResult, string> done)
    {
        string code = Normalize(rawCode);
        var body = new JObject { ["code"] = code };
        using var req = SimlearnBackend.PostJson("/v2/code", body.ToString(Newtonsoft.Json.Formatting.None));
        req.timeout = 8;
        yield return req.SendWebRequest();
        long rc = req.responseCode;
        string text = req.downloadHandler != null ? req.downloadHandler.text : "";

        if (rc == 200)
        {
            JObject res;
            try { res = JObject.Parse(text); }
            catch (Exception e) { done(CodeResult.Unreachable, "risposta non valida: " + e.Message); yield break; }
            Code = code;
            Kind = (string)res["kind"] == "study" ? "study" : "test";
            Study = res["study"] as JObject;
            bool saved = res["class_saved"]?.Type == JTokenType.Boolean && (bool)res["class_saved"];
            SetClass(saved ? res["class"] as JObject : null, (string)res["saved_by"]);
            Debug.Log($"[studio] codice {code}: {Kind}, " +
                      (HasFixedClass ? $"classe salvata ({FixedClass.Count} studenti)" : "classe ancora da salvare"));
            done(CodeResult.Ok, null);
            yield break;
        }

        Forget();
        if (rc == 403) done(CodeResult.Invalid, ErrorOf(text) ?? "Codice non valido");
        else if (rc == 409) done(CodeResult.NotConfigured, ErrorOf(text) ?? "Studio non ancora configurato");
        else if (rc == 404 || rc == 405) done(CodeResult.Unreachable, "il server non ha ancora il login con codice");
        else done(CodeResult.Unreachable, string.IsNullOrEmpty(req.error) ? $"errore {rc}" : req.error);
    }

    public static void Forget()
    {
        Code = null;
        Kind = null;
        Study = null;
        FixedClass = null;
        ClassSavedBy = null;
    }

    private static void SetClass(JObject cls, string savedBy)
    {
        FixedClass = cls != null ? ParseStudents(cls["students"] as JArray) : null;
        ClassSavedBy = savedBy ?? (string)cls?["saved_by"];
    }

    // ---------------------------------------------------------------- classe del codice (prima volta)

    // La classe configurata nella home, nel formato senem-class di /v2/roster/save
    public static JObject ToSenemClass(IList<StudentSpec> students)
    {
        var arr = new JArray();
        foreach (StudentSpec s in students)
        {
            if (s.appearanceSeed == 0) s.appearanceSeed = UnityEngine.Random.Range(1, int.MaxValue);
            arr.Add(new JObject
            {
                ["name"] = s.name.Length > 40 ? s.name.Substring(0, 40) : s.name,
                ["gender"] = s.female ? "f" : "m",
                ["voice"] = s.voice ?? (s.female ? "it_IT-paola-medium" : "it_IT-riccardo-x_low"),
                ["voiceRate"] = s.voiceRate > 0 ? s.voiceRate : 1.0,
                ["camOff"] = s.camOff,
                ["features"] = JObject.Parse(JsonUtility.ToJson(s.profile)),
                // l'aspetto 3D di Unity: un seme da cui StudentApperance rigenera le stesse scelte (mesh e colori)
                ["appearance"] = new JObject
                {
                    ["web"] = JValue.CreateNull(),
                    ["vr"] = new JObject { ["format"] = "senem-vr-seed", ["version"] = 1, ["seed"] = s.appearanceSeed },
                },
            });
        }
        return new JObject { ["format"] = "senem-class", ["version"] = 1, ["students"] = arr };
    }

    public enum SaveResult { Saved, AlreadySaved, Invalid, Failed }

    // Salva la classe per questo codice. Saved / AlreadySaved: FixedClass è la classe del server (quella
    // normalizzata, o quella salvata prima da un altro client) e va usata quella.
    public static IEnumerator SaveClass(IList<StudentSpec> students, Action<SaveResult, string> done)
    {
        var body = new JObject { ["code"] = Code, ["client"] = "vr", ["class"] = ToSenemClass(students) };
        using var req = SimlearnBackend.PostJson("/v2/roster/save", body.ToString(Newtonsoft.Json.Formatting.None));
        req.timeout = 15;
        yield return req.SendWebRequest();
        long rc = req.responseCode;
        string text = req.downloadHandler != null ? req.downloadHandler.text : "";
        Debug.Log($"[studio] /v2/roster/save -> {rc} {(text.Length > 300 ? text.Substring(0, 300) + "…" : text)}");
        JObject res = null;
        try { res = JObject.Parse(text); } catch { }
        if ((rc == 200 || rc == 201 || rc == 409) && ClassIn(res) is JObject cls)
        {
            SetClass(cls, (string)res["saved_by"]);
            if (HasFixedClass) { done(rc == 409 ? SaveResult.AlreadySaved : SaveResult.Saved, null); yield break; }
        }
        if (rc == 403) Forget();
        string error = ErrorOf(text) ?? (string.IsNullOrEmpty(req.error) ? $"errore {rc}" : req.error);
        done(rc == 400 || rc == 403 ? SaveResult.Invalid : SaveResult.Failed, error);
    }

    // la classe nella risposta: {"class":{...}} oppure direttamente {"format":"senem-class",...}
    private static JObject ClassIn(JObject res)
    {
        if (res == null) return null;
        if (res["class"] is JObject c) return c;
        return res["students"] is JArray ? res : null;
    }

    // class.students[] (senem-class) = {name, gender "m"/"f", voice, voiceRate, camOff, features:{le 12},
    // legacy_traits:{personality, intelligence, interest, happiness}, appearance:{web, vr}}. Accetto anche "traits"
    // (il blocco study di Marco) e un "id" se c'è; altrimenti l'id è "s<posizione>", come gli id di Marco.
    // I 4 tratti Unity li ricava dalle 12 caratteristiche come sempre; se non coincidono con legacy_traits lo scrive nel log.
    private static List<StudentSpec> ParseStudents(JArray arr)
    {
        if (arr == null) return null;
        var list = new List<StudentSpec>();
        foreach (JToken t in arr)
        {
            if (!(t is JObject s)) continue;
            var spec = new StudentSpec
            {
                studyId = s["id"]?.ToString() ?? $"s{list.Count}",
                name = (string)s["name"] ?? "",
                voice = (string)s["voice"],
                voiceRate = s["voiceRate"]?.Type == JTokenType.Float || s["voiceRate"]?.Type == JTokenType.Integer ? (float)s["voiceRate"] : 1f,
                camOff = s["camOff"]?.Type == JTokenType.Boolean && (bool)s["camOff"],
                custom = true,
                profile = new StudentProfile(),
            };
            if ((s["features"] ?? s["traits"]) is JObject traits)
            {
                // stessi nomi dei campi di StudentProfile (sono le chiavi JSON di "characteristics")
                try { JsonUtility.FromJsonOverwrite(traits.ToString(Newtonsoft.Json.Formatting.None), spec.profile); }
                catch (Exception e) { Debug.LogWarning($"[studio] caratteristiche di {spec.name} non leggibili: {e.Message}"); }
            }
            if (!spec.profile.IsValid)
            {
                Debug.LogWarning($"[studio] {spec.name}: caratteristiche fuori 1..5, uso i valori validi e 3 per gli altri");
                for (int i = 0; i < StudentProfile.Count; i++)
                    if (spec.profile[i] < StudentProfile.Min || spec.profile[i] > StudentProfile.Max) spec.profile[i] = 3;
            }
            string gender = ((string)s["gender"] ?? "").ToLowerInvariant();
            bool? female = gender == "f" ? true : gender == "m" ? false : (bool?)null;
            female ??= SimlearnBackend.VoiceIsFemale(spec.voice) ?? StudentNames.IsFemale(spec.name);
            spec.female = female ?? UnityEngine.Random.value < 0.5f;
            // aspetto: il seme salvato da Unity; null (classe nata sul web) = casuale coerente col genere
            if (s["appearance"]?["vr"] is JObject vr && vr["seed"] != null && vr["seed"].Type == JTokenType.Integer)
                spec.appearanceSeed = (int)vr["seed"];
            if (s["legacy_traits"] is JObject lt)
            {
                int[] mine = { (int)spec.personality, (int)spec.intelligence, (int)spec.interest, (int)spec.happiness };
                int[] theirs = { (int?)lt["personality"] ?? 0, (int?)lt["intelligence"] ?? 0, (int?)lt["interest"] ?? 0, (int?)lt["happiness"] ?? 0 };
                if (string.Join(",", mine) != string.Join(",", theirs))
                    Debug.Log($"[studio] {spec.name}: tratti Unity {string.Join(",", mine)} ≠ legacy_traits del server {string.Join(",", theirs)}");
            }
            list.Add(spec);
        }
        return list;
    }

    // ---------------------------------------------------------------- sessione

    public static string SessionId { get; private set; }     // non null = questo client ha aperto la lezione
    public static bool Owner => SessionId != null;
    private static float startedAt;
    public static long ElapsedMs => Owner ? (long)((Time.realtimeSinceStartup - startedAt) * 1000f) : 0;

    // config: va nel database così com'è (serve per l'analisi). "mode" è obbligatorio: distingue la classe
    // interattiva dalla modalità di Marco. "client":"vr" sta fuori, accanto a "code".
    public static JObject BuildConfig(string subject, IList<StudentSpec> students, int slideCount, string lessonName, bool vr)
    {
        var arr = new JArray();
        foreach (StudentSpec s in students)
        {
            JObject features = JObject.Parse(JsonUtility.ToJson(s.profile));
            arr.Add(new JObject
            {
                ["id"] = s.studyId,
                ["name"] = s.name,
                ["gender"] = s.female ? "f" : "m",
                ["voice"] = s.voice,
                ["voiceRate"] = s.voiceRate > 0 ? s.voiceRate : 1.0,
                ["features"] = features,
                ["characteristics"] = features.DeepClone(),
                ["personality"] = (int)s.personality,
                ["intelligence"] = (int)s.intelligence,
                ["interest"] = (int)s.interest,
                ["happiness"] = (int)s.happiness,
                ["female"] = s.female,
            });
        }
        return new JObject
        {
            ["mode"] = "interactive_classroom",
            ["subject"] = subject,
            ["participation"] = IsStudy && Participation != null ? Participation.DeepClone() : JValue.CreateNull(),
            ["slide_count"] = slideCount >= 0 ? new JValue(slideCount) : JValue.CreateNull(),
            ["lesson_name"] = lessonName,
            ["students"] = arr,
            ["class_from"] = ClassSavedBy ?? "vr",
            ["headset"] = vr,
            ["app"] = "unity",
        };
    }

    public static IEnumerator OpenSession(JObject config, Action<bool, string> done)
    {
        SessionId = null;
        var body = new JObject { ["code"] = Code, ["client"] = "vr", ["config"] = config };
        using var req = SimlearnBackend.PostJson("/v2/session", body.ToString(Newtonsoft.Json.Formatting.None));
        req.timeout = 10;
        yield return req.SendWebRequest();
        string text = req.downloadHandler != null ? req.downloadHandler.text : "";
        if (req.responseCode != 200 && req.responseCode != 201)
        {
            if (req.responseCode == 403) Forget(); // codice revocato nel frattempo
            done(false, ErrorOf(text) ?? (string.IsNullOrEmpty(req.error) ? $"errore {req.responseCode}" : req.error));
            yield break;
        }
        string sid = null;
        try { sid = (string)JObject.Parse(text)["session_id"]; } catch { }
        if (string.IsNullOrEmpty(sid)) { done(false, "il server non ha dato un session_id"); yield break; }
        SessionId = sid;
        startedAt = Time.realtimeSinceStartup;
        StudyLog.StartLesson();
        Debug.Log($"[studio] sessione {sid} ({Kind}, {(Recorded ? "registrata" : "non registrata")})");
        done(true, null);
    }

    // Fine lezione (uscita dalla stanza): il codice resta valido per un'altra lezione, la sessione no
    public static void EndLesson()
    {
        SessionId = null;
    }

    // ---------------------------------------------------------------- codice revocato a lezione in corso

    public static event Action<string> Revoked;
    private static string revokedSid;   // una notifica sola per lezione

    // Da chiamare dopo una richiesta al server: 403 {"error":"Codice non più valido"} chiude la lezione
    public static bool CheckRevoked(UnityWebRequest req)
    {
        if (req == null || req.responseCode != 403) return false;
        string text = req.downloadHandler != null ? req.downloadHandler.text : "";
        string error = ErrorOf(text) ?? "";
        if (error.IndexOf("non più valido", StringComparison.OrdinalIgnoreCase) < 0 &&
            error.IndexOf("non piu' valido", StringComparison.OrdinalIgnoreCase) < 0) return false;
        string sid = SimlearnBackend.SessionId;
        bool inLesson = Owner || Photon.Pun.PhotonNetwork.InRoom;
        if (!inLesson || revokedSid == sid) return true;
        revokedSid = sid;
        Debug.LogWarning($"[studio] {error}: chiudo la lezione");
        Forget();
        Revoked?.Invoke(error);
        return true;
    }

    private static string ErrorOf(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return (string)JObject.Parse(json)["error"]; } catch { return null; }
    }

    // ---------------------------------------------------------------- pagine del PDF

    // Numero di pagine di un PDF letto in locale (la config va mandata prima di caricare il PDF sul server).
    // Prende il /Count della radice /Pages (il più alto), cercandolo anche dentro gli object stream compressi;
    // se non c'è, conta gli oggetti /Type /Page. -1 se non ci riesce.
    public static int CountPdfPages(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            string raw = Latin1(bytes, 0, bytes.Length);
            int count = PagesCount(raw), pages = PageObjects(raw);

            // object stream compressi (/Type /ObjStm /Filter /FlateDecode): scansione lineare di "stream"
            int idx = 0;
            while ((idx = raw.IndexOf("stream", idx, StringComparison.Ordinal)) >= 0)
            {
                if (idx >= 3 && raw[idx - 1] == 'd' && raw[idx - 2] == 'n' && raw[idx - 3] == 'e') { idx += 6; continue; }
                // dizionario dello stream: al massimo 512 caratteri prima, dall'ultimo " obj"
                // (LastIndexOf sulla stringa intera in Mono scorre tutto il file: 2 minuti su un PDF da 19 MB)
                int from = Math.Max(0, idx - 512);
                string head = raw.Substring(from, idx - from);
                int objAt = head.LastIndexOf(" obj", StringComparison.Ordinal);
                string dict = objAt >= 0 ? head.Substring(objAt) : head;
                int data = idx + 6;
                if (data < raw.Length && raw[data] == '\r') data++;
                if (data < raw.Length && raw[data] == '\n') data++;
                int stop = raw.IndexOf("endstream", data, StringComparison.Ordinal);
                if (stop < 0) break;
                if (dict.IndexOf("/ObjStm", StringComparison.Ordinal) >= 0 && dict.IndexOf("/FlateDecode", StringComparison.Ordinal) >= 0)
                {
                    string inner = Inflate(bytes, data, stop - data);
                    count = Math.Max(count, PagesCount(inner));
                    pages += PageObjects(inner);
                }
                idx = stop + 9;
            }
            int result = count > 0 ? count : pages;
            return result > 0 ? result : -1;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[studio] pagine del PDF non contate: {e.Message}");
            return -1;
        }
    }

    private static readonly Regex PageRx = new Regex(@"/Type\s*/Page(?![A-Za-z])", RegexOptions.Compiled);
    private static readonly Regex PagesRx = new Regex(@"/Type\s*/Pages(?![A-Za-z])", RegexOptions.Compiled);
    private static readonly Regex CountRx = new Regex(@"/Count\s+(\d+)", RegexOptions.Compiled);

    private static int PageObjects(string s) => string.IsNullOrEmpty(s) ? 0 : PageRx.Matches(s).Count;

    // /Count della radice dell'albero delle pagine: il dizionario /Type /Pages senza /Parent
    // (se non si trova, il /Count più alto tra i nodi /Pages)
    private static int PagesCount(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int root = 0, best = 0;
        foreach (Match m in PagesRx.Matches(s))
        {
            string dict = EnclosingDict(s, m.Index);
            if (dict == null) continue;
            Match c = CountRx.Match(dict);
            if (!c.Success || !int.TryParse(c.Groups[1].Value, out int n)) continue;
            best = Math.Max(best, n);
            if (dict.IndexOf("/Parent", StringComparison.Ordinal) < 0) root = Math.Max(root, n);
        }
        return root > 0 ? root : best;
    }

    // Il dizionario << ... >> che contiene la posizione "at" (tiene conto dei dizionari annidati)
    private static string EnclosingDict(string s, int at)
    {
        int depth = 0, start = -1;
        for (int i = at - 1, stop = Math.Max(1, at - 4096); i >= stop; i--)
        {
            if (s[i] == '>' && s[i - 1] == '>') { depth++; i--; }
            else if (s[i] == '<' && s[i - 1] == '<')
            {
                if (depth == 0) { start = i - 1; break; }
                depth--; i--;
            }
        }
        if (start < 0) return null;
        depth = 0;
        for (int j = start, stop = Math.Min(s.Length - 1, start + 65536); j < stop; j++)
        {
            if (s[j] == '<' && s[j + 1] == '<') { depth++; j++; }
            else if (s[j] == '>' && s[j + 1] == '>')
            {
                depth--; j++;
                if (depth == 0) return s.Substring(start, j - start + 1);
            }
        }
        return null;
    }

    // un char per byte (le parole chiave del PDF sono ASCII; Encoding ISO-8859-1 non c'è su tutte le piattaforme)
    private static string Latin1(byte[] b, int offset, int length)
    {
        var chars = new char[length];
        for (int i = 0; i < length; i++) chars[i] = (char)b[offset + i];
        return new string(chars);
    }

    private static string Inflate(byte[] data, int offset, int length)
    {
        try
        {
            // zlib: 2 byte di intestazione, poi deflate
            using var input = new MemoryStream(data, offset + 2, Math.Max(0, length - 2));
            using var z = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            byte[] outBytes = output.ToArray();
            return Latin1(outBytes, 0, outBytes.Length);
        }
        catch { return null; }
    }
}
