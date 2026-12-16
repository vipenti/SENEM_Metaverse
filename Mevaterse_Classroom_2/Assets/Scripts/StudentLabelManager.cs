using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Photon.Pun;

// Etichette sopra la testa degli studenti, senza sovrapposizioni.
// Shift sinistro cambia modalità (scritta in basso sullo schermo):
//   Automatiche : solo lo studente che stai guardando + chi ha alzato la mano o ha la parola
//   Tutte       : tutte, ma se due si sovrappongono sullo schermo resta la più importante/vicina
//   Nascoste    : nessuna etichetta, nemmeno i nomi degli altri giocatori
// In VR "guardare" = la direzione del visore, quindi la modalità automatica funziona uguale.
// Aggiunto da StudentHandler.Start; sostituisce il vecchio toggle dei nomi in CameraController.
public class StudentLabelManager : MonoBehaviour
{
    public enum LabelMode { Auto, All, Hidden }

    public static LabelMode Mode { get; private set; } = LabelMode.Auto;
    public const KeyCode ToggleKey = KeyCode.LeftShift;

    [Tooltip("Entro quanti gradi dal centro della vista uno studente conta come 'guardato'.")]
    [SerializeField] private float focusAngle = 8f;
    [Tooltip("Spazio minimo (pixel) tra due etichette visibili.")]
    [SerializeField] private float labelPadding = 4f;

    private class Entry
    {
        public SmartStudentController student;
        public TMP_Text[] texts;       // PlayerName, RollDisplay
        public Bounds[] localBounds;   // dimensioni del testo, ricalcolate quando cambia
        public string[] lastText;
        public Color nameColor;
        public bool visible = true;
    }

    private struct Candidate
    {
        public Entry entry;
        public int priority;  // 0 = mano alzata / ha la parola, 1 = guardato, 2 = altri
        public float distance;
        public Rect rect;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private readonly HashSet<TMP_Text> studentTexts = new HashSet<TMP_Text>();
    private readonly List<Candidate> candidates = new List<Candidate>();
    private readonly List<Rect> placed = new List<Rect>();
    private readonly Vector3[] corners = new Vector3[4];
    private float nextRefresh;
    private StudentHandler handler;
    private TextChat textChat;
    private TextMeshProUGUI hintLabel;
    private GameObject hintPanel;

    void Start()
    {
        handler = GetComponent<StudentHandler>();
        GameObject chat = GameObject.Find("TextChat");
        if (chat != null) textChat = chat.GetComponent<TextChat>();
        CreateHint();
        UpdateHint();
    }

    void LateUpdate()
    {
        // la scritta serve solo in aula, non nella home
        if (hintPanel != null && hintPanel.activeSelf != PhotonNetwork.InRoom) hintPanel.SetActive(PhotonNetwork.InRoom);

        if (Input.GetKeyUp(ToggleKey) && !IsTyping())
        {
            Mode = (LabelMode)(((int)Mode + 1) % 3);
            ApplyPlayerNames();
            UpdateHint();
        }

        if (Time.unscaledTime >= nextRefresh)
        {
            RefreshEntries();
            nextRefresh = Time.unscaledTime + 1f;
        }

        Camera cam = Camera.main;
        if (cam == null) return;

        // 1) chi è candidato a mostrare l'etichetta, e con che priorità
        candidates.Clear();
        Entry focused = null;
        float bestAngle = focusAngle;
        foreach (Entry e in entries)
        {
            if (e.student == null) continue;
            Vector3 toLabel = e.texts[0].transform.position - cam.transform.position;
            float angle = Vector3.Angle(cam.transform.forward, toLabel);
            if (angle < bestAngle)
            {
                bestAngle = angle;
                focused = e;
            }
        }

        foreach (Entry e in entries)
        {
            if (e.student == null) continue;

            bool hasFloor = handler != null && handler.FloorHolder == e.student;
            bool attention = hasFloor || e.student.IsHandRaised || e.student.IsSpeaking;
            int priority = attention ? 0 : (e == focused ? 1 : 2);

            // colore del nome: come il contorno di StudentHighlight
            e.texts[0].color = hasFloor ? StudentHighlight.FloorColor
                             : e.student.IsHandRaised ? StudentHighlight.HandRaisedColor
                             : e.nameColor;

            bool eligible = Mode == LabelMode.All || (Mode == LabelMode.Auto && priority <= 1);
            if (!eligible || !TryGetScreenRect(cam, e, out Rect rect))
            {
                SetVisible(e, false);
                continue;
            }

            candidates.Add(new Candidate
            {
                entry = e,
                priority = priority,
                distance = Vector3.Distance(cam.transform.position, e.texts[0].transform.position),
                rect = rect
            });
        }

        // 2) piazza le etichette in ordine di importanza; chi si sovrappone a una già piazzata sparisce
        candidates.Sort((a, b) => a.priority != b.priority ? a.priority.CompareTo(b.priority)
                                                           : a.distance.CompareTo(b.distance));
        placed.Clear();
        foreach (Candidate c in candidates)
        {
            Rect padded = new Rect(c.rect.x - labelPadding, c.rect.y - labelPadding,
                                   c.rect.width + 2 * labelPadding, c.rect.height + 2 * labelPadding);
            bool overlaps = false;
            foreach (Rect r in placed)
            {
                if (r.Overlaps(padded))
                {
                    overlaps = true;
                    break;
                }
            }
            SetVisible(c.entry, !overlaps);
            if (!overlaps) placed.Add(c.rect);
        }
    }

