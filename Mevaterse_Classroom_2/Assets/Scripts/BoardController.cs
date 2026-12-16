using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.Networking;
using System.Collections;

public class BoardController : MonoBehaviourPunCallbacks, IPunObservable
{
    private List<Material> slides = new List<Material>();
    private Object[] textures;
    private string imagesPath;
    private int current = 0;
    private Coroutine slidePostCoroutine;

    // Pagine del PDF caricato dal leggio (sostituiscono le slide di Resources/Images).
    // Backend condiviso simlearn: immagini da /v2/classroom/lesson, testo della slide corrente a /v2/slide.
    private readonly List<Texture2D> lessonTextures = new List<Texture2D>();
    private string[] lessonPages; // testo di ogni pagina (null = slide di default, senza testo)
    public bool IsLoadingLesson { get; private set; }

    void Start()
    {
        //imagesPath = Application.persistentDataPath + "/slides";
        imagesPath = "Images";
        textures = Resources.LoadAll(imagesPath, typeof(Texture2D));

        Logger.Instance.LogInfo("Found " + textures.Length + " slides");
        foreach (Object tex in textures)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.mainTexture = (Texture2D)tex;
            slides.Add(mat);
        }        

        /*if(Directory.Exists(imagesPath))
        {
            string[] slidesFound = Directory.GetFiles(imagesPath);
            if (slidesFound.Length > 0)
            {
                foreach (string slidePath in slidesFound)
                {
                    string fileName = slidePath.Substring(slidePath.LastIndexOf('\\') + 1);
                    string filePath = imagesPath + "/" + fileName;
                    Debug.Log(filePath);
                    
                    if(File.Exists(filePath) && !filePath.Contains(".meta"))
                    {
                        byte[] imageData = File.ReadAllBytes(filePath);
                        Texture2D tex = new Texture2D(1, 1);
                        tex.LoadImage(imageData);
                        Material material = new Material(Shader.Find("Standard"));
                        material.mainTexture = tex;
                        slides.Add(material);
                    }
                }
                Logger.Instance.LogInfo("Loaded " + slides.Count + " slides");
            }
            else
                Logger.Instance.LogError("No slides found in " + imagesPath);
        }*/

        defaultSlides.AddRange(slides);
        GetComponent<Renderer>().material = slides[0];

