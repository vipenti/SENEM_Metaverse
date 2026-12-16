using System.Collections.Generic;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Scelta dello studente a cui dare la parola (solo per chi presenta).
//  - numeretto sopra la testa di chi ha la mano alzata, in ordine di arrivo (1 = il prossimo con Spazio/A)
//  - desktop: mirino al centro dello schermo (o il mouse, se libero). Solo chi ha la mano alzata ed è mirato ha il
//    contorno; clic o Spazio danno la parola a lui. Tasti 1-9 per numero.
//  - VR: raggio dal controller destro, A dà la parola allo studente puntato
// Contorno: StudentHighlight. Aggiunto da StudentHandler.Start.
[DefaultExecutionOrder(200)] // dopo StudentLabelManager: le etichette sono già al loro posto
public class QuestionSelector : MonoBehaviour
{
    public static QuestionSelector Instance { get; private set; }

    public static readonly Color AimColor = new Color(0.95f, 0.97f, 1f);
    private static readonly Color BadgeColor = StudentHighlight.HandRaisedColor;
    private static readonly Color ThinkingColor = StudentHighlight.FloorColor;
    private static readonly Color AnswerColor = new Color(0.45f, 0.86f, 0.45f); // vuole rispondere alla tua domanda

    // Studente sotto il centro della vista / il mouse / il raggio del controller
    public SmartStudentController Aimed { get; private set; }
    // Il raggio viene dal controller: puntare è un gesto voluto, quindi A dà la parola a chiunque sia puntato
    public bool PointingWithController { get; private set; }
    // Chi mostrare col contorno bianco: lo mostro solo quando mirare ha un effetto chiaro
    public SmartStudentController HighlightAimed { get; private set; }

    private const float BadgeHeight = 0.62f;     // metri sopra la testa
    private const float BadgeAngularSize = 0.045f; // dimensione in proporzione alla distanza (~2.6°)
    private const float RayLength = 6f;

    private StudentHandler handler;
    private TextChat textChat;
    private readonly List<SmartStudentController> students = new List<SmartStudentController>();
    private readonly Dictionary<SmartStudentController, Transform> heads = new Dictionary<SmartStudentController, Transform>();
    private readonly Dictionary<SmartStudentController, TMP_Text> names = new Dictionary<SmartStudentController, TMP_Text>();
    private readonly Dictionary<SmartStudentController, Badge> badges = new Dictionary<SmartStudentController, Badge>();
    private float nextRefresh;
    private LineRenderer ray;
    private static Sprite circleSprite;
    private Image crosshair;
    private static readonly Color CrosshairColor = new Color(1f, 1f, 1f, 0.85f);

    private class Badge
    {
        public GameObject root;
        public SpriteRenderer circle;
        public TextMeshPro label;
    }

    void Awake() { Instance = this; }

    void Start()
    {
        handler = GetComponent<StudentHandler>();
        GameObject chat = GameObject.Find("TextChat");
        if (chat != null) textChat = chat.GetComponent<TextChat>();
    }

    // Tutto in LateUpdate: PlayerController.Update gira la telecamera solo in verticale (yaw 0) e CameraController.LateUpdate
    // le dà la direzione orizzontale. In Update il raggio partiva quindi nella direzione sbagliata e il clic non prendeva
    // nessuno. Con DefaultExecutionOrder(200) questo LateUpdate viene dopo quello della telecamera; StudentHandler
    // (Spazio) e StudentHighlight leggono la mira del frame precedente, che coincide con quella vista a schermo.
    void LateUpdate()
    {
        Aim();
        UpdateBadges();
    }

