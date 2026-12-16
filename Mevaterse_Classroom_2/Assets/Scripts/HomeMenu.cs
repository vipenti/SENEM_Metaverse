using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Home ridisegnata, costruita a runtime sopra i controlli che esistono già nella scena
// (nome, argomento, Modifica avatar, CREATE/CONNECT, Quit, VR): li sposta in un layout a due
// colonne e li ristila, così ConnectToServer continua a funzionare con gli stessi listener.
//   sinistra : il tuo profilo, argomento della lezione e slide (PDF), VR, "Entra in una lezione"
//   destra   : "Configura classe" con numero di studenti, profili predefiniti, distribuzione
//              di personalità/interesse e "Personalizza studenti" (elenco modificabile, con le
//              12 caratteristiche di ogni studente in "Dettagli")
// La classe configurata (ClassConfig) passa a SpawnStudents al momento di "Crea lezione".
public class HomeMenu : MonoBehaviour
{
    // --- Palette -------------------------------------------------------------------------
    static readonly Color Backdrop = new Color(0.02f, 0.035f, 0.07f, 0.62f);
    static readonly Color CardColor = new Color(0.075f, 0.09f, 0.13f, 0.96f);
    static readonly Color PanelColor = new Color(0.115f, 0.137f, 0.19f, 1f);
    static readonly Color FieldColor = new Color(0.16f, 0.19f, 0.26f, 1f);
    static readonly Color FieldHover = new Color(0.2f, 0.235f, 0.31f, 1f);
    static readonly Color TextColor = new Color(0.93f, 0.95f, 0.98f, 1f);
    static readonly Color Muted = new Color(0.58f, 0.63f, 0.72f, 1f);
    static readonly Color Accent = new Color(0.98f, 0.8f, 0.33f, 1f);      // giallo SENEM
    static readonly Color AccentDark = new Color(0.1f, 0.09f, 0.06f, 1f);
    static readonly Color Blue = new Color(0.47f, 0.67f, 1f, 1f);
    static readonly Color Female = new Color(0.96f, 0.52f, 0.72f, 1f);
    static readonly Color Male = new Color(0.45f, 0.68f, 1f, 1f);
    static readonly Color Danger = new Color(1f, 0.45f, 0.42f, 1f);

    enum Style { Primary, Secondary, Ghost }

    // --- Stato ---------------------------------------------------------------------------
    private ConnectToServer cts;
    private Toggle vrToggle;
    private ClassConfig config;
    private int maxStudents;
    private TMP_FontAsset font;
    private TMP_Text loggerText;
    private Transform oldForm; // pannello del vecchio menu (contiene i controlli prima di spostarli)

    private GameObject root;
    private TMP_Text countValue, summary, connectionText;
    private Image connectionDot;
    private Slider countSlider;
    private readonly List<Button> chips = new List<Button>();
    private readonly List<GameObject> chipRing = new List<GameObject>();
    private RectTransform[] persBars, intBars;
    private TMP_Text[] persCounts, intCounts;
    private Button vrSwitch;
    private RectTransform vrKnob;

    private GameObject rosterModal;
    private RectTransform rosterContent;
    private ScrollRect rosterScroll;
    private TMP_Text rosterTitle;
    private Button addButton;

    // slide della lezione (scelte qui, caricate sul server prima di creare la stanza)
    private LessonSlidesPrep slides;
    private Button slidesButton;
    private RawImage slidesThumb;
    private TMP_Text slidesIcon, slidesTitle, slidesStatus;

    // dettaglio delle 12 caratteristiche di uno studente
    private GameObject detailModal;
    private StudentSpec detailSpec;
    private TMP_Text detailTitle, detailSummary;
    private readonly TMP_Text[] detailValues = new TMP_Text[StudentProfile.Count];

    // login con codice docente (StudySession, solo se l'opzione è accesa)
    private TMP_InputField codeInput;
    private TMP_Text codeStatus;
    private GameObject studyLock;          // copre "Configura classe" quando la classe la fissa lo studio
    private TMP_Text studyLockTitle, studyLockSub, classSubtitle;
    private const string ClassSubtitleText = "Scegli un profilo di partenza, poi personalizza i singoli studenti se vuoi.";
    private TMP_Text[] studyLockColumns;
    private Button customizeButton;
    private int codeCheck;                 // ogni verifica nuova rende vecchie le precedenti
    public bool CheckingCode { get; private set; }

    private class Row
    {
        public StudentSpec spec;
        public Image bg;
        public GameObject marker;
        public TMP_Text index, gender, pers, inte, intel, happy;
        public TMP_InputField name;
    }
    private readonly List<Row> rows = new List<Row>();
    // colonne della riga: #, genere, nome, personalità, interesse, intelligenza, umore, dettagli, elimina
    private static readonly float[] ColX = { 6, 44, 96, 276, 482, 688, 848, 1008, 1136 };
    private static readonly float[] ColW = { 32, 42, 170, 196, 196, 150, 150, 116, 32 };

    private static Sprite rounded, ring;
    private const float SpriteRadius = 24f; // raggio (px) degli angoli nella texture generata

    private const string NamePrefsKey = "SENEM.PlayerName";

    // ======================================================================================

    public void Init(ConnectToServer owner, Toggle vr)
    {
        cts = owner;
        vrToggle = vr;

        GameObject chairs = GameObject.Find("chairs");
        maxStudents = chairs != null ? chairs.transform.childCount : 30;
        if (StudySession.Enabled) maxStudents = Mathf.Min(maxStudents, StudySession.MaxClass); // limite della classe del codice
        config = ClassConfig.Load(Mathf.Min(20, maxStudents), maxStudents);

        TMP_Text sample = cts.hostButton.GetComponentInChildren<TMP_Text>(true);
        font = sample != null ? sample.font : TMP_Settings.defaultFontAsset;
        if (rounded == null)
        {
            rounded = MakeRoundedSprite(0f);
            ring = MakeRoundedSprite(3f);
        }

        slides = gameObject.AddComponent<LessonSlidesPrep>();
        slides.Changed += RefreshSlides;

        Build();

        // il nome dell'ultima volta
        if (string.IsNullOrEmpty(cts.nameInputField.text))
            cts.nameInputField.text = PlayerPrefs.GetString(NamePrefsKey, "");
        cts.hostButton.onClick.AddListener(SaveName);
        cts.clientButton.onClick.AddListener(SaveName);

        RefreshClassPanel();
        RefreshSlides();
        // l'argomento decide la sessione del server: confermato l'argomento, le slide si caricano (o si ritrovano) lì
        cts.passwordInputField.onEndEdit.AddListener(topic => slides.SyncWithTopic(topic));
        if (!string.IsNullOrWhiteSpace(cts.passwordInputField.text)) slides.SyncWithTopic(cts.passwordInputField.text);
    }

    // Chiamato da ConnectToServer su "Crea lezione": aspetta che le slide di questo argomento siano sul server
    public IEnumerator PrepareSlides(string topic)
    {
        if (slides == null) yield break;
        yield return slides.EnsureReady(topic);
        if (slides.Current == LessonSlidesPrep.State.Error)
            Logger.Instance.LogWarning($"Slide non caricate ({slides.Error}): la lezione parte con le slide predefinite.");
    }

    public bool SlidesBusy => slides != null && slides.Busy;

    // ---- login con codice docente (StudySession) -----------------------------------------

    public string CodeText => codeInput != null ? codeInput.text : "";
    public string SlidesPdfPath => slides != null ? slides.PdfPath : null;
    public int SlidesLocalPages => slides != null ? slides.LocalPageCount : -1;

