using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

// Coda delle domande + turno di parola.
// Quando uno studente parla (Spazio) prende la parola: quello che il professore dice dopo
// (a voce o con T) va solo a lui, che puo' ribattere o chiudere lo scambio.
// Q chiude lo scambio a mano; dopo floorTimeout secondi di silenzio si chiude da solo.
public class StudentHandler : MonoBehaviourPunCallbacks
{
    private Queue<SmartStudentController> studentsQueue;
    private GameObject[] students; // Array di tutti gli studenti nella stanza

    public const KeyCode CloseFloorKey = KeyCode.Q;
    private const float floorTimeout = 120f;

    public SmartStudentController FloorHolder { get; private set; }
    private float lastFloorActivity;
    private bool waitingForReply;

    private QuestionDispatcher questionDispatcher;
    private TextChat textChat;
    private GameObject floorPanel;
    private TextMeshProUGUI floorLabel;

    void Start()
    {
        studentsQueue = new Queue<SmartStudentController>();
        GameObject qd = GameObject.Find("QuestionDispatcher");
        if (qd != null) questionDispatcher = qd.GetComponent<QuestionDispatcher>();
        GameObject chat = GameObject.Find("TextChat");
        if (chat != null) textChat = chat.GetComponent<TextChat>();
        CreateFloorIndicator();
    }

    void Update()
    {
        bool isPresenter = Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId;
        bool chatOpen = textChat != null && textChat.isSelected;

        if ((Input.GetKeyDown(KeyCode.Space) || VRInput.NextQuestion) && isPresenter)
        {
            PlayQuestion();
        }

        if (FloorHolder != null)
        {
            if ((Input.GetKeyUp(CloseFloorKey) || VRInput.CloseFloor) && isPresenter && !chatOpen)
                ReleaseFloor($"Scambio con {FloorHolder.DisplayName} chiuso.");
            else if (!FloorHolder.IsSpeaking && !waitingForReply && Time.time - lastFloorActivity > floorTimeout)
                ReleaseFloor($"Scambio con {FloorHolder.DisplayName} chiuso (nessuna risposta).");
        }
    }

    public override void OnCreatedRoom()
    {
        base.OnCreatedRoom();
        StartCoroutine(GetStudents());
        // nuova lezione: trascritto e riassunto ripartono da zero
        if (questionDispatcher != null) questionDispatcher.ResetClassroom();
    }

    private IEnumerator GetStudents(int waitTime = 1)
    {
        yield return new WaitForSeconds(waitTime);
        students = GameObject.FindGameObjectsWithTag("SmartStudent");
        Debug.Log($"Created {students.Length} students");
    }

    // Aggiunge l'audio alla coda dello studente specifico
    public void AddAudioToQueue(AudioClip audioClip, SmartStudentController studentController)
    {
        studentController.EnqueueAudioResponse(audioClip);
        if (!studentsQueue.Contains(studentController))
        {
            studentsQueue.Enqueue(studentController);
        }
    }

    public void AddTextToQueue(string text, SmartStudentController studentController)
    {
        studentController.EnqueueTextResponse(text);
        Debug.Log("Aggiunto testo alla coda");
    }

    // Riproduce la domanda (audio) del primo studente nella coda: prende la parola
    private void PlayQuestion()
    {
        if (studentsQueue.Count <= 0)
        {
            Debug.Log("Nessuna domanda in coda.");
            return;
        }

        SmartStudentController studentController = studentsQueue.Dequeue();
        SetFloor(studentController);
        studentController.TriggerPlayNextAudio(true);
    }

    // ---------------- turno di parola ----------------

    // Il professore ha parlato (gia' trascritto): allo studente che ha la parola, o a tutta la classe
    public void RouteProfessorSpeech(string text)
    {
        if (FloorHolder != null)
        {
            lastFloorActivity = Time.time;
            waitingForReply = true;
            UpdateFloorLabel($"<b>{FloorHolder.DisplayName}</b> sta pensando alla risposta...");
            FloorHolder.ReplyToProfessor(text);
            return;
        }

        foreach (var student in FindObjectsByType<SmartStudentController>())
        {
            student.EvaluateTextForQuestion(text); // ognuno fa il suo "roll"
        }
    }

    // Arriva la replica dello studente che ha la parola: la dice subito, senza alzare la mano
    public void DeliverFollowup(AudioClip clip, string text, SmartStudentController student, bool endExchange)
    {
        if (clip == null)
        {
            // nessuna replica: lo studente annuisce e lo scambio si chiude
            if (FloorHolder == student)
                ReleaseFloor($"{student.DisplayName} annuisce.");
            return;
        }

        if (FloorHolder != student)
        {
            // lo scambio e' stato chiuso nel frattempo: diventa una normale domanda in coda
            AddAudioToQueue(clip, student);
            AddTextToQueue(text, student);
            return;
        }

        waitingForReply = false;
        lastFloorActivity = Time.time;
        student.EnqueueAudioResponse(clip, false);
        student.EnqueueTextResponse(text);
        student.TriggerPlayNextAudio(false);

        if (endExchange)
            ReleaseFloor($"{student.DisplayName} ha chiuso lo scambio.");
        else
            UpdateFloorLabel(DefaultFloorText());
    }

    private void SetFloor(SmartStudentController student)
    {
        FloorHolder = student;
        waitingForReply = false;
        lastFloorActivity = Time.time;
        UpdateFloorLabel(DefaultFloorText());
        floorPanel.SetActive(true);
    }

    private void ReleaseFloor(string reason)
    {
        FloorHolder = null;
        waitingForReply = false;
        floorPanel.SetActive(false);
        Logger.Instance.LogInfo($"<color=#9AA8BD>{reason}</color>");
    }

    private string DefaultFloorText()
    {
        return $"Ha la parola: <b>{FloorHolder.DisplayName}</b>   " +
               $"<color=#9AA8BD>rispondi a voce o con T  ·  {CloseFloorKey} per chiudere</color>";
    }

    private void UpdateFloorLabel(string text)
    {
        if (floorLabel != null) floorLabel.text = text;
    }

    private void CreateFloorIndicator()
    {
        GameObject canvasGO = new GameObject("FloorCanvas", typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        CanvasScaler scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        floorPanel = new GameObject("FloorPanel", typeof(RectTransform), typeof(Image));
        floorPanel.transform.SetParent(canvasGO.transform, false);
        RectTransform prt = (RectTransform)floorPanel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 1f);
        prt.pivot = new Vector2(0.5f, 1f);
        prt.anchoredPosition = new Vector2(0, -24);
        prt.sizeDelta = new Vector2(1000, 56);
        floorPanel.GetComponent<Image>().color = new Color(0.05f, 0.09f, 0.16f, 0.85f);

        GameObject labelGO = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGO.transform.SetParent(floorPanel.transform, false);
        RectTransform lrt = (RectTransform)labelGO.transform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(20, 0);
        lrt.offsetMax = new Vector2(-20, 0);
        floorLabel = labelGO.GetComponent<TextMeshProUGUI>();
        floorLabel.fontSize = 24;
        floorLabel.alignment = TextAlignmentOptions.Center;
        floorLabel.color = new Color(1f, 0.92f, 0.55f);

        floorPanel.SetActive(false);
    }
}
