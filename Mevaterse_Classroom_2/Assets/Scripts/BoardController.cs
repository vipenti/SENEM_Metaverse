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
    [SerializeField] private string backendSlideUrl = "http://127.0.0.1:5000/slide";
    [SerializeField] private string backendBaseUrl = "http://127.0.0.1:5000";
    private Coroutine slidePostCoroutine;

    // Pagine del PDF caricato dal leggio (sostituiscono le slide di Resources/Images)
    private readonly List<Texture2D> lessonTextures = new List<Texture2D>();
    public string LessonId { get; private set; }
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

        GetComponent<Renderer>().material = slides[0];

        // Se sul server c'e' gia' una lezione caricata, la ripristina
        StartCoroutine(RestoreActiveLesson());
    }

    private IEnumerator RestoreActiveLesson()
    {
        using var req = UnityWebRequest.Get(backendBaseUrl + "/lesson/active");
        req.timeout = 5;
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success) yield break; // server spento: restano le slide di default

        LessonStatus status = JsonUtility.FromJson<LessonStatus>(req.downloadHandler.text);
        if (status == null || string.IsNullOrEmpty(status.lesson_id) || status.page_count <= 0) yield break;

        Logger.Instance.LogInfo($"Ripristino lezione \"{status.name}\" ({status.page_count} pagine)");
        yield return LoadLessonFromServer(status.lesson_id, status.page_count, status.name);
    }

    // Scarica le pagine renderizzate dal server e le mette sulla lavagna, partendo dalla prima
    public IEnumerator LoadLessonFromServer(string lessonId, int pageCount, string lessonName)
    {
        IsLoadingLesson = true;
        var newTextures = new List<Texture2D>();
        for (int i = 0; i < pageCount; i++)
        {
            using var req = UnityWebRequestTexture.GetTexture($"{backendBaseUrl}/lesson/{lessonId}/page/{i}.png");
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
            if ((i + 1) % 5 == 0 || i == pageCount - 1)
                Logger.Instance.LogInfo($"Pagine sulla lavagna: {i + 1}/{pageCount}");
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

        LessonId = lessonId;
        current = 0;
        GetComponent<Renderer>().material = slides[0];
        if (slidePostCoroutine != null) StopCoroutine(slidePostCoroutine);
        slidePostCoroutine = StartCoroutine(PostCurrentSlide(0));

        IsLoadingLesson = false;
        Logger.Instance.LogInfo($"Lezione \"{lessonName}\" sulla lavagna ({pageCount} pagine). Usa le frecce per scorrere.");
        LogManager.Instance.LogInfo($"Lesson PDF loaded: {lessonName} ({pageCount} pages)");
    }

    [System.Serializable]
    public class LessonStatus
    {
        public string lesson_id;
        public string name;
        public int page_count;
        public string status;
        public int summaries_ready;
        public string error;
    }
    void Update()
    {
        if (PhotonNetwork.LocalPlayer.UserId != Presenter.Instance.presenterID) return;

        if(Input.GetKeyUp(KeyCode.RightArrow) || VRInput.NextSlide)
        {
            photonView.RPC("ChangeSlideRpc", RpcTarget.All, +1);
        }

        if (Input.GetKeyUp(KeyCode.LeftArrow) || VRInput.PrevSlide)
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
            // evita spam: se arriva un altro cambio subito, cancella la coroutine precedente
            if (slidePostCoroutine != null) StopCoroutine(slidePostCoroutine);
            slidePostCoroutine = StartCoroutine(PostCurrentSlide(current));
        }
    }

    private IEnumerator PostCurrentSlide(int slideIndex)
    {
        string json = "{\"current_slide\":" + slideIndex + "}";

        using var req = new UnityWebRequest(backendSlideUrl, "POST");
        byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);

        req.uploadHandler = new UploadHandlerRaw(bodyRaw);
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");

        yield return req.SendWebRequest();

        // debug opzionale
        // Debug.Log("POST /slide -> " + req.result + " " + req.downloadHandler.text);
    }

}
