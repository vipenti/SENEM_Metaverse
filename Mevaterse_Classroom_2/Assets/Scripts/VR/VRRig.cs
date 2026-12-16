using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;

// Trasforma il giocatore locale in un giocatore VR:
//  - la Main Camera passa sotto un "VR Rig" con TrackedPoseDriver (testa del visore)
//  - il rig segue il corpo; se ti sposti fisicamente nella stanza il corpo ti segue (con le collisioni)
//  - il corpo guarda dove guarda la testa; lo stick destro gira a scatti
//  - le UI a schermo diventano pannelli davanti agli occhi
// Viene aggiunto da ConnectToServer solo se il visore si e' acceso.
public class VRRig : MonoBehaviour
{
    public static VRRig Instance { get; private set; }

    private const float eyeHeight = 0.8f;   // come CameraController (target + 0.8)
    private const float snapAngle = 30f;
    private const float hudDistance = 0.9f;
    private const float hudScale = 0.00045f; // 1920 px -> ~0.86 m

    private Transform rig;
    private Transform cam;
    private Transform cameraParent;
    private CharacterController body;
    private CameraController desktopCamera;
    private float yaw;
    private bool turnArmed = true;
    private float nextCanvasCheck;

    // Direzione dello sguardo sul piano orizzontale (usata da PlayerController per orientare il corpo)
    public float HeadYaw => cam != null ? cam.eulerAngles.y : transform.eulerAngles.y;

    private void Start()
    {
        Instance = this;
        body = GetComponent<CharacterController>();

        Camera mainCam = Camera.main;
        if (mainCam == null) { Debug.LogError("[VR] Main Camera non trovata"); enabled = false; return; }
        cam = mainCam.transform;

        desktopCamera = cam.GetComponent<CameraController>();
        if (desktopCamera != null) desktopCamera.enabled = false;

        cameraParent = cam.parent;
        yaw = transform.eulerAngles.y;
        rig = new GameObject("VR Rig").transform;
        rig.SetPositionAndRotation(transform.position + Vector3.up * eyeHeight, Quaternion.Euler(0, yaw, 0));
        cam.SetParent(rig, false);
        cam.localPosition = Vector3.zero;
        cam.localRotation = Quaternion.identity;
        mainCam.nearClipPlane = 0.05f;

        var tpd = cam.GetComponent<TrackedPoseDriver>();
        if (tpd == null) tpd = cam.gameObject.AddComponent<TrackedPoseDriver>();
        tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        tpd.positionInput = new InputActionProperty(new InputAction("HeadPosition", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3"));
        tpd.rotationInput = new InputActionProperty(new InputAction("HeadRotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion"));
        tpd.enabled = false; tpd.enabled = true; // riaggancia le azioni appena assegnate

        ConvertCanvases();
        Logger.Instance.LogInfo("<color=#7FD1FF>VR: stick sx cammina, stick dx gira, grilletto dx microfono, " +
                                "A domanda (punta uno studente col controller per sceglierlo), B chiude scambio, X siediti, Y ricentra, grip slide</color>");
    }

    private void LateUpdate()
    {
        if (cam == null || !VRSession.Active) return;

        if (VRInput.Recenter) VRSession.Recenter();

        if (Time.unscaledTime >= nextCanvasCheck)
        {
            nextCanvasCheck = Time.unscaledTime + 1f;
            ConvertCanvases();
        }

        // giro a scatti
        float tx = VRInput.Turn.x;
        if (turnArmed && Mathf.Abs(tx) > 0.7f) { yaw += Mathf.Sign(tx) * snapAngle; turnArmed = false; }
        else if (Mathf.Abs(tx) < 0.3f) turnArmed = true;
        rig.rotation = Quaternion.Euler(0, yaw, 0);

        // spostamento fisico della testa nella stanza -> sposta il corpo (rispettando le pareti)
        Vector3 headOffset = rig.rotation * new Vector3(cam.localPosition.x, 0, cam.localPosition.z);
        Vector3 headWorld = rig.position + headOffset;
        Vector3 drift = new Vector3(headWorld.x - transform.position.x, 0, headWorld.z - transform.position.z);
        if (body != null && body.enabled && drift.sqrMagnitude > 0.0001f && drift.sqrMagnitude < 1f)
            body.Move(drift);

        // il rig si rimette in modo che la testa stia sul corpo
        rig.position = transform.position + Vector3.up * eyeHeight - headOffset;
    }

    // Le canvas a schermo non si vedono nel visore: diventano pannelli davanti agli occhi.
    // Controllo periodico (e non coroutine: il player viene disattivato/riattivato quando si siede)
    private void ConvertCanvases()
    {
        {
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!c.isRootCanvas || c.renderMode == RenderMode.WorldSpace) continue;
                RectTransform rt = (RectTransform)c.transform;
                converted.Add(new ConvertedCanvas { canvas = c, mode = c.renderMode, parent = rt.parent });
                c.renderMode = RenderMode.WorldSpace;
                c.worldCamera = cam.GetComponent<Camera>();
                rt.SetParent(cam, false);
                rt.sizeDelta = new Vector2(1920, 1080);
                rt.localPosition = new Vector3(0, -0.05f, hudDistance);
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one * hudScale;
            }
        }
    }

    private struct ConvertedCanvas
    {
        public Canvas canvas;
        public RenderMode mode;
        public Transform parent;
    }
    private readonly System.Collections.Generic.List<ConvertedCanvas> converted = new System.Collections.Generic.List<ConvertedCanvas>();

    // Uscendo dalla stanza (il giocatore viene distrutto) si torna al desktop: menu, camera e UI come prima
    private void OnDestroy()
    {
        if (Instance == this) Instance = null;

        foreach (var cc in converted)
        {
            if (cc.canvas == null) continue;
            cc.canvas.transform.SetParent(cc.parent, false);
            cc.canvas.renderMode = cc.mode;
            cc.canvas.transform.localScale = Vector3.one;
        }
        converted.Clear();

        if (cam != null && rig != null && cam.parent == rig)
        {
            cam.SetParent(cameraParent, true);
            var tpd = cam.GetComponent<TrackedPoseDriver>();
            if (tpd != null) Destroy(tpd);
        }
        if (desktopCamera != null) desktopCamera.enabled = true;
        if (rig != null) Destroy(rig.gameObject);
        VRSession.Stop();
    }
}
