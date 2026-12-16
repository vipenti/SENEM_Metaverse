using System.Collections.Generic;
using UnityEngine;

// Movimento "da chi parla" aggiunto sopra le animazioni dello studente:
//  - cenni della testa a tempo con la voce (volume dell'AudioSource della domanda)
//  - piccole oscillazioni e inclinazioni della testa mentre parla
//  - sguardo verso il professore (Camera.main, anche in VR) mentre parla o ha la mano alzata
//  - quando ascolta: guarda quasi sempre il professore, ogni tanto la lavagna o gli appunti,
//    e si gira verso il compagno che sta parlando (niente sguardi fissi nel vuoto)
//  - mentre il professore parla annuisce ogni tanto (più spesso se è interessato, e molto se sta
//    parlando proprio con lui)
//  - animazioni leggermente sfasate tra uno studente e l'altro
// I modelli non hanno blendshape né osso della mascella: niente labiale, si muovono solo collo e testa.
// Aggiunto in automatico da SmartStudentController.Start.
[DefaultExecutionOrder(100)] // dopo gli altri LateUpdate: lavora sulla posa già calcolata dall'Animator
public class StudentTalkMotion : MonoBehaviour
{
    // Limiti dello sguardo verso il professore (gradi, rispetto al busto)
    const float MaxYaw = 55f, MaxLookUp = 20f, MaxLookDown = 15f;
    // Cenno massimo sulle sillabe forti e ampiezza delle oscillazioni mentre parla
    const float NodDegrees = 7f, SwayYaw = 5f, SwayTilt = 4f;
    // Parte della rotazione data al collo (il resto alla testa)
    const float NeckShare = 0.4f;
    // Quanto la testa segue il punto guardato mentre ascolta (1 = del tutto, il resto è l'animazione)
    const float ListenLook = 0.9f;
    const float MaxNotesDown = 35f; // guardare gli appunti sul banco

    enum Focus { Professor, Board, Notes }

    static readonly List<StudentTalkMotion> All = new List<StudentTalkMotion>();
    static Renderer board;              // lavagna delle slide (la più grande con BoardController)
    static Transform presenterHead;     // testa dell'avatar di chi presenta (per gli altri client)
    static float nextPresenterLookup;
    static string presenterId;

    Focus focus = Focus.Professor;
    float nextFocusChange;
    Vector3 boardOffset;                // ognuno guarda un punto un po' diverso della lavagna
    Vector3 lookPoint;
    bool lookPointValid;
    SmartStudentController watchedSpeaker, lastSpeaker;

    // Cenni di assenso mentre parla il professore
    static Animator presenterAnimator;
    static StudentHandler handler;
    float nextListenNod;
    float listenNodTime = -1f, listenNodAmp;

    SmartStudentController controller;
    Animator animator;
    Transform neck, head;

    // Per non accumulare rotazioni se un frame l'Animator non riscrive le ossa (es. culling)
    Quaternion neckBase, headBase, neckWritten, headWritten;

    readonly float[] samples = new float[256];
    float envelope, peak = 0.02f, nod, nodVel;
    float talkWeight, lookWeight;
    float seed;

    void Start()
    {
        controller = GetComponent<SmartStudentController>();
        animator = GetComponent<Animator>();
        if (animator != null && animator.isHuman)
        {
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
        }
        if (head == null) head = FindDeep(transform, "mixamorig:Head");
        if (neck == null) neck = FindDeep(transform, "mixamorig:Neck");
        if (head != null) { headBase = headWritten = head.localRotation; }
        if (neck != null) { neckBase = neckWritten = neck.localRotation; }

        seed = Random.value * 100f;
        nextFocusChange = Time.time + Random.Range(0.5f, 4f);
        All.Add(this);

        // Meno "robot": velocità leggermente diversa e idle partito da un punto a caso
        if (animator != null)
        {
            animator.speed = Random.Range(0.92f, 1.08f);
            int idle = Animator.StringToHash("Idle");
            for (int layer = 0; layer < animator.layerCount; layer++)
            {
                if (animator.HasState(layer, idle)) animator.Play(idle, layer, Random.value);
            }
        }
    }

