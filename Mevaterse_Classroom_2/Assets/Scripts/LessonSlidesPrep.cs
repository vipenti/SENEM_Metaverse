using System;
using System.Collections;
using System.IO;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;

// Slide della lezione scelte nella home, prima di entrare in aula.
// Il PDF va al backend (POST /v2/classroom/lesson) nella sessione della stanza che verrà creata: la sessione
// dipende dall'argomento ("unity-<argomento>"), quindi il caricamento parte appena ci sono sia il PDF sia
// l'argomento, e si ripete se l'argomento cambia. Quando la stanza nasce, BoardController ritrova la lezione
// sul server (GET /v2/classroom/lesson/<sid>) e la mette sulla lavagna; gli altri client fanno lo stesso.
// Se per quell'argomento il server ha già delle slide (lezione precedente), le mostra senza ricaricarle.
// Con il login a codice (StudySession) ogni lezione ha un session_id nuovo dato dal server: il PDF scelto resta
// in locale (State.Chosen) e si carica su "Crea lezione", dopo POST /v2/session (UploadForSession).
public class LessonSlidesPrep : MonoBehaviour
{
    public enum State { None, NeedsTopic, Checking, Uploading, Ready, Error, Chosen }

    public State Current { get; private set; } = State.None;
    public string PdfPath { get; private set; }
    public string FileName => !string.IsNullOrEmpty(PdfPath) ? Path.GetFileName(PdfPath) : info?.name;
    public int PageCount => info != null ? info.page_count : 0;
    public bool Processing => info != null && info.status == "processing";   // il modello sta ancora guardando le pagine
    public bool FromServer { get; private set; }  // slide già presenti sul server per questo argomento
    public string Error { get; private set; }
    public Texture2D Thumbnail { get; private set; }
    public bool Busy => Current == State.Checking || Current == State.Uploading;
    public int LocalPageCount { get; private set; } = -1;   // pagine contate in locale (-1 = non si sa)

    public event Action Changed;

    private BoardController.LessonInfo info;
    private string sid;            // sessione a cui si riferisce lo stato attuale
    private int op;                // ogni operazione nuova rende vecchie le precedenti
    private Coroutine watch;

    // Scegli il PDF (finestra del sistema) e caricalo per l'argomento indicato
    public void ChoosePdf(string topic)
    {
        string path = LessonLoader.PickPdf();
        if (!string.IsNullOrEmpty(path)) UsePdf(path, topic);
    }

    // Il PDF scelto (dalla finestra del sistema, o da uno script di prova)
    public void UsePdf(string path, string topic)
    {
        PdfPath = path;
        sid = null; // da caricare di nuovo, anche se l'argomento è lo stesso
        LocalPageCount = StudySession.CountPdfPages(path);
        if (StudySession.Enabled)
        {
            op++;
            info = null;
            FromServer = false;
            Error = null;
            SetThumbnail(null);
            SetState(State.Chosen);
            return;
        }
        SyncWithTopic(topic);
    }

    // L'argomento è cambiato (o è stato confermato): carica o controlla le slide della sua sessione
    public void SyncWithTopic(string topic)
    {
        if (StudySession.Enabled) return; // niente sessione per argomento: si carica dopo /v2/session
        topic = (topic ?? "").Trim();
        if (topic.Length == 0)
        {
            op++;
            sid = null;
            SetState(PdfPath != null ? State.NeedsTopic : State.None);
            return;
        }
        string target = SimlearnBackend.SessionIdFor(topic);
        if (target == sid && (Current == State.Ready || Busy)) return; // già fatto o in corso
        sid = target;
        StartCoroutine(PdfPath != null ? Upload(target, ++op) : Check(target, ++op));
    }

    // Per "Crea lezione": aspetta che il caricamento per questo argomento sia finito
    public IEnumerator EnsureReady(string topic)
    {
        SyncWithTopic(topic);
        while (Busy) yield return null;
    }

    // Login a codice, uscita dalla lezione: il PDF resta scelto ma la prossima lezione avrà un'altra sessione
    public void ResetForNextLesson()
    {
        if (!StudySession.Enabled || PdfPath == null) return;
        op++;
        info = null;
        SetThumbnail(null);
        SetState(State.Chosen);
    }