    private void Aim()
    {
        Aimed = null;
        HighlightAimed = null;
        PointingWithController = false;

        bool presenter = PhotonNetwork.InRoom && Presenter.Instance != null &&
                         Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId;
        Camera cam = Camera.main;
        if (!presenter || cam == null || handler == null)
        {
            ShowRay(false, Vector3.zero, Vector3.zero);
            ShowCrosshair(false);
            return;
        }

        if (Time.unscaledTime >= nextRefresh) RefreshStudents();

        bool cursorFree = Cursor.lockState != CursorLockMode.Locked;
        GetPointer(cam, cursorFree, out Ray pointer, out bool fromController);
        PointingWithController = fromController;
        Aimed = Pick(pointer, out float distance);

        // desktop: contorno solo su chi ha la mano alzata ed è mirato; VR: chiunque sia puntato col controller
        bool queued = Aimed != null && Contains(handler.Queue, Aimed);
        if (Aimed != null && Aimed != handler.FloorHolder && (fromController || queued)) HighlightAimed = Aimed;

        ShowRay(fromController, pointer.origin, pointer.origin + pointer.direction * (Aimed != null ? distance : RayLength));

        bool typing = IsTyping();
        ShowCrosshair(!VRSession.Active && !cursorFree && !typing);
        if (typing) return;

        // 1-9: lo studente con quel numero
        for (int k = 1; k <= 9; k++)
        {
            if ((Input.GetKeyDown(KeyCode.Alpha0 + k) || Input.GetKeyDown(KeyCode.Keypad0 + k)) && k <= handler.Queue.Count)
            {
                handler.GiveFloorTo(handler.Queue[k - 1], "number");
                return;
            }
        }

        // clic: lo studente con la mano alzata che stai mirando (chi non l'ha alzata non viene interrogato)
        if (Input.GetMouseButtonDown(0) && queued && !(cursorFree && PointerOverUI()))
            handler.GiveFloorTo(Aimed, "point");
    }

    // ---------------- mira ----------------

    private void GetPointer(Camera cam, bool cursorFree, out Ray pointer, out bool fromController)
    {
        fromController = false;
        if (VRSession.Active)
        {
            Transform rig = cam.transform.parent;
            if (rig != null && VRInput.RightPointer(out Vector3 pos, out Quaternion rot))
            {
                // le pose del controller sono nello stesso spazio della testa (figlia del rig)
                pointer = new Ray(rig.TransformPoint(pos), rig.rotation * rot * Vector3.forward);
                fromController = true;
                return;
            }
            pointer = new Ray(cam.transform.position, cam.transform.forward); // senza controller: lo sguardo
            return;
        }
        pointer = cursorFree ? cam.ScreenPointToRay(Input.mousePosition)
                             : new Ray(cam.transform.position, cam.transform.forward);
    }

