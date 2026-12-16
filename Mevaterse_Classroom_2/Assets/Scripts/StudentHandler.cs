using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

// Coda delle domande + turno di parola.
// Quando uno studente parla prende la parola: quello che il professore dice dopo
// (a voce o con T) va solo a lui, che puo' ribattere o chiudere lo scambio.
// Q chiude lo scambio a mano; dopo floorTimeout secondi di silenzio si chiude da solo.
//
// Chi dare la parola (vedi QuestionSelector, numeretti sopra le teste):
//   Spazio / A      il primo in coda, oppure lo studente con la mano alzata che stai guardando/puntando
//   1-9             lo studente con quel numero
//   clic / punta+A  qualsiasi studente: se non ha la mano alzata lo "interroghi" (risponde a quello che dici dopo)
// Domande doppie: una domanda quasi uguale a una in coda o appena fatta viene scartata (QuestionSimilarity);
// se chiami uno studente la cui domanda è nata prima di altre battute, il server la ricontrolla (QuestionFreshness).
public class StudentHandler : MonoBehaviourPunCallbacks
{
    // Ordine di arrivo delle mani alzate (il numeretto sopra la testa è la posizione + 1)
    private readonly List<SmartStudentController> queue = new List<SmartStudentController>();
    public IReadOnlyList<SmartStudentController> Queue => queue;
    private GameObject[] students; // Array di tutti gli studenti nella stanza

    [Tooltip("Classi numerose: quanti studenti al massimo provano a fare una domanda dopo ogni frase del professore.")]
    public int maxRollsPerUtterance = 6;
    [Tooltip("Mani alzate al massimo contemporaneamente; le domande in più vengono lasciate perdere.")]
    public int maxQueue = 8;
    [Tooltip("Domanda del professore alla classe: quanti studenti ci pensano (scelti pesando l'intelligenza); " +
             "il server decide chi alza davvero la mano e cosa risponde.")]
    public int maxAskedOnClassQuestion = 10;

    // Battute dette di recente dagli studenti, per scartare chi vuole chiedere la stessa cosa
    private readonly List<string> recentlySaid = new List<string>();
    private const int RecentlySaidMemory = 12;

    // Mano alzata da troppo senza essere chiamati: lo studente la abbassa (i timidi prima)
    private readonly Dictionary<SmartStudentController, float> waited = new Dictionary<SmartStudentController, float>();
    private readonly Dictionary<SmartStudentController, float> patience = new Dictionary<SmartStudentController, float>();

    // Sta ricontrollando sul server la domanda di chi ha appena ricevuto la parola
    public bool IsThinking { get; private set; }
    private QuestionFreshness freshness;
    private QuestionSelector selector;
    private string queueHint;
    // la parola è stata data chiamando lo studente (non aveva la mano alzata): la prossima frase è una domanda per lui
    private bool floorByCall;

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
        GameObject qd = GameObject.Find("QuestionDispatcher");
        if (qd != null) questionDispatcher = qd.GetComponent<QuestionDispatcher>();
        GameObject chat = GameObject.Find("TextChat");
        if (chat != null) textChat = chat.GetComponent<TextChat>();
        CreateFloorIndicator();

        // etichette sopra le teste senza sovrapposizioni + suggerimento "Shift" a schermo
        if (GetComponent<StudentLabelManager>() == null) gameObject.AddComponent<StudentLabelManager>();

        // luci dedicate agli avatar, per staccarli dall'aula
        if (GetComponent<ClassroomLighting>() == null) gameObject.AddComponent<ClassroomLighting>();