        // Se sul server c'e' gia' una lezione caricata, la ripristina (altrimenti lo fa OnJoinedRoom)
        if (PhotonNetwork.InRoom) StartCoroutine(RestoreActiveLesson());
    }

    // Slide di Resources/Images, per le lezioni senza PDF
    private readonly List<Material> defaultSlides = new List<Material>();

    // Entrando in aula (creata o raggiunta) la lavagna mostra le slide che la home ha caricato per questo argomento
    public override void OnJoinedRoom()
    {
        StartCoroutine(RestoreActiveLesson());
    }

    private IEnumerator RestoreActiveLesson()
    {
        while (!PhotonNetwork.InRoom) yield return null;
        using var req = UnityWebRequest.Get($"{SimlearnBackend.Url}/v2/classroom/lesson/{SimlearnBackend.SessionId}");
        req.timeout = 5;
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
        {
            // nessuna lezione per questo argomento: via le slide di una lezione precedente. Server spento: si lascia com'è.
            if (req.responseCode == 404) ShowDefaultSlides();
            yield break;
        }

        LessonInfo lesson = JsonUtility.FromJson<LessonInfo>(req.downloadHandler.text);
        if (lesson == null || lesson.page_count <= 0) { ShowDefaultSlides(); yield break; }

        Logger.Instance.LogInfo($"Ripristino lezione \"{lesson.name}\" ({lesson.page_count} pagine)");
        yield return LoadLesson(lesson, false);
    }

    private void ShowDefaultSlides()
    {
        if (lessonTextures.Count == 0 || IsLoadingLesson) return;
        foreach (var t in lessonTextures) Destroy(t);
        lessonTextures.Clear();
        lessonPages = null;
        slides.Clear();
        slides.AddRange(defaultSlides);
        current = 0;
        GetComponent<Renderer>().material = slides[0];
    }

    // Il presenter ha caricato un PDF: gli altri client scaricano le stesse pagine dal backend
    public void AnnounceLesson()
    {
        photonView.RPC(nameof(LessonUploadedRpc), RpcTarget.Others);
    }

    [PunRPC]
    private void LessonUploadedRpc()
    {
        StartCoroutine(RestoreActiveLesson());
    }

    // Scarica le pagine renderizzate dal backend e le mette sulla lavagna, partendo dalla prima
    public IEnumerator LoadLesson(LessonInfo lesson, bool isNewUpload = true)
    {
        IsLoadingLesson = true;
        string sid = SimlearnBackend.SessionId;
        var newTextures = new List<Texture2D>();
        for (int i = 0; i < lesson.page_count; i++)
        {
            using var req = UnityWebRequestTexture.GetTexture($"{SimlearnBackend.Url}/v2/classroom/lesson/{sid}/page/{i}.png");
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Logger.Instance.LogError($"Pagina {i + 1} non scaricata: {req.error}");
                foreach (var t in newTextures) Destroy(t);
                IsLoadingLesson = false;
                yield break;
            }
            Texture2D tex = DownloadHandlerTexture.GetContent(req);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 4;
            newTextures.Add(tex);
            if ((i + 1) % 5 == 0 || i == lesson.page_count - 1)
                Logger.Instance.LogInfo($"Pagine sulla lavagna: {i + 1}/{lesson.page_count}");
        }

        // sostituisce le slide (e libera la lezione precedente)
        foreach (var t in lessonTextures) Destroy(t);
        lessonTextures.Clear();
        lessonTextures.AddRange(newTextures);

        slides.Clear();
        foreach (var tex in newTextures)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.mainTexture = tex;
            slides.Add(mat);
        }

        lessonPages = lesson.pages;
        if (isNewUpload) current = 0; // il backend riparte dalla slide 0; al ripristino resta quella sincronizzata
        current = Mathf.Clamp(current, 0, slides.Count - 1);
        GetComponent<Renderer>().material = slides[current];
        if (PhotonNetwork.LocalPlayer.UserId == Presenter.Instance.presenterID && !isNewUpload)
        {
            if (slidePostCoroutine != null) StopCoroutine(slidePostCoroutine);
            slidePostCoroutine = StartCoroutine(PostCurrentSlide(current));
        }

        IsLoadingLesson = false;
        Logger.Instance.LogInfo($"Lezione \"{lesson.name}\" sulla lavagna ({lesson.page_count} pagine). Usa le frecce per scorrere.");
        if (lesson.status == "processing")
        {
            if (watchCoroutine != null) StopCoroutine(watchCoroutine);
            watchCoroutine = StartCoroutine(WatchLooking(SimlearnBackend.SessionId, lesson.upload_id));
        }
        LogManager.Instance.LogInfo($"Lesson PDF loaded: {lesson.name} ({lesson.page_count} pages)");
    }

    // Il backend mostra ogni pagina al modello vision (grafici, schemi, immagini): quando ha finito,
    // i testi delle slide includono quello che si vede e vanno usati per i prossimi POST /v2/slide.
    private Coroutine watchCoroutine;

    private IEnumerator WatchLooking(string sid, string uploadId)
    {
        if (PhotonNetwork.LocalPlayer.UserId == Presenter.Instance.presenterID)
            Logger.Instance.LogInfo("Gli studenti stanno guardando le slide...");
        for (int i = 0; i < 400; i++) // max ~20 minuti
        {
            yield return new WaitForSeconds(3f);
            using var req = UnityWebRequest.Get($"{SimlearnBackend.Url}/v2/classroom/lesson/{sid}");
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) yield break;
            var info = JsonUtility.FromJson<LessonInfo>(req.downloadHandler.text);
            if (info == null || info.upload_id != uploadId) yield break; // nel frattempo e' stata caricata un'altra lezione
            if (info.status != "ready") continue;

            lessonPages = info.pages;
            if (PhotonNetwork.LocalPlayer.UserId == Presenter.Instance.presenterID)
            {
                Logger.Instance.LogInfo($"Gli studenti hanno guardato le slide ({info.described}/{info.page_count} pagine).");
                if (slidePostCoroutine != null) StopCoroutine(slidePostCoroutine);
                slidePostCoroutine = StartCoroutine(PostCurrentSlide(current));
            }
            yield break;
        }
    }

    [System.Serializable]
    public class LessonInfo
    {
        public string upload_id;
        public string name;
        public int page_count;
        public string[] pages;
        public string status; // "processing" (il modello sta guardando le pagine) o "ready"
        public int described;
    }
    void Update()
    {
        if (PhotonNetwork.LocalPlayer.UserId != Presenter.Instance.presenterID) return;

        if((Input.GetKeyUp(KeyCode.RightArrow) && !KeyboardFocus.IsTyping) || VRInput.NextSlide)
        {
            photonView.RPC("ChangeSlideRpc", RpcTarget.All, +1);
        }

        if ((Input.GetKeyUp(KeyCode.LeftArrow) && !KeyboardFocus.IsTyping) || VRInput.PrevSlide)
        {
            photonView.RPC("ChangeSlideRpc", RpcTarget.All, -1);
        }
    }

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        photonView.RPC("ChangeSlideRpc", RpcTarget.All, 0);
    }

    public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
    {
        if (stream.IsWriting)
        {
            stream.SendNext(current);
        }
        else
        {
            current = (int)stream.ReceiveNext();
            if (current >= 0 && current < slides.Count)
                GetComponent<Renderer>().material = slides[current];
        }
    }


    /*private int ChangeCurrent(int value)
    {
        current += value;

        if (current >= slides.Count)
        {
            current = 0;
        }

        if (current < 0)
        {
            current = slides.Count - 1;
        }

        return current;

    }

    [PunRPC]
    public void ChangeSlideRpc(byte[] imageData)
    {
        Debug.Log("Here!!");
        Texture2D tex = new Texture2D(1, 1);
        tex.LoadImage(imageData);
        Debug.Log("Now here!!");
        GetComponent<Renderer>().material.mainTexture = tex;
    }*/

    [PunRPC]
    public void ChangeSlideRpc(int value)
    {
        int old = current;

        current += value;

        if (current >= slides.Count) current = 0;
        if (current < 0) current = slides.Count - 1;

        GetComponent<Renderer>().material = slides[current];

        // ✅ Solo il presenter aggiorna il backend, e solo se la slide è cambiata davvero
        if (PhotonNetwork.LocalPlayer.UserId == Presenter.Instance.presenterID && current != old)
        {
            StudyLog.SlideChange(old, current);
            // evita spam: se arriva un altro cambio subito, cancella la coroutine precedente
            if (slidePostCoroutine != null) StopCoroutine(slidePostCoroutine);
            slidePostCoroutine = StartCoroutine(PostCurrentSlide(current));
        }
    }

    // Slide corrente al backend (stessa API della versione web): POST /v2/slide {session_id, index, text}
    private IEnumerator PostCurrentSlide(int slideIndex)
    {
        if (lessonPages == null || slideIndex < 0 || slideIndex >= lessonPages.Length) yield break; // slide di default: niente testo

        string json = JsonUtility.ToJson(new SlideRequest { session_id = SimlearnBackend.SessionId, index = slideIndex, text = lessonPages[slideIndex] ?? "" });
        using var req = SimlearnBackend.PostJson("/v2/slide", json);
        yield return req.SendWebRequest();
        if (StudySession.CheckRevoked(req)) yield break;
        if (req.responseCode == 403 && req.downloadHandler.text.Contains("unknown session"))
            Logger.Instance.LogError("Il server non riconosce questa lezione (serve il codice docente, o la sessione è scaduta dopo 12 ore): gli studenti non vedono le slide.");
        else if (req.result != UnityWebRequest.Result.Success)
            Debug.LogWarning($"/v2/slide: {req.error} {req.downloadHandler.text}");
    }

    [System.Serializable]
    private class SlideRequest { public string session_id; public int index; public string text; }

}
