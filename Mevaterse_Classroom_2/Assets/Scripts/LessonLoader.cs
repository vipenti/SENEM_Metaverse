using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;

// Al leggio (zona "AudioBoost"), il presentatore preme E per caricare il PDF della lezione.
// Il backend condiviso (simlearn, POST /v2/classroom/lesson) lo converte in pagine (lavagna) e ne salva il testo
// come slide della sessione (contesto degli studenti, lo stesso usato dalla versione web).
// Aggiunto a runtime al player locale da SpeakerBoost.
public class LessonLoader : MonoBehaviour
{
    public const KeyCode LoadKey = KeyCode.E;

    private SpeakerBoost speakerBoost;
    private TextChat textChat;
    private BoardController board;
    private bool busy;

    public bool IsBusy => busy || (board != null && board.IsLoadingLesson);

    private void Start()
    {
        speakerBoost = GetComponent<SpeakerBoost>();
        GameObject chat = GameObject.Find("TextChat");
        if (chat != null) textChat = chat.GetComponent<TextChat>();
        board = FindAnyObjectByType<BoardController>();
    }

    private void Update()
    {
        if (speakerBoost == null || !speakerBoost.near || IsBusy) return;
        if (PhotonNetwork.LocalPlayer.UserId != Presenter.Instance.presenterID) return;
        if (textChat != null && textChat.isSelected) return;

        if (Input.GetKeyUp(LoadKey))
        {
            string path = PickPdf();
            if (!string.IsNullOrEmpty(path))
                StartCoroutine(UploadLesson(path));
        }
    }

    private IEnumerator UploadLesson(string path)
    {
        busy = true;
        byte[] pdf;
        try
        {
            pdf = File.ReadAllBytes(path);
        }
        catch (Exception e)
        {
            Logger.Instance.LogError($"PDF non leggibile: {e.Message}");
            busy = false;
            yield break;
        }

        string fileName = Path.GetFileName(path);
        Logger.Instance.LogInfo($"Carico \"{fileName}\" ({pdf.Length / 1024} KB)...");

        string sid = SimlearnBackend.SessionId;
        using (var req = new UnityWebRequest($"{SimlearnBackend.Url}/v2/classroom/lesson?session_id={sid}", "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(pdf);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/pdf");
            req.SetRequestHeader("X-Filename", Uri.EscapeDataString(fileName)); // header solo ASCII
            req.timeout = 300;
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = req.downloadHandler != null ? req.downloadHandler.text : "";
                Logger.Instance.LogError($"Caricamento fallito: {req.error} {detail}");
                busy = false;
                yield break;
            }

            var lesson = JsonUtility.FromJson<BoardController.LessonInfo>(req.downloadHandler.text);
            if (board != null)
            {
                yield return board.LoadLesson(lesson);
                board.AnnounceLesson(); // gli altri client scaricano le stesse pagine
            }
            int empty = 0;
            foreach (var t in lesson.pages) if (string.IsNullOrWhiteSpace(t)) empty++;
            if (empty > 0)
                Logger.Instance.LogWarning($"{empty} pagine senza testo (immagini/scansioni): gli studenti non ne conoscono il contenuto.");
        }
        busy = false;
    }

    // ------------------------------------------------ file picker

    private static string PickPdf()
    {
#if UNITY_EDITOR
        return UnityEditor.EditorUtility.OpenFilePanel("Scegli il PDF della lezione", "", "pdf");
#elif UNITY_STANDALONE_WIN
        var ofn = new OpenFileName();
        ofn.structSize = Marshal.SizeOf(ofn);
        ofn.filter = "PDF (*.pdf)\0*.pdf\0\0";
        ofn.file = new string('\0', 1024);
        ofn.maxFile = ofn.file.Length;
        ofn.fileTitle = new string('\0', 256);
        ofn.maxFileTitle = ofn.fileTitle.Length;
        ofn.title = "Scegli il PDF della lezione";
        ofn.defExt = "pdf";
        ofn.flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008; // EXPLORER|FILEMUSTEXIST|PATHMUSTEXIST|NOCHANGEDIR
        if (!GetOpenFileName(ofn)) return null;
        int end = ofn.file.IndexOf('\0');
        return end >= 0 ? ofn.file.Substring(0, end) : ofn.file;
#else
        Logger.Instance.LogWarning("Caricamento PDF disponibile solo su Windows.");
        return null;
#endif
    }

#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private class OpenFileName
    {
        public int structSize;
        public IntPtr dlgOwner = IntPtr.Zero;
        public IntPtr instance = IntPtr.Zero;
        public string filter;
        public string customFilter;
        public int maxCustFilter;
        public int filterIndex;
        public string file;
        public int maxFile;
        public string fileTitle;
        public int maxFileTitle;
        public string initialDir;
        public string title;
        public int flags;
        public short fileOffset;
        public short fileExtension;
        public string defExt;
        public IntPtr custData = IntPtr.Zero;
        public IntPtr hook = IntPtr.Zero;
        public string templateName;
        public IntPtr reservedPtr = IntPtr.Zero;
        public int reservedInt;
        public int flagsEx;
    }

    [DllImport("Comdlg32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetOpenFileName([In, Out] OpenFileName ofn);
#endif
}