    // Login a codice: carica il PDF scelto nella sessione appena aperta (niente PDF = slide predefinite)
    public IEnumerator UploadForSession(string sessionId)
    {
        if (string.IsNullOrEmpty(PdfPath) || string.IsNullOrEmpty(sessionId)) yield break;
        sid = sessionId;
        yield return Upload(sessionId, ++op);
    }

    private IEnumerator Upload(string target, int myOp)
    {
        byte[] pdf;
        try { pdf = File.ReadAllBytes(PdfPath); }
        catch (Exception e)
        {
            Fail($"PDF non leggibile: {e.Message}");
            yield break;
        }

        FromServer = false;
        SetState(State.Uploading);
        string fileName = Path.GetFileName(PdfPath);
        using (var req = new UnityWebRequest($"{SimlearnBackend.Url}/v2/classroom/lesson?session_id={target}", "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(pdf);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/pdf");
            req.SetRequestHeader("X-Filename", Uri.EscapeDataString(fileName)); // header solo ASCII
            req.timeout = 300;
            yield return req.SendWebRequest();
            if (myOp != op) yield break;
            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = req.downloadHandler != null ? req.downloadHandler.text : "";
                Fail(string.IsNullOrEmpty(detail) ? req.error : $"{req.error} {detail}");
                yield break;
            }
            info = JsonUtility.FromJson<BoardController.LessonInfo>(req.downloadHandler.text);
        }
        if (info == null || info.page_count <= 0)
        {
            Fail("il server non ha trovato pagine nel PDF");
            yield break;
        }
        Debug.Log($"[slide] \"{fileName}\" caricato nella sessione {target}: {info.page_count} pagine");
        yield return Finish(target, myOp);
    }

    private IEnumerator Check(string target, int myOp)
    {
        SetState(State.Checking);
        using (var req = UnityWebRequest.Get($"{SimlearnBackend.Url}/v2/classroom/lesson/{target}"))
        {
            req.timeout = 5;
            yield return req.SendWebRequest();
            if (myOp != op) yield break;
            info = req.result == UnityWebRequest.Result.Success
                ? JsonUtility.FromJson<BoardController.LessonInfo>(req.downloadHandler.text)
                : null;
        }
        if (info == null || info.page_count <= 0)
        {
            info = null;
            SetThumbnail(null);
            SetState(State.None);   // nessuna slide: in aula restano quelle predefinite
            yield break;
        }
        FromServer = true;
        yield return Finish(target, myOp);
    }

    // Miniatura della prima pagina, poi (se serve) aspetta che il modello abbia guardato le slide
    private IEnumerator Finish(string target, int myOp)
    {
        using (var req = UnityWebRequestTexture.GetTexture($"{SimlearnBackend.Url}/v2/classroom/lesson/{target}/page/0.png"))
        {
            req.timeout = 20;
            yield return req.SendWebRequest();
            if (myOp != op) yield break;
            SetThumbnail(req.result == UnityWebRequest.Result.Success ? DownloadHandlerTexture.GetContent(req) : null);
        }
        Error = null;
        SetState(State.Ready);
        if (watch != null) StopCoroutine(watch);
        if (Processing) watch = StartCoroutine(WatchLooking(target, myOp));
    }

    private IEnumerator WatchLooking(string target, int myOp)
    {
        for (int i = 0; i < 200 && myOp == op && !PhotonNetwork.InRoom; i++)
        {
            yield return new WaitForSeconds(3f);
            using var req = UnityWebRequest.Get($"{SimlearnBackend.Url}/v2/classroom/lesson/{target}");
            req.timeout = 5;
            yield return req.SendWebRequest();
            if (myOp != op || req.result != UnityWebRequest.Result.Success) yield break;
            var now = JsonUtility.FromJson<BoardController.LessonInfo>(req.downloadHandler.text);
            if (now == null || info == null || now.upload_id != info.upload_id) yield break;
            info = now;
            if (!Processing) { Changed?.Invoke(); yield break; }
        }
    }

    private void Fail(string message)
    {
        Error = message;
        Debug.LogWarning($"[slide] caricamento fallito: {message}");
        SetState(State.Error);
    }

    private void SetState(State s)
    {
        Current = s;
        Changed?.Invoke();
    }

    private void SetThumbnail(Texture2D tex)
    {
        if (Thumbnail != null) Destroy(Thumbnail);
        Thumbnail = tex;
    }

    void OnDestroy()
    {
        if (Thumbnail != null) Destroy(Thumbnail);
    }
}