    // Rettangolo sullo schermo occupato da nome + roll; false se è dietro la camera
    private bool TryGetScreenRect(Camera cam, Entry e, out Rect rect)
    {
        rect = default;
        bool any = false;
        float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;

        for (int t = 0; t < e.texts.Length; t++)
        {
            TMP_Text text = e.texts[t];
            if (text == null) continue;

            if (e.lastText[t] != text.text)
            {
                text.ForceMeshUpdate(true);
                e.localBounds[t] = text.textBounds;
                e.lastText[t] = text.text;
            }
            Bounds b = e.localBounds[t];
            if (b.size.x <= 0f || b.size.y <= 0f) continue;

            corners[0] = new Vector3(b.min.x, b.min.y, b.center.z);
            corners[1] = new Vector3(b.min.x, b.max.y, b.center.z);
            corners[2] = new Vector3(b.max.x, b.min.y, b.center.z);
            corners[3] = new Vector3(b.max.x, b.max.y, b.center.z);
            for (int i = 0; i < 4; i++)
            {
                Vector3 sp = cam.WorldToScreenPoint(text.transform.TransformPoint(corners[i]));
                if (sp.z <= 0f) return false;
                xMin = Mathf.Min(xMin, sp.x); xMax = Mathf.Max(xMax, sp.x);
                yMin = Mathf.Min(yMin, sp.y); yMax = Mathf.Max(yMax, sp.y);
                any = true;
            }
        }

        if (!any) return false;
        rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        return true;
    }

    private void SetVisible(Entry e, bool visible)
    {
        if (e.visible == visible) return;
        e.visible = visible;
        foreach (TMP_Text text in e.texts)
        {
            if (text != null) text.enabled = visible;
        }
    }

    private void RefreshEntries()
    {
        entries.RemoveAll(e => e.student == null);

        foreach (SmartStudentController s in FindObjectsByType<SmartStudentController>())
        {
            if (entries.Exists(e => e.student == s)) continue;

            Transform overhead = s.transform.Find("PlayerOverhead");
            if (overhead == null) continue;
            Transform name = overhead.Find("PlayerName");
            Transform roll = overhead.Find("RollDisplay");
            if (name == null) continue;

            var entry = new Entry { student = s };
            var texts = new List<TMP_Text> { name.GetComponent<TMP_Text>() };
            if (roll != null && roll.GetComponent<TMP_Text>() != null) texts.Add(roll.GetComponent<TMP_Text>());
            if (texts[0] == null) continue;

            entry.texts = texts.ToArray();
            entry.localBounds = new Bounds[entry.texts.Length];
            entry.lastText = new string[entry.texts.Length];
            entry.nameColor = entry.texts[0].color;
            foreach (TMP_Text text in entry.texts) studentTexts.Add(text);
            entries.Add(entry);
        }
    }

    // Nomi degli altri giocatori (non studenti): visibili tranne in modalità "Nascoste"
    private void ApplyPlayerNames()
    {
        foreach (GameObject go in GameObject.FindGameObjectsWithTag("PlayerName"))
        {
            TMP_Text text = go.GetComponent<TMP_Text>();
            if (text != null && !studentTexts.Contains(text))
            {
                text.enabled = Mode != LabelMode.Hidden;
            }
        }
    }

    private bool IsTyping()
    {
        if (textChat != null && textChat.isSelected) return true;
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return selected != null && (selected.GetComponent<TMP_InputField>() != null || selected.GetComponent<InputField>() != null);
    }

    private void UpdateHint()
    {
        if (hintLabel == null) return;
        string mode = Mode == LabelMode.Auto ? "automatiche" : Mode == LabelMode.All ? "tutte" : "nascoste";
        hintLabel.text = $"<color=#FFD24D><b>Shift</b></color> etichette: <b>{mode}</b>" +
                         "<color=#9AA8BD>   ·   </color><color=#FFD24D><b>Z</b></color> comandi";
    }

    // Piccola scritta fissa in basso al centro (solo desktop: in VR l'overlay non si vede)
    private void CreateHint()
    {
        GameObject canvasGO = new GameObject("LabelHintCanvas", typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 80;
        CanvasScaler scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = new GameObject("LabelHint", typeof(RectTransform), typeof(Image));
        hintPanel = panel;
        panel.transform.SetParent(canvasGO.transform, false);
        RectTransform prt = (RectTransform)panel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0f);
        prt.pivot = new Vector2(0.5f, 0f);
        prt.anchoredPosition = new Vector2(0, 16);
        prt.sizeDelta = new Vector2(440, 36);
        Image bg = panel.GetComponent<Image>();
        bg.color = new Color(0.05f, 0.09f, 0.16f, 0.7f);
        bg.raycastTarget = false;

        GameObject labelGO = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGO.transform.SetParent(panel.transform, false);
        RectTransform lrt = (RectTransform)labelGO.transform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(12, 0);
        lrt.offsetMax = new Vector2(-12, 0);
        hintLabel = labelGO.GetComponent<TextMeshProUGUI>();
        hintLabel.fontSize = 18;
        hintLabel.alignment = TextAlignmentOptions.Center;
        hintLabel.color = new Color(0.9f, 0.93f, 1f);
        hintLabel.raycastTarget = false;
    }
}