    // Login a codice: il PDF scelto va nella sessione appena aperta con POST /v2/session
    public IEnumerator UploadSlidesForSession(string sessionId)
    {
        if (slides == null) yield break;
        yield return slides.UploadForSession(sessionId);
        if (slides.Current == LessonSlidesPrep.State.Error)
            Logger.Instance.LogWarning($"Slide non caricate ({slides.Error}): la lezione parte con le slide predefinite.");
    }

    // Verifica il codice scritto (POST /v2/code) e aggiorna la home: con lo studio la classe è fissata
    public IEnumerator VerifyCode()
    {
        if (codeInput == null) yield break;
        string code = StudySession.Normalize(codeInput.text);
        if (code.Length == 0) { StudySession.Forget(); SetCodeStatus(null); RefreshStudyLock(); yield break; }
        if (StudySession.Verified && StudySession.Code == code) yield break; // già fatto
        int me = ++codeCheck;
        CheckingCode = true;
        SetCodeStatus("<color=#8F9AAD>Controllo il codice…</color>");
        StudySession.CodeResult result = StudySession.CodeResult.Unreachable;
        string error = null;
        yield return StudySession.CheckCode(code, (r, e) => { result = r; error = e; });
        if (me != codeCheck) yield break;
        CheckingCode = false;
        if (result != StudySession.CodeResult.Ok)
        {
            SetCodeStatus(result == StudySession.CodeResult.Unreachable
                ? $"<color=#FF736B>Server:</color> {error}"
                : $"<color=#FF736B>{error}</color>");
        }
        else
        {
            codeInput.SetTextWithoutNotify(StudySession.Code); // come lo vede l'admin: S-XXXXXX
            SetCodeStatus(DescribeCode());
        }
        RefreshStudyLock();
    }

    // La classe del codice è cambiata (appena salvata): stato del codice e pannello della classe
    public void RefreshCode()
    {
        SetCodeStatus(DescribeCode());
        RefreshStudyLock();
    }

    // Il codice è stato revocato a lezione in corso: lo dice qui, dove si torna
    public void ShowCodeMessage(string message)
    {
        SetCodeStatus($"<color=#FF736B>{message}</color>");
        RefreshStudyLock();
    }

    private static string DescribeCode()
    {
        string kind = StudySession.IsStudy ? "Studio (registrato)" : "Prova (non registrato)";
        if (!StudySession.HasFixedClass) return $"<color=#5CD98A>●</color> {kind} · classe nuova";
        return $"<color=#5CD98A>●</color> {kind} · classe salvata, {StudySession.FixedClass.Count} studenti";
    }

    private void SetCodeStatus(string text)
    {
        if (codeStatus == null) return;
        codeStatus.text = text ?? "<color=#8F9AAD>Serve per creare la lezione (lo genera l'admin del sito)</color>";
    }

