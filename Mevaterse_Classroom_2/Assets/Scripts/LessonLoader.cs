using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;

// Al leggio (zona "AudioBoost"), il presentatore preme E per caricare il PDF della lezione.
// Il server lo converte in pagine (lavagna) e ne estrae il testo (contesto degli studenti).
// Aggiunto a runtime al player locale da SpeakerBoost.
public class LessonLoader : MonoBehaviour
{
    public const KeyCode LoadKey = KeyCode.E;
    private const string ServerUrl = "http://127.0.0.1:5000";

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

        using (var req = new UnityWebRequest(ServerUrl + "/lesson/upload", "POST"))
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

            var status = JsonUtility.FromJson<BoardController.LessonStatus>(req.downloadHandler.text);
            if (board != null)
                yield return board.LoadLessonFromServer(status.lesson_id, status.page_count, status.name);
            Logger.Instance.LogInfo("Gli studenti stanno leggendo il materiale (riassunti in preparazione)...");
            StartCoroutine(WatchProcessing(status.lesson_id));
        }
        busy = false;
    }

    // Avvisa quando il server ha finito i riassunti delle pagine
    private IEnumerator WatchProcessing(string lessonId)
    {
        for (int i = 0; i < 600; i++) // max ~20 minuti
        {
            yield return new WaitForSeconds(2f);
            using var req = UnityWebRequest.Get($"{ServerUrl}/lesson/{lessonId}/status");
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) yield break;
            var s = JsonUtility.FromJson<BoardController.LessonStatus>(req.downloadHandler.text);
            if (s.status == "ready")
            {
                Logger.Instance.LogInfo($"Materiale della lezione pronto ({s.page_count} pagine).");
                yield break;
            }
            if (s.status == "error")
            {
                Logger.Instance.LogWarning("Riassunti non completati: gli studenti useranno il testo grezzo delle pagine.");
                yield break;
            }
        }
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