        freshness = GetComponent<QuestionFreshness>() ?? gameObject.AddComponent<QuestionFreshness>();
        selector = GetComponent<QuestionSelector>() ?? gameObject.AddComponent<QuestionSelector>();
    }

    void Update()
    {
        bool isPresenter = Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId;
        bool chatOpen = textChat != null && textChat.isSelected;

        queue.RemoveAll(s => s == null || !s.HasPendingQuestion); // usciti dalla stanza / domanda scartata

        if ((Input.GetKeyDown(KeyCode.Space) || VRInput.NextQuestion) && isPresenter && !chatOpen)
        {
            // lo studente puntato col controller (chiunque), o quello con la mano alzata che stai guardando
            SmartStudentController target = null;
            SmartStudentController aimed = selector != null ? selector.Aimed : null;
            if (aimed != null && (queue.Contains(aimed) || selector.PointingWithController)) target = aimed;
            if (target == null && queue.Count > 0) target = queue[0];
            if (target != null) GiveFloorTo(target, target == aimed ? "point" : "next");
            else Debug.Log("Nessuna domanda in coda.");
        }

        UpdateQueueHint();
        TireOfWaiting();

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
        QuestionFreshness.ResetForNewLesson();
        queue.Clear();
        recentlySaid.Clear();
    }

    // Uscito dalla stanza: niente scambio aperto né mani alzate (prima la barra "Ha la parola" restava nella home)
    public override void OnLeftRoom()
    {
        base.OnLeftRoom();
        queue.Clear();
        patience.Clear();
        waited.Clear();
        IsThinking = false;
        FloorHolder = null;
        floorByCall = false;
        waitingForReply = false;
        queueHint = null;
        if (floorPanel != null) floorPanel.SetActive(false);
    }

    private IEnumerator GetStudents(int waitTime = 1)
    {
        yield return new WaitForSeconds(waitTime);
        students = GameObject.FindGameObjectsWithTag("SmartStudent");
        Debug.Log($"Created {students.Length} students");
    }

    // Domanda pronta dal server: lo studente alza la mano dopo un attimo (i chiacchieroni subito, i timidi
    // ci pensano qualche secondo), così le mani non si alzano tutte nello stesso istante
    public void AddQuestionToQueue(AudioClip clip, string text, SmartStudentController student, bool isAnswer = false, string meta = null,
                                   string questionId = null)
    {
        StartCoroutine(RaiseHandLater(clip, text, student, isAnswer, meta, questionId));
    }

    private IEnumerator RaiseHandLater(AudioClip clip, string text, SmartStudentController student, bool isAnswer, string meta, string questionId)
    {
        yield return new WaitForSeconds(Mathf.Lerp(3.5f, 0.3f, Extroversion(student)) + Random.Range(0f, 1.5f));
        if (student != null) EnqueueQuestion(clip, text, student, isAnswer, meta, questionId);
    }

    // Mani ancora alzate (per lesson_end nel log dello studio)
    public int UnansweredCount => queue.Count;

    // 0 = silenzioso, 1 = chiacchierone
    private static float Extroversion(SmartStudentController s) => Mathf.Clamp01(((int)s.personality - 1) / 4f);

    // Chi aspetta da troppo abbassa la mano. Il tempo conta solo mentre nessuno studente sta parlando.
    private void TireOfWaiting()
    {
        if (queue.Count == 0) return;
        bool someoneSpeaking = FloorHolder != null && FloorHolder.IsSpeaking;
        foreach (SmartStudentController s in queue.ToArray())
        {
            if (s == null || s.IsSpeaking) continue;
            if (!patience.ContainsKey(s))
            {
                // timidi ~45-65 s, chiacchieroni ~110-130 s
                patience[s] = Mathf.Lerp(45f, 110f, Extroversion(s)) + Random.Range(0f, 20f);
                waited[s] = 0f;
            }
            if (!someoneSpeaking) waited[s] += Time.deltaTime;
            if (waited[s] < patience[s]) continue;

            queue.Remove(s);
            StudyLog.HandLowered(s, s.PendingQuestionId, "tired");
            s.DropPendingQuestion();
            Logger.Instance.LogInfo($"<color=#9AA8BD>{s.DisplayName} abbassa la mano: si è stancato di aspettare.</color>");
        }
        // dimentica chi non è più in coda (chiamato, scartato, stanco): se rialza la mano riparte da zero
        foreach (SmartStudentController s in new List<SmartStudentController>(patience.Keys))
        {
            if (s == null || !queue.Contains(s)) { patience.Remove(s); waited.Remove(s); }
        }
    }

    private void EnqueueQuestion(AudioClip clip, string text, SmartStudentController student, bool isAnswer, string meta, string questionId)
    {
        student.QuestionArrived();

        // più mani alzate con la stessa risposta sono realistiche: le risposte non si scartano all'arrivo
        // (quando uno risponde, chi voleva dire la stessa cosa abbassa la mano, vedi OnStudentSaid)
        foreach (SmartStudentController other in isAnswer ? new SmartStudentController[0] : queue.ToArray())
        {
            if (other != student && QuestionSimilarity.SameQuestion(text, other.PendingQuestionText))
            {
                Debug.Log($"[coda] {student.DisplayName} voleva chiedere come {other.DisplayName}: scartata. «{text}»");
                return;
            }
        }
        foreach (string said in recentlySaid)
        {
            if (!isAnswer && QuestionSimilarity.SameQuestion(text, said))
            {
                Debug.Log($"[coda] {student.DisplayName}: domanda appena fatta da un altro, scartata. «{text}»");
                return;
            }
        }
        if (!queue.Contains(student) && queue.Count >= maxQueue)
        {
            Debug.Log($"[coda] piena ({maxQueue}): {student.DisplayName} lascia perdere.");
            return;
        }

        student.EnqueueAudioResponse(clip);
        student.EnqueueTextResponse(text, questionId);
        student.SetPendingInfo(isAnswer, meta);
        if (!queue.Contains(student))
        {
            queue.Add(student);
            StudyLog.HandRaised(student, questionId, queue.Count);
        }
    }

    // Uno studente ha detto una battuta in classe: chi in coda voleva chiedere la stessa cosa abbassa la mano
    public void OnStudentSaid(SmartStudentController speaker, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        recentlySaid.Add(text);
        if (recentlySaid.Count > RecentlySaidMemory) recentlySaid.RemoveAt(0);

        foreach (SmartStudentController other in queue.ToArray())
        {
            if (other == null || other == speaker) continue;
            if (!QuestionSimilarity.SameQuestion(text, other.PendingQuestionText)) continue;
            queue.Remove(other);
            StudyLog.HandLowered(other, other.PendingQuestionId, "same_question");
            other.DropPendingQuestion();
            Logger.Instance.LogInfo($"<color=#9AA8BD>{other.DisplayName} abbassa la mano: voleva chiedere la stessa cosa.</color>");
        }
    }

    // Dà la parola a uno studente: fa la sua domanda se ce l'ha, altrimenti lo interroghi.
    // via (per il log dello studio): "next" (il primo in coda), "number" (tasti 1-9), "point" (mirato)
    public void GiveFloorTo(SmartStudentController student, string via = "next")
    {
        if (student == null || IsThinking) return;
        if (student.IsSpeaking) return;
        if (FloorHolder != null && FloorHolder.IsSpeaking) return; // prima finisce chi sta parlando

        if (student.HasPendingQuestion) StartCoroutine(AskQueued(student, via));
        else CallOn(student);
    }

    private IEnumerator AskQueued(SmartStudentController student, string via)
    {
        queue.Remove(student);
        SetFloor(student);

        if (!student.QuestionIsStale || freshness == null || !QuestionFreshness.Enabled)
        {
            student.NextVia = via;
            student.TriggerPlayNextAudio(true);
            yield break;
        }

        // nel frattempo in classe è stato detto altro: la domanda ha ancora senso?
        IsThinking = true;
        UpdateFloorLabel($"<b>{student.DisplayName}</b> ci ripensa un attimo...");
        QuestionFreshness.Result result = null;
        yield return freshness.Recheck(student, r => result = r);
        IsThinking = false;
        if (student == null) yield break;
        StudyLog.Recheck(student, student.PendingQuestionId,
                         result.verdict == QuestionFreshness.Verdict.Drop ? "drop" :
                         result.verdict == QuestionFreshness.Verdict.Rewrite ? "rewrite" : "keep");

        bool stillFloor = FloorHolder == student;
        switch (result.verdict)
        {
            case QuestionFreshness.Verdict.Drop:
                if (result.clip != null && stillFloor)
                {
                    // il server gli fa dire qualcosa tipo "niente, mi avete già risposto"
                    student.ReplacePendingQuestion(result.clip, result.text, result.questionId);
                    student.NextVia = via;
                    student.TriggerPlayNextAudio(false);
                }
                else
                {
                    StudyLog.HandLowered(student, student.PendingQuestionId, "recheck_drop");
                    student.DropPendingQuestion();
                }
                string line = string.IsNullOrEmpty(result.text) ? "niente, mi avete già risposto." : result.text;
                if (stillFloor) ReleaseFloor($"{student.DisplayName} abbassa la mano: «{line}»");
                break;

            case QuestionFreshness.Verdict.Rewrite:
                if (recentlySaid.Exists(said => QuestionSimilarity.SameQuestion(result.text, said)))
                {
                    // la nuova domanda l'ha appena fatta un altro
                    StudyLog.HandLowered(student, student.PendingQuestionId, "recheck_drop");
                    student.DropPendingQuestion();
                    if (stillFloor) ReleaseFloor($"{student.DisplayName} abbassa la mano: l'ha appena chiesto un altro.");
                    break;
                }
                student.ReplacePendingQuestion(result.clip, result.text, result.questionId);
                goto default;

            default:
                if (stillFloor)
                {
                    UpdateFloorLabel(DefaultFloorText());
                    student.NextVia = via;
                    student.TriggerPlayNextAudio(true);
                }
                else if (!queue.Contains(student))
                {
                    queue.Insert(0, student); // scambio chiuso mentre ci pensava: torna primo in coda
                }
                break;
        }
    }

    // Interrogato: nessuna domanda pronta, risponde a quello che il professore dice adesso
    private void CallOn(SmartStudentController student)
    {
        SetFloor(student);
        floorByCall = true;
        UpdateFloorLabel($"Hai chiamato <b>{student.DisplayName}</b>   " +
                         $"<color=#9AA8BD>fagli una domanda a voce o con T  ·  {CloseFloorKey} per chiudere</color>");
    }

    // Senza nessuno con la parola, il pannello in alto ricorda come scegliere tra le mani alzate
    private void UpdateQueueHint()
    {
        if (floorPanel == null || FloorHolder != null) return;
        string hint = null;
        if (queue.Count > 0 && Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId)
        {
            string hands = queue.Count == 1 ? "1 mano alzata" : $"{queue.Count} mani alzate";
            hint = VRSession.Active
                ? $"<b>{hands}</b>   <color=#9AA8BD>A: la n° 1 o chi punti col controller</color>"
                : $"<b>{hands}</b>   <color=#9AA8BD>mira e clic (o Spazio)  ·  Spazio senza mirare: n° 1  ·  tasti 1-{Mathf.Min(9, queue.Count)}</color>";
        }
        if (hint == queueHint) return;
        queueHint = hint;
        floorPanel.SetActive(hint != null);
        UpdateFloorLabel(hint ?? "");
    }

    // ---------------- turno di parola ----------------

    // Il professore ha parlato (gia' trascritto): allo studente che ha la parola, o a tutta la classe
    // utteranceType (da /v2/queue/classify): class_question | statement | rhetorical | logistics
    public void RouteProfessorSpeech(string text, string utteranceType = "statement")
    {
        if (FloorHolder != null)
        {
            lastFloorActivity = Time.time;
            waitingForReply = true;
            UpdateFloorLabel($"<b>{FloorHolder.DisplayName}</b> sta pensando alla risposta...");
            if (floorByCall)
            {
                floorByCall = false;
                FloorHolder.AnswerWhenCalled(text);
            }
            else FloorHolder.ReplyToProfessor(text);
            return;
        }

        // "facciamo pausa", "aprite il libro": nessuno ha domande da fare
        if (utteranceType == "logistics") return;

        if (utteranceType == "class_question")
        {
            AskClass(text);
            return;
        }

        // ognuno fa il suo "roll", in ordine casuale; nelle classi numerose al massimo maxRollsPerUtterance
        // ci provano (altrimenti 30 studenti generano 30 domande sulla stessa frase).
        // Chi ha già una domanda pronta o in arrivo tiene quella.
        var all = new List<SmartStudentController>(FindObjectsByType<SmartStudentController>());
        for (int i = all.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (all[i], all[j]) = (all[j], all[i]);
        }
        int budget = Mathf.Min(maxRollsPerUtterance, maxQueue - queue.Count);
        int rolled = 0;
        foreach (var student in all)
        {
            if (rolled >= budget) break;
            if (student.HasPendingQuestion || student.QuestionInFlight || student.IsSpeaking) continue;
            if (student.EvaluateTextForQuestion(text)) rolled++;
        }
    }

    // Il professore ha fatto una domanda alla classe: ci pensano fino a maxAskedOnClassQuestion studenti, scelti
    // a caso ma preferendo i più bravi. Niente tiro qui: è il server a decidere chi alza la mano (soprattutto chi
    // sa la risposta ed è meno timido) e cosa risponde.
    private void AskClass(string text)
    {
        var candidates = new List<SmartStudentController>();
        foreach (var s in FindObjectsByType<SmartStudentController>())
            if (!s.HasPendingQuestion && !s.QuestionInFlight && !s.IsSpeaking) candidates.Add(s);

        int budget = Mathf.Min(maxAskedOnClassQuestion, maxQueue - queue.Count, candidates.Count);
        for (int n = 0; n < budget; n++)
        {
            float total = 0f;
            foreach (var s in candidates) total += Weight(s);
            float r = Random.value * total;
            int pick = candidates.Count - 1;
            for (int i = 0; i < candidates.Count; i++)
            {
                r -= Weight(candidates[i]);
                if (r <= 0f) { pick = i; break; }
            }
            candidates[pick].RequestClassReply(text);
            candidates.RemoveAt(pick);
        }

        // chi è più bravo o sa già qualcosa dell'argomento ci prova più spesso
        float Weight(SmartStudentController s) =>
            0.15f + 0.7f * Mathf.Clamp01(((int)s.intelligence - 1) / 4f) + 0.3f * s.Profile.PriorKnowledge01;
    }

    // Arriva la replica dello studente che ha la parola: la dice subito, senza alzare la mano
    // newThread = true per lo studente chiamato senza mano alzata (apre lo scambio con la sua risposta)
    public void DeliverFollowup(AudioClip clip, string text, SmartStudentController student, bool endExchange, bool newThread = false,
                                string questionId = null)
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
            AddQuestionToQueue(clip, text, student, false, null, questionId);
            return;
        }

        waitingForReply = false;
        lastFloorActivity = Time.time;
        student.EnqueueAudioResponse(clip, false);
        student.EnqueueTextResponse(text, questionId);
        student.NextVia = newThread ? "called" : "followup";
        student.TriggerPlayNextAudio(newThread);

        if (endExchange)
            ReleaseFloor($"{student.DisplayName} ha chiuso lo scambio.");
        else
            UpdateFloorLabel(DefaultFloorText());
    }

    private void SetFloor(SmartStudentController student)
    {
        queueHint = null;
        floorByCall = false;
        FloorHolder = student;
        waitingForReply = false;
        lastFloorActivity = Time.time;
        UpdateFloorLabel(DefaultFloorText());
        floorPanel.SetActive(true);
    }

    private void ReleaseFloor(string reason)
    {
        queueHint = null;
        floorByCall = false;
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