    // Classe già salvata per il codice (dal sito o da una lezione VR): numero, nomi, voci e 12 caratteristiche non si scelgono qui
    private void BuildStudyLock(RectTransform card, float x, float w)
    {
        RectTransform panel = Box("StudyLock", card, CardColor, null);
        Place(panel, x - 8, 116, w + 16, 536); // sopra "Crea lezione" (y 662), che resta cliccabile
        panel.GetComponent<Image>().raycastTarget = true; // blocca i controlli sotto
        studyLock = panel.gameObject;

        RectTransform inner = Box("Inner", panel, PanelColor, rounded, 14);
        Place(inner, 8, 12, w, 516);
        studyLockTitle = Label(inner, "Classe salvata per questo codice", 22, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        Place(studyLockTitle.rectTransform, 22, 18, w - 44, 30);
        studyLockSub = Label(inner, "", 15, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        studyLockSub.textWrappingMode = TextWrappingModes.Normal;
        Place(studyLockSub.rectTransform, 22, 52, w - 44, 44);

        studyLockColumns = new TMP_Text[3];
        float colW = (w - 44) / 3f;
        for (int i = 0; i < 3; i++)
        {
            TMP_Text col = Label(inner, "", 17, TextColor, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            col.lineSpacing = 14;
            col.overflowMode = TextOverflowModes.Truncate;
            Place(col.rectTransform, 22 + i * colW, 108, colW - 10, 396);
            studyLockColumns[i] = col;
        }
        RefreshStudyLock();
    }

    private void RefreshStudyLock()
    {
        if (studyLock == null) return;
        bool locked = StudySession.HasFixedClass;
        studyLock.SetActive(locked);
        if (classSubtitle != null)
            classSubtitle.text = StudySession.Verified && !locked
                ? "Prima lezione con questo codice: con «Crea lezione» questa classe viene salvata e sarà la stessa sul sito e in VR."
                : ClassSubtitleText;
        if (customizeButton != null) customizeButton.gameObject.SetActive(!locked);
        if (!locked) return;

        List<StudentSpec> list = StudySession.FixedClass;
        string by = StudySession.ClassSavedBy == "web" ? ", salvata dal sito" : StudySession.ClassSavedBy == "vr" ? ", salvata in VR" : "";
        studyLockSub.text = $"{list.Count} studenti{by}. È la stessa sul sito e in VR: nomi, voci e 12 caratteristiche " +
                            "qui non si cambiano. Sigle: personalità · interesse · intelligenza · umore (1-5).";
        int perCol = Mathf.Max(1, Mathf.CeilToInt(list.Count / 3f));
        for (int c = 0; c < 3; c++)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = c * perCol; i < Mathf.Min(list.Count, (c + 1) * perCol); i++)
            {
                StudentSpec st = list[i];
                string color = st.female ? "#F585B8" : "#73ADFF";
                sb.Append($"<color={color}>●</color> <b>{st.name}</b>  <color=#8F9AAD>{(int)st.personality}·{(int)st.interest}·{(int)st.intelligence}·{(int)st.happiness}</color>\n");
            }
            studyLockColumns[c].text = sb.ToString();
        }
    }

    void Update()
    {
        if (cts == null || root == null) return;

        bool show = cts.initialGUI != null && cts.initialGUI.activeInHierarchy;
        if (root.activeSelf != show) root.SetActive(show);
        // il log del vecchio menu finirebbe sopra la scheda: nella home lo stato è nella pillola in alto
        if (loggerText != null && loggerText.enabled == show) loggerText.enabled = !show;
        if (!show) return;

        bool ready = PhotonNetwork.IsConnectedAndReady;
        connectionDot.color = ready ? new Color(0.36f, 0.85f, 0.5f) : Accent;
        connectionText.text = ready ? "Connesso al server" : "Connessione al server…";

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (detailModal.activeSelf) CloseDetail();
            else if (rosterModal.activeSelf) CloseRoster();
        }
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root);
        if (loggerText != null) loggerText.enabled = true;
    }

    // Chiamato da ConnectToServer prima di creare la stanza
    public void ApplyToForm(TMP_InputField studentNumberField, Slider participationSlider)
    {
        if (studentNumberField != null) studentNumberField.text = config.Count.ToString();
        if (participationSlider != null) participationSlider.value = config.ParticipationLevel;
        config.Save();
    }

    public List<StudentSpec> BuildRoster() => config.BuildRoster();

    public void ResetPlaceholders()
    {
        SetPlaceholder(cts.nameInputField, "Il tuo nome");
        SetPlaceholder(cts.passwordInputField, "Es. Machine Learning");
        if (slides != null) slides.ResetForNextLesson();
    }

    private void SaveName()
    {
        PlayerPrefs.SetString(NamePrefsKey, cts.nameInputField.text);
        PlayerPrefs.Save();
    }

    // ======================================================================================
    // Costruzione

    private void Build()
    {
        Canvas oldCanvas = cts.initialGUI.GetComponentInParent<Canvas>().rootCanvas;
        oldForm = cts.nameInputField.transform.parent;

        root = new GameObject("HomeMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = oldCanvas.sortingOrder - 1;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform backdrop = Box("Backdrop", root.transform, Backdrop, null);
        Stretch(backdrop);

        // ombra + scheda
        RectTransform shadow = Box("Shadow", root.transform, new Color(0, 0, 0, 0.35f), rounded, 28);
        Center(shadow, 0, -10, 1300, 784);
        RectTransform card = Box("Card", root.transform, CardColor, rounded, 22);
        Center(card, 0, 4, 1280, 760);

        BuildLeft(card);
        BuildRight(card);
        BuildRoster(root.transform);
        BuildDetail(root.transform);

        // via il vecchio pannello (i controlli che servono sono già stati spostati)
        Transform initial = cts.initialGUI.transform;
        Transform oldBg = initial.Find("Background");
        if (oldBg != null) oldBg.gameObject.SetActive(false);
        if (oldForm != null && oldForm != initial) oldForm.gameObject.SetActive(false);

        Logger logger = FindAnyObjectByType<Logger>();
        if (logger != null)
        {
            loggerText = logger.GetComponent<TMP_Text>();
            if (loggerText != null) loggerText.raycastTarget = false;
        }
    }

    private void BuildLeft(RectTransform card)
    {
        RectTransform left = Box("Profile", card, PanelColor, rounded, 16);
        Place(left, 16, 16, 420, 728);
        const float x = 32, w = 356;
        // con il login a codice la colonna ha un campo in più in cima: tutto più compatto
        bool study = StudySession.Enabled;

        // logo (quello del vecchio menu)
        Transform logo = oldForm != null ? oldForm.Find("SENEM_Logo") : null;
        if (logo != null)
        {
            logo.SetParent(left, false);
            logo.localScale = Vector3.one;
            if (study) Place((RectTransform)logo, (420 - 86) / 2f, 14, 86, 76);
            else Place((RectTransform)logo, (420 - 114) / 2f, 22, 114, 100);
        }
        TMP_Text subtitle = Label(left, "Smart Student Classroom", study ? 17 : 19, Muted, FontStyles.Normal, TextAlignmentOptions.Center);
        Place(subtitle.rectTransform, 0, study ? 92 : 126, 420, study ? 24 : 28);

        float y = 172, field = 50;
        if (study)
        {
            // codice docente PRIMA di tutto il resto: decide sessione, registrazione e (con lo studio) la classe
            Section(left, "CODICE DOCENTE", x, 128);
            codeInput = MakeInput(left, 21);
            Place((RectTransform)codeInput.transform, x, 152, w, 46);
            SetPlaceholder(codeInput, "S-XXXXXX oppure T-XXXXXX");
            codeInput.characterLimit = 24;
            codeInput.onEndEdit.AddListener(_ => { if (codeInput.text.Trim().Length > 0) StartCoroutine(VerifyCode()); });
            codeStatus = Label(left, "", 14, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            codeStatus.overflowMode = TextOverflowModes.Ellipsis;
            Place(codeStatus.rectTransform, x, 202, w, 20);
            SetCodeStatus(null);
            y = 236;
            field = 46;
        }

        Section(left, "IL TUO PROFILO", x, y);
        if (study)
        {
            // nome e avatar sulla stessa riga
            Adopt(cts.nameInputField.transform, left, x, y + 24, w - 116, field);
            StyleInput(cts.nameInputField, 21);
            Adopt(cts.editButton.transform, left, x + w - 108, y + 24, 108, field);
            StyleButton(cts.editButton, "Avatar", Style.Secondary, 18);
            y += 24 + field + 16;
        }
        else
        {
            Adopt(cts.nameInputField.transform, left, x, y + 26, w, field);
            StyleInput(cts.nameInputField, 21);
            Adopt(cts.editButton.transform, left, x, y + 84, w, 42);
            StyleButton(cts.editButton, "Modifica avatar", Style.Secondary, 18);
            y += 154;
        }

        Section(left, "LEZIONE", x, y);
        Adopt(cts.passwordInputField.transform, left, x, y + 26 - (study ? 2 : 0), w, field);
        StyleInput(cts.passwordInputField, 21);
        ResetPlaceholders();
        TMP_Text help = Label(left, "Chi scrive lo stesso argomento entra nella tua aula.",
                              14, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        help.textWrappingMode = TextWrappingModes.Normal;
        Place(help.rectTransform, x, study ? y + 74 : y + 80, w, 22);
        y = study ? y + 102 : y + 108;

        // slide della lezione: clic = scegli il PDF; si carica sul server per questo argomento
        // (con il login a codice: si carica su "Crea lezione", nella sessione nuova)
        slidesButton = NewButton("Slides", left, Style.Secondary, "", 1);
        Place((RectTransform)slidesButton.transform, x, y, w, 76);
        slidesButton.onClick.AddListener(() => slides.ChoosePdf(cts.passwordInputField.text));
        RectTransform thumbBox = Box("ThumbBox", slidesButton.transform, new Color(0, 0, 0, 0.25f), rounded, 6);
        Place(thumbBox, 10, 10, 100, 56);
        slidesThumb = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        slidesThumb.transform.SetParent(thumbBox, false);
        Stretch(slidesThumb.rectTransform);
        slidesThumb.raycastTarget = false;
        slidesIcon = Label(thumbBox, "PDF", 16, Muted, FontStyles.Bold, TextAlignmentOptions.Center);
        Stretch(slidesIcon.rectTransform);
        slidesTitle = Label(slidesButton.transform, "", 17, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        slidesTitle.overflowMode = TextOverflowModes.Ellipsis;
        Place(slidesTitle.rectTransform, 122, 12, w - 136, 24);
        slidesStatus = Label(slidesButton.transform, "", 14, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        slidesStatus.textWrappingMode = TextWrappingModes.Normal;
        slidesStatus.overflowMode = TextOverflowModes.Ellipsis;
        Place(slidesStatus.rectTransform, 122, 36, w - 136, 36);

        // interruttore VR (pilota il toggle creato da ConnectToServer, che resta nascosto)
        if (vrToggle != null)
        {
            TMP_Text vrLabel = Label(left, "Visore VR <color=#8F9AAD><size=80%>(OpenXR)</size></color>", 18, TextColor,
                                     FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            Place(vrLabel.rectTransform, x, study ? y + 90 : y + 92, 260, 36);
            Button sw = NewButton("VRSwitch", left, Style.Secondary, "", 1);
            Place((RectTransform)sw.transform, x + w - 56, study ? y + 94 : y + 96, 56, 30);
            vrSwitch = sw;
            SetRound(sw.image, 15);
            vrKnob = Box("Knob", sw.transform, Color.white, rounded, 12);
            vrKnob.anchorMin = vrKnob.anchorMax = vrKnob.pivot = new Vector2(0, 0.5f);
            vrKnob.sizeDelta = new Vector2(24, 24);
            sw.onClick.AddListener(() => { vrToggle.isOn = !vrToggle.isOn; RefreshVR(); });
            RefreshVR();
        }

        Adopt(cts.clientButton.transform, left, x, study ? y + 142 : y + 152, w, study ? 50 : 52);
        StyleButton(cts.clientButton, "Entra in una lezione", Style.Secondary, 20);
        Adopt(cts.quitButton.transform, left, x, study ? y + 202 : y + 218, w, 44);
        StyleButton(cts.quitButton, "Esci", Style.Ghost, 17);
    }

    // Riquadro delle slide: cosa c'è e a che punto è il caricamento
    private void RefreshSlides()
    {
        if (slidesButton == null) return;
        bool hasThumb = slides.Thumbnail != null && slides.Current == LessonSlidesPrep.State.Ready;
        slidesThumb.texture = hasThumb ? slides.Thumbnail : null;
        slidesThumb.color = hasThumb ? Color.white : new Color(1, 1, 1, 0);
        if (hasThumb)
        {
            // stessa proporzione della pagina, dentro il riquadro 100x56
            float aspect = (float)slides.Thumbnail.width / Mathf.Max(1, slides.Thumbnail.height);
            float tw = Mathf.Min(100f, 56f * aspect), th = Mathf.Min(56f, 100f / aspect);
            slidesThumb.rectTransform.anchorMin = slidesThumb.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            slidesThumb.rectTransform.sizeDelta = new Vector2(tw, th);
        }
        slidesIcon.gameObject.SetActive(!hasThumb);

        string file = slides.FileName;
        switch (slides.Current)
        {
            case LessonSlidesPrep.State.None:
                slidesIcon.text = "PDF";
                slidesTitle.text = "Slide della lezione";
                slidesStatus.text = "Clic per scegliere il PDF (facoltativo)";
                break;
            case LessonSlidesPrep.State.NeedsTopic:
                slidesIcon.text = "PDF";
                slidesTitle.text = file;
                slidesStatus.text = "Scrivi l'argomento: le slide si caricano lì";
                break;
            case LessonSlidesPrep.State.Checking:
                slidesIcon.text = "…";
                slidesTitle.text = "Slide della lezione";
                slidesStatus.text = "Cerco slide già caricate per questo argomento…";
                break;
            case LessonSlidesPrep.State.Uploading:
                slidesIcon.text = "…";
                slidesTitle.text = file;
                slidesStatus.text = "Caricamento sul server…";
                break;
            case LessonSlidesPrep.State.Ready:
                slidesTitle.text = file;
                string pages = slides.PageCount == 1 ? "1 pagina" : $"{slides.PageCount} pagine";
                string state = slides.Processing ? "gli studenti le stanno guardando…" : "pronte";
                slidesStatus.text = slides.FromServer
                    ? $"Già caricate per questo argomento · {pages}"
                    : $"<color=#5CD98A>●</color> {pages} · {state}";
                break;
            case LessonSlidesPrep.State.Chosen:
                slidesIcon.text = "PDF";
                slidesTitle.text = file;
                string count = slides.LocalPageCount > 0 ? (slides.LocalPageCount == 1 ? "1 pagina · " : $"{slides.LocalPageCount} pagine · ") : "";
                slidesStatus.text = $"{count}si caricano quando crei la lezione";
                break;
            case LessonSlidesPrep.State.Error:
                slidesIcon.text = "!";
                slidesTitle.text = file ?? "Slide della lezione";
                slidesStatus.text = $"<color=#FF736B>Non caricate:</color> {slides.Error}";
                break;
        }
    }

    private void BuildRight(RectTransform card)
    {
        const float x = 476, w = 772;

        TMP_Text title = Label(card, "Configura classe", 34, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        Place(title.rectTransform, x, 30, 500, 44);
        TMP_Text sub = Label(card, ClassSubtitleText, 17, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        classSubtitle = sub;
        Place(sub.rectTransform, x, 76, w, 26);

        // stato connessione
        RectTransform pill = Box("Connection", card, PanelColor, rounded, 15);
        Place(pill, x + w - 236, 34, 236, 30);
        connectionDot = Box("Dot", pill, Accent, rounded, 5).GetComponent<Image>();
        Place((RectTransform)connectionDot.transform, 14, 10, 10, 10);
        connectionText = Label(pill, "", 15, Muted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        Place(connectionText.rectTransform, 32, 0, 200, 30);

        // numero di studenti: - [n] + e slider
        Section(card, "STUDENTI", x, 128);
        Button minus = NewButton("Minus", card, Style.Secondary, "–", 24);
        Place((RectTransform)minus.transform, x, 154, 44, 44);
        RectTransform valueBox = Box("Count", card, FieldColor, rounded, 10);
        Place(valueBox, x + 52, 154, 72, 44);
        countValue = Label(valueBox, "0", 22, TextColor, FontStyles.Bold, TextAlignmentOptions.Center);
        Stretch(countValue.rectTransform);
        Button plus = NewButton("Plus", card, Style.Secondary, "+", 24);
        Place((RectTransform)plus.transform, x + 132, 154, 44, 44);
        minus.onClick.AddListener(() => ChangeCount(config.Count - 1));
        plus.onClick.AddListener(() => ChangeCount(config.Count + 1));

        countSlider = NewSlider(card);
        Place((RectTransform)countSlider.transform, x + 200, 164, w - 260, 24);
        countSlider.minValue = 0;
        countSlider.maxValue = maxStudents;
        countSlider.wholeNumbers = true;
        countSlider.onValueChanged.AddListener(v => ChangeCount(Mathf.RoundToInt(v)));
        TMP_Text maxLabel = Label(card, $"max {maxStudents}", 15, Muted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        Place(maxLabel.rectTransform, x + w - 56, 162, 56, 28);

        // profili predefiniti
        Section(card, "PROFILO DELLA CLASSE", x, 222);
        const float gap = 14, chipW = (w - 2 * gap) / 3f, chipH = 82;
        for (int i = 0; i < ClassPreset.All.Length; i++)
        {
            int index = i;
            ClassPreset preset = ClassPreset.All[i];
            Button chip = NewButton("Preset " + preset.title, card, Style.Secondary, "", 1);
            Place((RectTransform)chip.transform, x + (i % 3) * (chipW + gap), 250 + (i / 3) * (chipH + gap), chipW, chipH);
            chips.Add(chip);
            TMP_Text t = Label(chip.transform, preset.title, 19, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            Place(t.rectTransform, 16, 12, chipW - 32, 26);
            TMP_Text s = Label(chip.transform, preset.subtitle, 14, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            s.textWrappingMode = TextWrappingModes.Normal;
            Place(s.rectTransform, 16, 38, chipW - 28, 40);
            RectTransform r = Box("Selected", chip.transform, Accent, ring, 12);
            Stretch(r);
            chipRing.Add(r.gameObject);
            chip.onClick.AddListener(() => { config.SetPreset(index); RefreshClassPanel(); });
        }

        // distribuzione risultante
        Section(card, "DISTRIBUZIONE", x, 446);
        summary = Label(card, "", 15, Muted, FontStyles.Normal, TextAlignmentOptions.TopRight);
        Place(summary.rectTransform, x + 200, 444, w - 200, 22);
        float chartW = (w - gap) / 2f;
        BuildChart(card, "Personalità", x, 474, chartW, ClassConfig.PersonalityShort, Blue, out persBars, out persCounts);
        BuildChart(card, "Interesse", x + chartW + gap, 474, chartW, ClassConfig.InterestShort, Accent, out intBars, out intCounts);

        Button customize = NewButton("Customize", card, Style.Secondary, "Personalizza studenti…", 19);
        Place((RectTransform)customize.transform, x, 662, 330, 58);
        customize.onClick.AddListener(OpenRoster);
        customizeButton = customize;

        if (StudySession.Enabled) BuildStudyLock(card, x, w);

        Adopt(cts.hostButton.transform, card, x + w - 330, 662, 330, 58);
        StyleButton(cts.hostButton, "Crea lezione", Style.Primary, 22);
    }

    private void BuildChart(Transform parent, string title, float x, float y, float w, string[] labels, Color color,
                            out RectTransform[] bars, out TMP_Text[] counts)
    {
        RectTransform chart = Box("Chart " + title, parent, PanelColor, rounded, 14);
        Place(chart, x, y, w, 166);
        TMP_Text t = Label(chart, title, 16, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        Place(t.rectTransform, 18, 12, w - 36, 22);

        bars = new RectTransform[5];
        counts = new TMP_Text[5];
        float colW = (w - 36) / 5f;
        for (int k = 0; k < 5; k++)
        {
            float cx = 18 + colW * k;
            RectTransform track = Box("Track", chart, new Color(1, 1, 1, 0.012f), rounded, 6);
            Place(track, cx + (colW - 32) / 2f, 52, 32, 76);
            RectTransform bar = Box("Bar", track, color, rounded, 6);
            bar.anchorMin = new Vector2(0, 0);
            bar.anchorMax = new Vector2(1, 0);
            bar.pivot = new Vector2(0.5f, 0);
            bar.anchoredPosition = Vector2.zero;
            bar.sizeDelta = new Vector2(0, 0);
            bars[k] = bar;

            TMP_Text c = Label(track, "0", 14, TextColor, FontStyles.Bold, TextAlignmentOptions.Bottom);
            c.rectTransform.anchorMin = new Vector2(0.5f, 0);
            c.rectTransform.anchorMax = new Vector2(0.5f, 0);
            c.rectTransform.pivot = new Vector2(0.5f, 0);
            c.rectTransform.sizeDelta = new Vector2(60, 20);
            counts[k] = c;

            TMP_Text l = Label(chart, labels[k], 13, Muted, FontStyles.Normal, TextAlignmentOptions.Top);
            Place(l.rectTransform, cx, 136, colW, 20);
        }
    }

    // --- Elenco studenti (modale) -----------------------------------------------------------

    private void BuildRoster(Transform canvas)
    {
        rosterModal = new GameObject("RosterModal", typeof(RectTransform), typeof(Image));
        rosterModal.transform.SetParent(canvas, false);
        Stretch((RectTransform)rosterModal.transform);
        rosterModal.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);

        RectTransform panel = Box("Panel", rosterModal.transform, new Color(CardColor.r, CardColor.g, CardColor.b, 1f), rounded, 22);
        Center(panel, 0, 0, 1240, 800);

        rosterTitle = Label(panel, "", 30, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        Place(rosterTitle.rectTransform, 36, 28, 900, 40);
        TMP_Text hint = Label(panel, "Gli studenti che modifichi (segnati in giallo) restano fissi anche se cambi profilo o numero. " +
                                     "I 4 tratti sono la sintesi delle 12 caratteristiche: le frecce le spostano insieme, " +
                                     "\"Dettagli\" le mostra una per una.",
                              16, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        hint.textWrappingMode = TextWrappingModes.Normal;
        Place(hint.rectTransform, 36, 72, 1160, 44);

        // intestazioni di colonna (stesse x delle righe, + margine del pannello)
        const float listX = 24;
        string[] heads = { "#", "", "NOME", "PERSONALITÀ", "INTERESSE", "INTELLIGENZA", "UMORE", "12 CARATT." };
        for (int i = 0; i < heads.Length; i++)
        {
            TMP_Text h = Label(panel, heads[i], 13, Muted, FontStyles.Bold,
                               i == 2 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center);
            h.characterSpacing = 4;
            Place(h.rectTransform, listX + ColX[i] + (i == 2 ? 14 : 0), 124, ColW[i], 22);
        }

        // lista scorrevole
        GameObject scrollGO = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
        scrollGO.transform.SetParent(panel, false);
        Place((RectTransform)scrollGO.transform, listX, 152, 1192, 548);
        rosterScroll = scrollGO.GetComponent<ScrollRect>();

        GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
        viewport.transform.SetParent(scrollGO.transform, false);
        RectTransform vrt = (RectTransform)viewport.transform;
        Stretch(vrt);
        vrt.offsetMax = new Vector2(-18, 0);
        viewport.GetComponent<Image>().color = new Color(0, 0, 0, 0.001f); // serve solo a ricevere la rotella

        GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        rosterContent = (RectTransform)content.transform;
        rosterContent.anchorMin = new Vector2(0, 1);
        rosterContent.anchorMax = new Vector2(1, 1);
        rosterContent.pivot = new Vector2(0.5f, 1);
        rosterContent.sizeDelta = Vector2.zero;
        VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 6;
        vlg.childControlWidth = true;
        vlg.childForceExpandWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandHeight = false;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        rosterScroll.viewport = vrt;
        rosterScroll.content = rosterContent;
        rosterScroll.horizontal = false;
        rosterScroll.movementType = ScrollRect.MovementType.Clamped;
        rosterScroll.scrollSensitivity = 40;

        // barra di scorrimento sottile
        RectTransform sbRT = Box("Scrollbar", scrollGO.transform, new Color(1, 1, 1, 0.015f), rounded, 4);
        sbRT.anchorMin = new Vector2(1, 0);
        sbRT.anchorMax = new Vector2(1, 1);
        sbRT.pivot = new Vector2(1, 0.5f);
        sbRT.sizeDelta = new Vector2(8, 0);
        Scrollbar sb = sbRT.gameObject.AddComponent<Scrollbar>();
        RectTransform area = new GameObject("Sliding Area", typeof(RectTransform)).GetComponent<RectTransform>();
        area.SetParent(sbRT, false);
        Stretch(area);
        RectTransform handle = Box("Handle", area, new Color(1, 1, 1, 0.1f), rounded, 4);
        Stretch(handle);
        sb.handleRect = handle;
        sb.targetGraphic = handle.GetComponent<Image>();
        sb.direction = Scrollbar.Direction.BottomToTop;
        rosterScroll.verticalScrollbar = sb;
        rosterScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        // piede
        addButton = NewButton("Add", panel, Style.Secondary, "+  Aggiungi studente", 18);
        Place((RectTransform)addButton.transform, 36, 720, 270, 52);
        addButton.onClick.AddListener(AddStudent);
        Button reshuffle = NewButton("Reshuffle", panel, Style.Ghost, "Rigenera i non modificati", 17);
        Place((RectTransform)reshuffle.transform, 318, 720, 280, 52);
        reshuffle.onClick.AddListener(() => { config.Reshuffle(); RebuildRows(); RefreshClassPanel(); });
        Button done = NewButton("Done", panel, Style.Primary, "Fatto", 20);
        Place((RectTransform)done.transform, 1240 - 36 - 200, 720, 200, 52);
        done.onClick.AddListener(CloseRoster);

        rosterModal.SetActive(false);
    }

    private void OpenRoster()
    {
        rosterModal.SetActive(true);
        RebuildRows();
        rosterScroll.verticalNormalizedPosition = 1;
    }

    private void CloseRoster()
    {
        rosterModal.SetActive(false);
        RefreshClassPanel();
    }

    private void AddStudent()
    {
        if (config.Count >= maxStudents) return;
        config.AddCustom();
        RebuildRows();
        RefreshClassPanel();
        Canvas.ForceUpdateCanvases();
        rosterScroll.verticalNormalizedPosition = 0;
        rows[rows.Count - 1].name.Select();
    }

    private void RebuildRows()
    {
        foreach (Transform child in rosterContent) Destroy(child.gameObject);
        rosterContent.DetachChildren();
        rows.Clear();
        for (int i = 0; i < config.students.Count; i++) rows.Add(BuildRow(config.students[i]));
        RefreshRows();
    }

    private Row BuildRow(StudentSpec spec)
    {
        var row = new Row { spec = spec };
        RectTransform rt = Box("Row", rosterContent, PanelColor, rounded, 10);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = 48;
        row.bg = rt.GetComponent<Image>();

        RectTransform marker = Box("Custom", rt, Accent, rounded, 2);
        Place(marker, 0, 8, 4, 32);
        row.marker = marker.gameObject;

        row.index = Label(rt, "", 15, Muted, FontStyles.Normal, TextAlignmentOptions.Center);
        Place(row.index.rectTransform, ColX[0], 0, ColW[0], 48);

        Button g = NewButton("Gender", rt, Style.Secondary, "", 22);
        Place((RectTransform)g.transform, ColX[1], 6, ColW[1], 36);
        row.gender = g.GetComponentInChildren<TMP_Text>();
        g.onClick.AddListener(() =>
        {
            spec.female = !spec.female;
            if (StudentNames.IsKnown(spec.name)) spec.name = config.PickName(spec.female, spec); // nome generato: segue il genere
            spec.custom = true;
            RefreshRows();
            RefreshClassPanel();
        });

        row.name = MakeInput(rt, 18);
        Place((RectTransform)row.name.transform, ColX[2], 5, ColW[2], 38);
        row.name.characterLimit = 24;
        row.name.onEndEdit.AddListener(text =>
        {
            text = text.Trim();
            if (text.Length == 0) { row.name.text = spec.name; return; }
            if (text == spec.name) return;
            spec.name = text;
            spec.custom = true;
            RefreshRows();
            RefreshClassPanel();
        });

        // i 4 tratti: le frecce spostano insieme le caratteristiche che li compongono
        row.pers = Stepper(rt, ColX[3], ColW[3], d => spec.profile.ShiftGroup(StudentProfile.GroupPersonality, d), spec);
        row.inte = Stepper(rt, ColX[4], ColW[4], d => spec.profile.ShiftGroup(StudentProfile.GroupInterest, d), spec);
        row.intel = Stepper(rt, ColX[5], ColW[5], d => spec.profile.ShiftGroup(StudentProfile.GroupIntelligence, d), spec);
        row.happy = Stepper(rt, ColX[6], ColW[6], d => spec.profile.ShiftGroup(StudentProfile.GroupHappiness, d), spec);

        Button details = NewButton("Details", rt, Style.Secondary, "Dettagli", 15);
        Place((RectTransform)details.transform, ColX[7], 5, ColW[7], 38);
        details.onClick.AddListener(() => OpenDetail(spec));

        Button del = NewButton("Delete", rt, Style.Ghost, "×", 24);
        Place((RectTransform)del.transform, ColX[8], 8, ColW[8], 32);
        del.GetComponentInChildren<TMP_Text>().color = Danger;
        del.onClick.AddListener(() =>
        {
            config.Remove(spec);
            RebuildRows();
            RefreshClassPanel();
        });
        return row;
    }

    // ◄ etichetta ►  (clic sull'etichetta = avanti)
    private TMP_Text Stepper(Transform parent, float x, float w, Action<int> step, StudentSpec spec, float y = 5)
    {
        RectTransform box = Box("Stepper", parent, FieldColor, rounded, 10);
        Place(box, x, y, w, 38);
        Action<int> apply = d =>
        {
            step(d);
            (spec ?? detailSpec).custom = true;
            RefreshRows();
            RefreshClassPanel();
        };
        Button prev = NewButton("Prev", box, Style.Ghost, "◄", 12);
        Place((RectTransform)prev.transform, 2, 2, 28, 34);
        prev.onClick.AddListener(() => apply(-1));
        Button next = NewButton("Next", box, Style.Ghost, "►", 12);
        Place((RectTransform)next.transform, w - 30, 2, 28, 34);
        next.onClick.AddListener(() => apply(+1));
        Button mid = NewButton("Value", box, Style.Ghost, "", 15);
        Place((RectTransform)mid.transform, 32, 2, w - 64, 34);
        mid.onClick.AddListener(() => apply(+1));
        TMP_Text label = mid.GetComponentInChildren<TMP_Text>();
        label.fontStyle = FontStyles.Normal;
        label.color = TextColor;
        // "Giù di morale", "Molto interessata": se non ci stanno, il testo si rimpicciolisce
        label.enableAutoSizing = true;
        label.fontSizeMin = 11;
        label.fontSizeMax = 15;
        return label;
    }

    private void RefreshRows()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            Row r = rows[i];
            StudentSpec s = r.spec;
            r.index.text = (i + 1).ToString();
            r.marker.SetActive(s.custom);
            r.bg.color = s.custom ? new Color(0.17f, 0.16f, 0.12f, 1f) : PanelColor;
            r.gender.text = s.female ? "♀" : "♂";
            r.gender.color = s.female ? Female : Male;
            if (!r.name.isFocused) r.name.SetTextWithoutNotify(s.name);
            r.pers.text = ClassConfig.Label(s.personality, s.female);
            r.inte.text = ClassConfig.Label(s.interest, s.female);
            r.intel.text = ClassConfig.Label(s.intelligence);
            r.happy.text = ClassConfig.Label(s.happiness);
        }
        rosterTitle.text = $"Studenti della classe  <color=#8F9AAD>{config.Count}</color>";
        addButton.interactable = config.Count < maxStudents;
        RefreshDetail();
    }

    // --- Dettaglio: le 12 caratteristiche di uno studente --------------------------------

    private void BuildDetail(Transform canvas)
    {
        detailModal = new GameObject("DetailModal", typeof(RectTransform), typeof(Image));
        detailModal.transform.SetParent(canvas, false);
        Stretch((RectTransform)detailModal.transform);
        Image shade = detailModal.GetComponent<Image>();
        shade.color = new Color(0, 0, 0, 0.55f);
        shade.raycastTarget = true; // blocca i clic sull'elenco sotto

        const float pw = 1060, ph = 800;
        RectTransform panel = Box("Panel", detailModal.transform, new Color(CardColor.r, CardColor.g, CardColor.b, 1f), rounded, 22);
        Center(panel, 0, 0, pw, ph);

        detailTitle = Label(panel, "", 28, TextColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        Place(detailTitle.rectTransform, 36, 26, pw - 72, 38);
        detailSummary = Label(panel, "", 15, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        detailSummary.textWrappingMode = TextWrappingModes.Normal;
        Place(detailSummary.rectTransform, 36, 68, pw - 72, 44);

        // due colonne da 6: a sinistra le caratteristiche che fanno i 4 tratti, a destra le altre
        const float colW = 476, top = 124, itemH = 98;
        for (int i = 0; i < StudentProfile.Count; i++)
        {
            int index = i;
            StudentProfile.Info info = StudentProfile.Infos[i];
            float cx = 36 + (i / 6) * (colW + 36);
            float cy = top + (i % 6) * itemH;

            string group = info.group switch
            {
                StudentProfile.GroupPersonality => "→ personalità",
                StudentProfile.GroupIntelligence => "→ intelligenza",
                StudentProfile.GroupInterest => "→ interesse",
                StudentProfile.GroupHappiness => "→ umore",
                _ => "",
            };
            TMP_Text name = Label(panel, $"{info.label}  <size=75%><color=#8F9AAD>{group}</color></size>", 17, TextColor,
                                  FontStyles.Bold, TextAlignmentOptions.TopLeft);
            Place(name.rectTransform, cx, cy, colW, 24);
            TMP_Text hint = Label(panel, info.hint, 13, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            hint.overflowMode = TextOverflowModes.Ellipsis;
            Place(hint.rectTransform, cx, cy + 24, colW, 20);
            detailValues[i] = Stepper(panel, cx, colW, d => detailSpec.profile[index] = detailSpec.profile[index] + d,
                                      null, cy + 48);
            detailValues[i].enableAutoSizing = false;
            detailValues[i].fontSize = 16;
        }

        Button regen = NewButton("Regenerate", panel, Style.Ghost, "Rigenera dai 4 tratti", 17);
        Place((RectTransform)regen.transform, 36, ph - 76, 280, 52);
        regen.onClick.AddListener(() =>
        {
            StudentProfile p = detailSpec.profile;
            detailSpec.profile = StudentProfile.FromTraits((int)p.Personality, (int)p.Intelligence, (int)p.Interest, (int)p.Happiness);
            detailSpec.custom = true;
            RefreshRows();
            RefreshClassPanel();
        });
        Button done = NewButton("DetailDone", panel, Style.Primary, "Fatto", 20);
        Place((RectTransform)done.transform, pw - 36 - 200, ph - 76, 200, 52);
        done.onClick.AddListener(CloseDetail);

        detailModal.SetActive(false);
    }

    private void OpenDetail(StudentSpec spec)
    {
        detailSpec = spec;
        detailModal.SetActive(true);
        detailModal.transform.SetAsLastSibling();
        RefreshDetail();
    }

    private void CloseDetail()
    {
        detailModal.SetActive(false);
        detailSpec = null;
        RefreshRows();
    }

    private void RefreshDetail()
    {
        if (detailModal == null || !detailModal.activeSelf || detailSpec == null) return;
        StudentSpec s = detailSpec;
        StudentProfile p = s.profile;
        string color = s.female ? "#F585B8" : "#73ADFF";
        detailTitle.text = $"<color={color}>{(s.female ? "♀" : "♂")}</color> {s.name}  <color=#8F9AAD><size=70%>12 caratteristiche</size></color>";
        detailSummary.text =
            $"Sintesi per il server: personalità <color=#F2F4F8>{ClassConfig.Label(s.personality, s.female)}</color> · " +
            $"intelligenza <color=#F2F4F8>{ClassConfig.Label(s.intelligence)}</color> · " +
            $"interesse <color=#F2F4F8>{ClassConfig.Label(s.interest, s.female)}</color> · " +
            $"umore <color=#F2F4F8>{ClassConfig.Label(s.happiness)}</color> · " +
            $"probabilità di domanda <color=#F2F4F8>{s.QuestionProbability * 100f:0}%</color>";
        for (int i = 0; i < StudentProfile.Count; i++)
        {
            int v = p[i];
            detailValues[i].text = $"<color=#F9CC54>{new string('●', v)}</color><color=#4A5468>{new string('●', 5 - v)}</color>" +
                                   $"   {StudentProfile.LevelLabel(i, v)}";
        }
    }

    // --- Aggiornamento del pannello classe ---------------------------------------------

    private void ChangeCount(int n)
    {
        n = Mathf.Clamp(n, 0, maxStudents);
        if (n == config.Count) { RefreshClassPanel(); return; }
        config.SetCount(n);
        RefreshClassPanel();
    }

    private void RefreshClassPanel()
    {
        countValue.text = config.Count.ToString();
        countSlider.SetValueWithoutNotify(config.Count);

        for (int i = 0; i < chips.Count; i++)
        {
            bool selected = i == config.presetIndex;
            chipRing[i].SetActive(selected);
            SetButtonColor(chips[i], selected ? new Color(0.2f, 0.19f, 0.15f, 1f) : FieldColor);
        }

        FillChart(config.Histogram(s => (int)s.personality), persBars, persCounts);
        FillChart(config.Histogram(s => (int)s.interest), intBars, intCounts);

        int custom = config.CustomCount;
        string customText = custom == 0 ? "" : custom == 1 ? " · 1 personalizzato" : $" · {custom} personalizzati";
        summary.text = config.Count == 0
            ? "Nessuno studente: solo tu e gli altri giocatori"
            : $"{config.Count} studenti{customText} · probabilità media di domanda <color=#F2F4F8>{config.MeanQuestionProbability * 100f:0}%</color>";
    }

    private static void FillChart(int[] histogram, RectTransform[] bars, TMP_Text[] counts)
    {
        int max = 1;
        foreach (int h in histogram) max = Mathf.Max(max, h);
        for (int k = 0; k < 5; k++)
        {
            float height = histogram[k] == 0 ? 0 : Mathf.Max(6, 76f * histogram[k] / max);
            bars[k].sizeDelta = new Vector2(0, height);
            counts[k].text = histogram[k].ToString();
            counts[k].rectTransform.anchoredPosition = new Vector2(0, height + 2);
            counts[k].color = histogram[k] == 0 ? Muted : TextColor;
        }
    }

    private void RefreshVR()
    {
        bool on = vrToggle.isOn;
        SetButtonColor(vrSwitch, on ? Accent : FieldColor);
        vrKnob.anchoredPosition = new Vector2(on ? 29 : 3, 0);
        vrKnob.GetComponent<Image>().color = on ? AccentDark : TextColor;
    }

    // ======================================================================================
    // Mattoncini

    private RectTransform Box(string name, Transform parent, Color color, Sprite sprite, float radius = 0)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            SetRound(img, radius);
        }
        return (RectTransform)go.transform;
    }

    private static void SetRound(Image img, float radius)
    {
        img.pixelsPerUnitMultiplier = SpriteRadius / Mathf.Max(1f, radius);
    }

    private TMP_Text Label(Transform parent, string text, float size, Color color,
                           FontStyles style = FontStyles.Normal, TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
    {
        GameObject go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.fontStyle = style;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private void Section(Transform parent, string text, float x, float y)
    {
        TMP_Text t = Label(parent, text, 14, Muted, FontStyles.Bold);
        t.characterSpacing = 6;
        Place(t.rectTransform, x, y, 400, 20);
    }

    private Button NewButton(string name, Transform parent, Style style, string text, float fontSize)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Button b = go.GetComponent<Button>();
        b.targetGraphic = go.GetComponent<Image>();
        TMP_Text t = Label(go.transform, text, fontSize, TextColor, FontStyles.Bold, TextAlignmentOptions.Center);
        Stretch(t.rectTransform);
        StyleButton(b, text, style, fontSize);
        return b;
    }

    private void StyleButton(Button b, string text, Style style, float fontSize)
    {
        b.transform.localScale = Vector3.one;
        Image img = b.image != null ? b.image : b.GetComponent<Image>();
        b.targetGraphic = img;
        img.sprite = rounded;
        img.type = Image.Type.Sliced;
        img.raycastTarget = true;
        SetRound(img, 12);
        b.transition = Selectable.Transition.ColorTint;
        b.navigation = new Navigation { mode = Navigation.Mode.None };
        SetButtonColor(b, style == Style.Primary ? Accent
                        : style == Style.Secondary ? FieldColor
                        : new Color(1, 1, 1, 0f));

        TMP_Text t = b.GetComponentInChildren<TMP_Text>(true);
        if (t == null) return;
        t.text = text;
        t.font = font;
        t.enableAutoSizing = false;
        t.fontSize = fontSize;
        t.fontStyle = style == Style.Ghost ? FontStyles.Normal : FontStyles.Bold;
        t.color = style == Style.Primary ? AccentDark : style == Style.Ghost ? Muted : TextColor;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.characterSpacing = 0;
        t.raycastTarget = false;
        Stretch(t.rectTransform);
    }

    // L'immagine resta bianca: il colore vero sta negli stati del pulsante (normale/sopra/premuto)
    private static void SetButtonColor(Button b, Color c)
    {
        b.image.color = Color.white;
        bool ghost = c.a < 0.5f;
        // il progetto è in spazio colore lineare: un bianco al 3% sullo sfondo scuro si vede già bene
        ColorBlock cb = b.colors;
        cb.normalColor = c;
        cb.selectedColor = c;
        cb.highlightedColor = ghost ? new Color(1, 1, 1, 0.03f) : Color.Lerp(c, Color.white, 0.08f);
        cb.pressedColor = ghost ? new Color(1, 1, 1, 0.06f) : Color.Lerp(c, Color.black, 0.15f);
        cb.disabledColor = new Color(c.r, c.g, c.b, c.a * 0.4f);
        cb.colorMultiplier = 1;
        cb.fadeDuration = 0.08f;
        b.colors = cb;
    }

    private void StyleInput(TMP_InputField f, float fontSize)
    {
        f.transform.localScale = Vector3.one;
        Image img = f.GetComponent<Image>();
        img.sprite = rounded;
        img.type = Image.Type.Sliced;
        SetRound(img, 10);
        img.color = Color.white;

        ColorBlock cb = f.colors;
        cb.normalColor = FieldColor;
        cb.highlightedColor = FieldHover;
        cb.selectedColor = FieldHover;
        cb.pressedColor = FieldHover;
        cb.colorMultiplier = 1;
        cb.fadeDuration = 0.08f;
        f.colors = cb;
        f.transition = Selectable.Transition.ColorTint;

        if (f.textViewport != null)
        {
            f.textViewport.anchorMin = Vector2.zero;
            f.textViewport.anchorMax = Vector2.one;
            f.textViewport.offsetMin = new Vector2(16, 4);
            f.textViewport.offsetMax = new Vector2(-16, -4);
        }
        foreach (TMP_Text t in new[] { f.textComponent, f.placeholder as TMP_Text })
        {
            if (t == null) continue;
            t.font = font;
            t.enableAutoSizing = false;
            t.fontSize = fontSize;
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.fontStyle = FontStyles.Normal;
        }
        if (f.textComponent != null) f.textComponent.color = TextColor;
        if (f.placeholder is TMP_Text ph) ph.color = new Color(Muted.r, Muted.g, Muted.b, 0.75f);
        f.pointSize = fontSize;
        f.customCaretColor = true;
        f.caretColor = Accent;
        f.caretWidth = 2;
        f.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
    }

    // Nuovo campo di testo: copia di quello del nome, ripulita dagli eventi della scena
    private TMP_InputField MakeInput(Transform parent, float fontSize)
    {
        GameObject go = Instantiate(cts.nameInputField.gameObject, parent, false);
        go.name = "Input";
        TMP_InputField f = go.GetComponent<TMP_InputField>();
        f.onValueChanged = new TMP_InputField.OnChangeEvent();
        f.onEndEdit = new TMP_InputField.SubmitEvent();
        f.onSubmit = new TMP_InputField.SubmitEvent();
        f.onSelect = new TMP_InputField.SelectionEvent();
        f.onDeselect = new TMP_InputField.SelectionEvent();
        f.text = "";
        StyleInput(f, fontSize);
        SetPlaceholder(f, "Nome");
        f.navigation = new Navigation { mode = Navigation.Mode.None };
        return f;
    }

    private static void SetPlaceholder(TMP_InputField f, string text)
    {
        if (f != null && f.placeholder is TMP_Text t) t.text = text;
    }

    private Slider NewSlider(Transform parent)
    {
        GameObject go = new GameObject("CountSlider", typeof(RectTransform), typeof(Slider));
        go.transform.SetParent(parent, false);
        Slider s = go.GetComponent<Slider>();

        RectTransform track = Box("Track", go.transform, FieldColor, rounded, 4);
        track.anchorMin = new Vector2(0, 0.5f);
        track.anchorMax = new Vector2(1, 0.5f);
        track.sizeDelta = new Vector2(0, 8);
        track.GetComponent<Image>().raycastTarget = true; // clic sulla barra = salta lì

        RectTransform fillArea = new GameObject("Fill Area", typeof(RectTransform)).GetComponent<RectTransform>();
        fillArea.SetParent(go.transform, false);
        fillArea.anchorMin = new Vector2(0, 0.5f);
        fillArea.anchorMax = new Vector2(1, 0.5f);
        fillArea.sizeDelta = new Vector2(-24, 8);
        RectTransform fill = Box("Fill", fillArea, Accent, rounded, 4);
        fill.sizeDelta = Vector2.zero;
        fill.offsetMin = new Vector2(-12, 0);

        RectTransform handleArea = new GameObject("Handle Area", typeof(RectTransform)).GetComponent<RectTransform>();
        handleArea.SetParent(go.transform, false);
        Stretch(handleArea);
        handleArea.offsetMin = new Vector2(12, 0);
        handleArea.offsetMax = new Vector2(-12, 0);
        RectTransform handle = Box("Handle", handleArea, Color.white, rounded, 12);
        handle.anchorMin = new Vector2(0, 0);
        handle.anchorMax = new Vector2(0, 1);
        handle.sizeDelta = new Vector2(24, 0);
        Image hImg = handle.GetComponent<Image>();
        hImg.raycastTarget = true;

        s.fillRect = fill;
        s.handleRect = handle;
        s.targetGraphic = hImg;
        s.direction = Slider.Direction.LeftToRight;
        ColorBlock cb = s.colors;
        cb.normalColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        cb.highlightedColor = Color.white;
        cb.pressedColor = Accent;
        cb.selectedColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        s.colors = cb;
        s.navigation = new Navigation { mode = Navigation.Mode.None };
        return s;
    }

    // Sposta un controllo esistente nel nuovo layout
    private static void Adopt(Transform t, Transform parent, float x, float y, float w, float h)
    {
        t.SetParent(parent, false);
        t.localScale = Vector3.one;
        t.localRotation = Quaternion.identity;
        Place((RectTransform)t, x, y, w, h);
        t.gameObject.SetActive(true);
    }

    // x, y dall'angolo in alto a sinistra del genitore (y verso il basso)
    private static RectTransform Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    private static void Center(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    // Rettangolo arrotondato antialiasato (9-slice), pieno o solo bordo
    private static Sprite MakeRoundedSprite(float ringWidth)
    {
        const int size = 64;
        float r = SpriteRadius;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = ringWidth > 0 ? "HomeMenuRing" : "HomeMenuRounded",
        };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = x + 0.5f, cy = y + 0.5f;
                float dx = Mathf.Max(r - cx, cx - (size - r), 0f);
                float dy = Mathf.Max(r - cy, cy - (size - r), 0f);
                float sd = Mathf.Sqrt(dx * dx + dy * dy) - r; // <0 dentro, 0 sul bordo
                float a = Mathf.Clamp01(0.5f - sd);
                if (ringWidth > 0) a *= Mathf.Clamp01(0.5f + sd + ringWidth);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                             SpriteMeshType.FullRect, new Vector4(r, r, r, r));
    }
}