    // Lo studente più vicino al raggio (testa o busto), con una tolleranza che cresce un po' con la distanza
    private SmartStudentController Pick(Ray pointer, out float distance)
    {
        SmartStudentController best = null;
        float bestScore = float.MaxValue;
        distance = 0f;
        foreach (SmartStudentController s in students)
        {
            if (s == null || !heads.TryGetValue(s, out Transform head) || head == null) continue;
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = head.position + Vector3.down * (0.05f + 0.22f * i);
                Vector3 v = p - pointer.origin;
                float t = Vector3.Dot(v, pointer.direction);
                if (t < 0.4f) continue;
                float off = (v - pointer.direction * t).magnitude;
                if (off > 0.22f + t * 0.012f) continue;
                float score = off + t * 0.02f; // a parità di mira vince il più vicino
                if (score < bestScore) { bestScore = score; best = s; distance = t; }
            }
        }
        return best;
    }

    private void RefreshStudents()
    {
        nextRefresh = Time.unscaledTime + 1f;
        students.Clear();
        students.AddRange(FindObjectsByType<SmartStudentController>(FindObjectsSortMode.None));
        foreach (SmartStudentController s in students)
        {
            if (heads.ContainsKey(s)) continue;
            Animator a = s.GetComponent<Animator>();
            Transform head = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
            heads[s] = head != null ? head : s.transform;
            Transform name = s.transform.Find("PlayerOverhead/PlayerName");
            names[s] = name != null ? name.GetComponent<TMP_Text>() : null;
        }
    }

    private void ShowRay(bool show, Vector3 from, Vector3 to)
    {
        if (!show)
        {
            if (ray != null && ray.enabled) ray.enabled = false;
            return;
        }
        if (ray == null)
        {
            ray = new GameObject("QuestionPointerRay").AddComponent<LineRenderer>();
            ray.material = new Material(Shader.Find("Sprites/Default"));
            ray.widthMultiplier = 0.006f;
            ray.positionCount = 2;
            ray.useWorldSpace = true;
            ray.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ray.receiveShadows = false;
            ray.startColor = new Color(1f, 1f, 1f, 0.55f);
            ray.endColor = new Color(1f, 1f, 1f, 0.08f);
        }
        ray.enabled = true;
        ray.SetPosition(0, from);
        ray.SetPosition(1, to);
        Color end = Aimed != null ? new Color(AimColor.r, AimColor.g, AimColor.b, 0.6f) : new Color(1f, 1f, 1f, 0.08f);
        ray.endColor = end;
    }

    // ---------------- mirino ----------------

    // Puntino al centro dello schermo (desktop, cursore bloccato); giallo quando mira uno studente con la mano alzata
    private void ShowCrosshair(bool show)
    {
        if (!show)
        {
            if (crosshair != null && crosshair.enabled) crosshair.enabled = false;
            return;
        }
        if (crosshair == null)
        {
            var canvasGO = new GameObject("QuestionCrosshair");
            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;
            var dotGO = new GameObject("Dot");
            dotGO.transform.SetParent(canvasGO.transform, false);
            crosshair = dotGO.AddComponent<Image>();
            crosshair.sprite = CircleSprite();
            crosshair.raycastTarget = false; // non deve mai bloccare i clic
            RectTransform rt = crosshair.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
        }
        bool onTarget = HighlightAimed != null;
        crosshair.enabled = true;
        crosshair.color = onTarget ? BadgeColor : CrosshairColor;
        crosshair.rectTransform.sizeDelta = Vector2.one * (onTarget ? 16f : 10f);
    }

    // ---------------- numeretti ----------------

    private void UpdateBadges()
    {
        Camera cam = Camera.main;
        bool presenter = PhotonNetwork.InRoom && Presenter.Instance != null &&
                         Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId;

        // chi deve avere il numeretto: le mani alzate in coda, più chi ci sta ripensando ("...")
        var wanted = new Dictionary<SmartStudentController, string>();
        if (presenter && cam != null && handler != null)
        {
            for (int i = 0; i < handler.Queue.Count; i++)
                if (handler.Queue[i] != null) wanted[handler.Queue[i]] = (i + 1).ToString();
            if (handler.IsThinking && handler.FloorHolder != null) wanted[handler.FloorHolder] = "…";
        }

        foreach (var pair in new List<KeyValuePair<SmartStudentController, Badge>>(badges))
        {
            if (pair.Key == null || !wanted.ContainsKey(pair.Key))
            {
                if (pair.Value.root != null) pair.Value.root.SetActive(false);
                if (pair.Key == null) { if (pair.Value.root != null) Destroy(pair.Value.root); badges.Remove(pair.Key); }
            }
        }

        foreach (var pair in wanted)
        {
            SmartStudentController s = pair.Key;
            if (!badges.TryGetValue(s, out Badge b) || b.root == null)
            {
                b = CreateBadge();
                badges[s] = b;
            }
            if (!heads.TryGetValue(s, out Transform head) || head == null) head = s.transform;

            b.root.SetActive(true);
            if (b.label.text != pair.Value) b.label.text = pair.Value;
            bool thinking = pair.Value == "…";
            bool aimed = s == HighlightAimed;
            b.circle.color = aimed ? AimColor : thinking ? ThinkingColor : s.PendingIsAnswer ? AnswerColor : BadgeColor;

            // a sinistra del nome ("② Diego"); se l'etichetta è nascosta, sopra la testa
            Vector3 pos = head.position + Vector3.up * BadgeHeight;
            float dist = Vector3.Distance(cam.transform.position, pos);
            float size = Mathf.Max(0.16f, dist * BadgeAngularSize) * (aimed ? 1.15f : 1f);
            if (names.TryGetValue(s, out TMP_Text name) && name != null && name.enabled && name.isActiveAndEnabled
                && name.textInfo != null && name.textInfo.lineCount > 0)
            {
                // prima riga (il nome in grande), bordo sinistro dei caratteri visibili
                TMP_LineInfo line = name.textInfo.lineInfo[0];
                TMP_CharacterInfo first = name.textInfo.characterInfo[line.firstVisibleCharacterIndex];
                Vector3 left = name.transform.TransformPoint(new Vector3(first.bottomLeft.x, (line.ascender + line.descender) * 0.5f, 0f));
                dist = Vector3.Distance(cam.transform.position, left);
                size = Mathf.Max(0.12f, dist * BadgeAngularSize) * (aimed ? 1.15f : 1f);
                pos = left - cam.transform.right * size * 0.75f;
            }
            b.root.transform.SetPositionAndRotation(pos, cam.transform.rotation);
            b.root.transform.localScale = Vector3.one * size;
        }
    }

    private Badge CreateBadge()
    {
        var b = new Badge { root = new GameObject("QuestionBadge") };

        var circleGO = new GameObject("Circle");
        circleGO.transform.SetParent(b.root.transform, false);
        b.circle = circleGO.AddComponent<SpriteRenderer>();
        b.circle.sprite = CircleSprite();
        b.circle.sortingOrder = 50;
        b.circle.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        b.circle.receiveShadows = false;

        var textGO = new GameObject("Number");
        textGO.transform.SetParent(b.root.transform, false);
        textGO.transform.localPosition = new Vector3(0f, 0.02f, -0.01f);
        b.label = textGO.AddComponent<TextMeshPro>();
        b.label.alignment = TextAlignmentOptions.Center;
        b.label.fontSize = 6f;
        b.label.fontStyle = FontStyles.Bold;
        b.label.color = new Color(0.1f, 0.1f, 0.13f);
        b.label.textWrappingMode = TextWrappingModes.NoWrap;
        b.label.rectTransform.sizeDelta = new Vector2(1f, 1f);
        b.label.sortingOrder = 51;
        return b;
    }

    // Disco con bordo scuro sottile, generato una volta (1 unità di diametro)
    private static Sprite CircleSprite()
    {
        if (circleSprite != null) return circleSprite;
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[n * n];
        float r = n * 0.5f - 1f;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f));
            float alpha = Mathf.Clamp01(r - d + 0.5f);
            float rim = Mathf.Clamp01((d - (r - 7f)) / 2f); // anello scuro di ~6 px
            byte v = (byte)Mathf.Lerp(255f, 60f, rim);
            px[y * n + x] = new Color32(v, v, v, (byte)(alpha * 255f));
        }
        tex.SetPixels32(px);
        tex.Apply();
        circleSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        return circleSprite;
    }

    // ---------------- utilità ----------------

    private static bool Contains(IReadOnlyList<SmartStudentController> list, SmartStudentController s)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == s) return true;
        return false;
    }

    private bool IsTyping()
    {
        if (textChat != null && textChat.isSelected) return true;
        if (Presenter.Instance != null && Presenter.Instance.writerID == PhotonNetwork.LocalPlayer.UserId) return true; // lavagna
        // solo un campo davvero in scrittura: l'input del codice della home resta "selezionato" anche a lezione partita
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null || !selected.activeInHierarchy) return false;
        TMP_InputField tmp = selected.GetComponent<TMP_InputField>();
        if (tmp != null) return tmp.isFocused;
        InputField legacy = selected.GetComponent<InputField>();
        return legacy != null && legacy.isFocused;
    }

    private static bool PointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    void OnDestroy()
    {
        foreach (Badge b in badges.Values) if (b.root != null) Destroy(b.root);
        if (ray != null) Destroy(ray.gameObject);
        if (crosshair != null) Destroy(crosshair.canvas.gameObject);
    }
}