    void OnDestroy()
    {
        All.Remove(this);
    }

    void LateUpdate()
    {
        if (head == null || controller == null) return;
        float dt = Time.deltaTime;

        RestoreBase();

        bool speaking = controller.IsSpeaking;
        talkWeight = Mathf.MoveTowards(talkWeight, speaking ? 1f : 0f, dt / 0.35f);
        // guarda sempre qualcosa: di più mentre parla o ha la mano alzata (il professore)
        float lookTarget = speaking ? 1f : controller.IsHandRaised ? 0.95f : ListenLook;
        lookWeight = Mathf.MoveTowards(lookWeight, lookTarget, dt / 0.6f);

        // Volume della voce (RMS) normalizzato sul picco recente: funziona con qualsiasi TTS
        float level = 0f;
        if (speaking)
        {
            controller.question.GetOutputData(samples, 0);
            float sum = 0f;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            float rms = Mathf.Sqrt(sum / samples.Length);
            peak = Mathf.Max(rms, Mathf.Max(0.02f, peak - dt * 0.05f));
            level = Mathf.Clamp01(rms / peak);
        }
        // sale in fretta sulle sillabe, scende più piano nelle pause
        float rate = level > envelope ? 18f : 6f;
        envelope = Mathf.Lerp(envelope, level, 1f - Mathf.Exp(-rate * dt));
        nod = Mathf.SmoothDamp(nod, envelope * NodDegrees, ref nodVel, 0.08f);

        float wTalk = Smooth(talkWeight), wLook = Smooth(lookWeight);

        float listenNod = ListenNod(speaking, dt);

        // Oscillazioni lente e diverse per ogni studente; anche ascoltando un minimo, così non sembrano statue
        float t = Time.time * 0.5f + seed;
        float swayAmount = 0.3f + 0.7f * wTalk;
        float swayYaw = (Mathf.PerlinNoise(t, 0.3f) - 0.5f) * 2f * SwayYaw * swayAmount;
        float tilt = (Mathf.PerlinNoise(0.7f, t) - 0.5f) * 2f * SwayTilt * swayAmount;

        // Dove guarda: porta la direzione del viso (asse Z della testa, Mixamo) su quel punto, entro i limiti
        // del collo. È assoluto, quindi corregge anche le clip che tengono la testa bassa ("Talking").
        Quaternion look = Quaternion.identity;
        Vector3 target = ChooseLookTarget(speaking, out float maxDown);
        if (!lookPointValid) { lookPoint = target; lookPointValid = true; }
        // il punto guardato si sposta con calma: la testa si gira in ~0.3 s
        lookPoint = Vector3.Lerp(lookPoint, target, 1f - Mathf.Exp(-6f * dt));
        if (wLook > 0.001f)
        {
            Vector3 d = transform.InverseTransformDirection(lookPoint - head.position);
            float rawYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            // punto alle spalle: non si gira a metà, rinuncia
            wLook *= Mathf.InverseLerp(130f, 90f, Mathf.Abs(rawYaw));
            float yaw = Mathf.Clamp(rawYaw, -MaxYaw, MaxYaw);
            float pitch = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -MaxLookUp, maxDown);
            Vector3 desired = transform.TransformDirection(Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward);
            look = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(head.forward, desired), wLook);
        }

        // Cenno (x = giù), oscillazione (y) e inclinazione (z) nello spazio del busto
        Quaternion root = transform.rotation;
        Quaternion talk = root * Quaternion.Euler(nod * wTalk + listenNod, swayYaw, tilt) * Quaternion.Inverse(root);
        Quaternion full = talk * look;

        // Una parte al collo e il resto alla testa (che eredita la rotazione del collo)
        if (neck != null)
        {
            neck.rotation = Quaternion.Slerp(Quaternion.identity, full, NeckShare) * neck.rotation;
            neckWritten = neck.localRotation;
        }
        float headShare = neck != null ? 1f - NeckShare : 1f;
        head.rotation = Quaternion.Slerp(Quaternion.identity, full, headShare) * head.rotation;
        headWritten = head.localRotation;
    }

    // ---------------- attenzione ----------------

    // Il punto da guardare adesso. maxDown: quanto può abbassare la testa (di più per gli appunti)
    Vector3 ChooseLookTarget(bool speaking, out float maxDown)
    {
        maxDown = MaxLookDown;

        // parla o vuole parlare: guarda il professore
        if (speaking || controller.IsHandRaised) return ProfessorPoint();

        // un compagno sta parlando: quasi tutti si girano verso di lui (deciso una volta per battuta)
        SmartStudentController speaker = CurrentSpeaker();
        if (speaker != lastSpeaker)
        {
            lastSpeaker = speaker;
            watchedSpeaker = speaker != null && Random.value < 0.75f ? speaker : null;
        }
        if (watchedSpeaker != null && watchedSpeaker.IsSpeaking)
        {
            Transform h = watchedSpeaker.GetComponent<StudentTalkMotion>()?.head;
            if (h != null) return h.position;
        }

        if (Time.time >= nextFocusChange) PickFocus();
        switch (focus)
        {
            case Focus.Board:
                Renderer b = Board();
                if (b != null) return b.bounds.center + boardOffset;
                break;
            case Focus.Notes:
                maxDown = MaxNotesDown;
                return head.position + transform.forward * 0.55f + Vector3.down * 0.45f;
        }
        return ProfessorPoint();
    }

    // Mentre il professore parla: ogni tanto un doppio cenno col capo (gradi verso il basso, 0 se niente)
    float ListenNod(bool speaking, float dt)
    {
        bool addressed = Handler() != null && handler.FloorHolder == controller; // sta parlando proprio con lui
        bool listening = !speaking && focus != Focus.Notes && ProfessorTalking();
        if (listening && listenNodTime < 0f && Time.time >= nextListenNod)
        {
            float interest = Mathf.Clamp01(((int)controller.interest - 1) / 4f);
            listenNodTime = 0f;
            listenNodAmp = addressed ? Random.Range(8f, 11f) : Random.Range(3.5f, 6.5f);
            nextListenNod = Time.time + (addressed ? Random.Range(1.5f, 3f) : Random.Range(4f, 12f) * Mathf.Lerp(1.6f, 0.7f, interest));
        }
        else if (!listening && Time.time >= nextListenNod)
        {
            nextListenNod = Time.time + Random.Range(1.5f, 7f); // non tutti insieme appena il professore riprende
        }

        if (listenNodTime < 0f) return 0f;
        listenNodTime += dt;
        float u = listenNodTime / 0.75f;
        if (u >= 1f) { listenNodTime = -1f; return 0f; }
        float dip = Mathf.Sin(u * Mathf.PI * 2f);
        return listenNodAmp * dip * dip; // due piccoli cenni
    }

    // Il professore sta parlando al microfono: parametro "IsTalking" del suo avatar (sincronizzato da Photon)
    static bool ProfessorTalking()
    {
        if (Presenter.Instance == null) return false;
        if (Presenter.Instance.presenterID != presenterId) { presenterId = Presenter.Instance.presenterID; presenterHead = null; presenterAnimator = null; }
        if (presenterAnimator == null && Time.time >= nextPresenterLookup)
        {
            nextPresenterLookup = Time.time + 2f;
            foreach (PlayerController p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
            {
                var view = p.GetComponent<Photon.Pun.PhotonView>();
                if (view != null && view.Owner != null && view.Owner.UserId == Presenter.Instance.presenterID)
                    presenterAnimator = p.animatorController;
            }
        }
        return presenterAnimator != null && presenterAnimator.isActiveAndEnabled && presenterAnimator.GetBool("IsTalking");
    }

    static StudentHandler Handler()
    {
        if (handler == null) handler = FindAnyObjectByType<StudentHandler>();
        return handler;
    }

    // Quasi sempre il professore; più interesse e concentrazione = più attenzione. Ogni tanto lavagna o appunti.
    void PickFocus()
    {
        float interest = Mathf.Clamp01(((int)controller.interest - 1) / 4f);     // 0..1
        float shy = 1f - Mathf.Clamp01(((int)controller.personality - 1) / 4f);  // 1 = molto timido
        float focusLevel = controller.Profile.Concentration01;                   // 0..1
        float professor = 0.5f + 0.15f * interest + 0.15f * focusLevel;
        float boardP = 0.25f;
        float notes = 0.06f + 0.08f * shy + 0.08f * (1f - focusLevel);
        float r = Random.value * (professor + boardP + notes);

        if (r < professor) { focus = Focus.Professor; nextFocusChange = Time.time + Random.Range(3f, 9f); }
        else if (r < professor + boardP)
        {
            focus = Focus.Board;
            boardOffset = new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(-0.6f, 0.8f), 0f);
            nextFocusChange = Time.time + Random.Range(1.5f, 4f);
        }
        else { focus = Focus.Notes; nextFocusChange = Time.time + Random.Range(1f, 2.5f); }
    }

    static SmartStudentController CurrentSpeaker()
    {
        foreach (StudentTalkMotion m in All)
            if (m != null && m.controller != null && m.controller.IsSpeaking) return m.controller;
        return null;
    }

    // Testa di chi presenta: per lui la sua camera (precisa anche in VR), per gli altri il suo avatar
    static Vector3 ProfessorPoint()
    {
        bool iAmPresenter = Presenter.Instance != null && Photon.Pun.PhotonNetwork.LocalPlayer != null &&
                            Presenter.Instance.presenterID == Photon.Pun.PhotonNetwork.LocalPlayer.UserId;
        Camera cam = Camera.main;
        if (!iAmPresenter && Presenter.Instance != null)
        {
            if (Presenter.Instance.presenterID != presenterId) { presenterId = Presenter.Instance.presenterID; presenterHead = null; presenterAnimator = null; }
            if (presenterHead == null && Time.time >= nextPresenterLookup)
            {
                nextPresenterLookup = Time.time + 2f;
                foreach (PlayerController p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
                {
                    var view = p.GetComponent<Photon.Pun.PhotonView>();
                    if (view == null || view.Owner == null || view.Owner.UserId != Presenter.Instance.presenterID) continue;
                    Animator a = p.GetComponent<Animator>();
                    presenterHead = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : p.transform;
                }
            }
            if (presenterHead != null) return presenterHead.position;
        }
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    static Renderer Board()
    {
        if (board != null) return board;
        float best = 0f;
        foreach (BoardController b in FindObjectsByType<BoardController>(FindObjectsSortMode.None))
        {
            Renderer r = b.GetComponent<Renderer>();
            if (r != null && r.bounds.size.sqrMagnitude > best) { best = r.bounds.size.sqrMagnitude; board = r; }
        }
        return board;
    }

    // Se l'Animator ha scritto una posa nuova la prendo come base, altrimenti riparto dalla vecchia
    void RestoreBase()
    {
        if (head.localRotation == headWritten) head.localRotation = headBase;
        else headBase = head.localRotation;
        headWritten = headBase;

        if (neck == null) return;
        if (neck.localRotation == neckWritten) neck.localRotation = neckBase;
        else neckBase = neck.localRotation;
        neckWritten = neckBase;
    }

    static float Smooth(float x) => x * x * (3f - 2f * x);

    static Transform FindDeep(Transform parent, string name)
    {
        foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == name) return t;
        }
        return null;
    }
}
