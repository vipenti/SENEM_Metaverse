using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR;

// Lavagna su cui si scrive davvero, in VR (si aggiunge da sola alla WhiteBoard).
//   controller destro  pennarello: si scrive appoggiando la punta alla lavagna
//   controller sinistro cancellino: si cancella appoggiandolo e strofinando
//   grilletto sinistro tenuto 1 s: cancella tutta la lavagna
// I tratti arrivano agli altri client via Photon (anche a chi entra dopo). Quando il professore smette di scrivere
// per un momento, la foto della lavagna va al server (POST /v2/board): gli studenti la "vedono" quando lui la nomina
// ("guardate la lavagna"). Ogni foto viene salvata anche in Logs/Whiteboard per l'esperimento.
// Senza visore non cambia niente: chi è su desktop vede i tratti ma non scrive.
[RequireComponent(typeof(PhotonView))]
public class VRWhiteboard : MonoBehaviourPun
{
    private const int TexW = 1024, TexH = 512;
    private const int PenRadius = 3, EraserRadius = 22;
    private const float TipLength = 0.07f;          // dalla posa del controller alla "punta"
    private const float TouchFront = 0.025f, TouchBehind = 0.06f, Release = 0.04f;
    private const float UploadIdle = 1.5f, ClearHold = 1f, SendEvery = 0.1f;
    private static readonly Color32 Ink = new Color32(20, 30, 90, 255);
    private static readonly Color32 Clear = new Color32(0, 0, 0, 0);

    private Texture2D tex;
    private Color32[] pixels;
    private Transform surface;
    private Vector3 normal;          // verso la stanza
    private bool dirty, changedSinceUpload, everDrawn;
    private float lastStroke, clearHeldSince = -1f, nextSend;

    private bool penDown, eraserDown;
    private Vector2Int lastPen, lastEraser;
    private readonly List<int> outPen = new List<int>(), outEraser = new List<int>();
    private Transform tipMarker;

    private void Start()
    {
        photonView.RefreshRpcMonoBehaviourCache(); // aggiunta a runtime: Photon deve vedere le RPC di questo componente
        BuildSurface();
    }

    // ---------------- superficie ----------------

    private void BuildSurface()
    {
        RectTransform area = null;
        foreach (RectTransform rt in GetComponentsInChildren<RectTransform>(true))
            if (rt.name == "BoardCanvas") area = rt;
        Renderer board = GetComponentInChildren<MeshRenderer>(true);
        if (area == null)
        {
            Debug.LogWarning("[VRWhiteboard] BoardCanvas non trovato: lavagna disegnabile disattivata");
            enabled = false;
            return;
        }

        var c = new Vector3[4];
        area.GetWorldCorners(c); // 0 basso-sx, 1 alto-sx, 2 alto-dx, 3 basso-dx
        Vector3 center = (c[0] + c[2]) * 0.5f;
        Vector3 right = c[3] - c[0], up = c[1] - c[0];
        Vector3 f = area.forward;
        // la faccia scrivibile è quella lontana dal corpo della lavagna
        normal = board != null && Vector3.Dot(center - board.bounds.center, f) < 0f ? -f : f;

        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(quad.GetComponent<Collider>());
        quad.name = "DrawSurface";
        surface = quad.transform;
        surface.SetParent(transform, true);
        surface.position = center + normal * 0.004f;
        surface.rotation = Quaternion.LookRotation(-normal, up.normalized);
        // la X locale del quad deve coincidere con la destra della lavagna vista dalla stanza
        float sx = Vector3.Dot(surface.right, right.normalized) < 0f ? -1f : 1f;
        SetWorldScale(surface, new Vector3(right.magnitude * sx, up.magnitude, 1f));

        tex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        pixels = new Color32[TexW * TexH];
        tex.SetPixels32(pixels);
        tex.Apply();
        var mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        Renderer r = quad.GetComponent<Renderer>();
        r.material = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    private static void SetWorldScale(Transform t, Vector3 world)
    {
        Vector3 p = t.parent != null ? t.parent.lossyScale : Vector3.one;
        t.localScale = new Vector3(world.x / p.x, world.y / p.y, world.z / p.z);
    }

    // ---------------- input ----------------

    private void Update()
    {
        if (tex == null) return;
        if (VRSession.Active && Camera.main != null && Camera.main.transform.parent != null)
        {
            Transform rig = Camera.main.transform.parent;
            Tool(rig, true, ref penDown, ref lastPen, outPen, PenRadius, Ink);
            Tool(rig, false, ref eraserDown, ref lastEraser, outEraser, EraserRadius, Clear);
            HoldToClear();
        }
        else if (tipMarker != null) tipMarker.gameObject.SetActive(false);

        if (Time.unscaledTime >= nextSend) Flush();
        if (dirty) { tex.SetPixels32(pixels); tex.Apply(false); dirty = false; }
        if (changedSinceUpload && !penDown && !eraserDown && Time.unscaledTime - lastStroke > UploadIdle)
        {
            changedSinceUpload = false;
            StartCoroutine(Upload(everDrawn));
        }
    }

    private void Tool(Transform rig, bool right, ref bool down, ref Vector2Int last, List<int> outbox, int radius, Color32 color)
    {
        if (!VRInput.HandPose(right, out Vector3 pos, out Quaternion rot))
        {
            down = false;
            if (right && tipMarker != null) tipMarker.gameObject.SetActive(false);
            return;
        }
        Quaternion worldRot = rig.rotation * rot;
        Vector3 tip = rig.TransformPoint(pos) + worldRot * Vector3.forward * TipLength;
        float d = Vector3.Dot(tip - surface.position, normal);
        Vector3 local = surface.InverseTransformPoint(tip);
        float u = local.x + 0.5f, v = local.y + 0.5f;
        bool inside = u >= 0f && u <= 1f && v >= 0f && v <= 1f;
        bool touching = inside && d > -TouchBehind && d < (down ? Release : TouchFront);

        if (right) ShowTip(tip, inside && d < 0.5f && d > -TouchBehind);

        if (!touching)
        {
            if (down) outbox.Add(-1); // fine tratto
            down = false;
            return;
        }
        var p = new Vector2Int(Mathf.Clamp((int)(u * TexW), 0, TexW - 1), Mathf.Clamp((int)(v * TexH), 0, TexH - 1));
        if (!down) { last = p; outbox.Add(-1); }
        if (!down || p != last)
        {
            Segment(last, p, radius, color);
            outbox.Add(p.x | (p.y << 16));
            last = p;
            lastStroke = Time.unscaledTime;
            changedSinceUpload = true;
            if (color.a > 0) everDrawn = true;
            Haptic(right ? XRNode.RightHand : XRNode.LeftHand);
        }
        down = true;
    }

    private void HoldToClear()
    {
        if (!VRInput.LeftTriggerHeld) { clearHeldSince = -1f; return; }
        if (clearHeldSince < 0f) clearHeldSince = Time.unscaledTime;
        else if (Time.unscaledTime - clearHeldSince > ClearHold)
        {
            clearHeldSince = float.MaxValue; // una volta sola finché non si rilascia
            Flush();
            photonView.RPC(nameof(ClearBoardRpc), RpcTarget.AllBuffered);
            Logger.Instance.LogInfo("Lavagna cancellata");
        }
    }

    private void ShowTip(Vector3 at, bool show)
    {
        if (tipMarker == null)
        {
            GameObject s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(s.GetComponent<Collider>());
            s.name = "PenTip";
            s.transform.localScale = Vector3.one * 0.012f;
            var m = new Material(Shader.Find("Sprites/Default")) { color = Ink };
            s.GetComponent<Renderer>().material = m;
            tipMarker = s.transform;
        }
        tipMarker.gameObject.SetActive(show);
        if (show) tipMarker.position = at;
    }

    private static void Haptic(XRNode node)
    {
        InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        if (dev.isValid) dev.SendHapticImpulse(0, 0.12f, 0.02f);
    }

    // ---------------- disegno ----------------

    private void Segment(Vector2Int a, Vector2Int b, int radius, Color32 color)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2Int.Distance(a, b)));
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            Dot(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)), radius, color);
        }
        dirty = true;
    }

    private void Dot(int cx, int cy, int r, Color32 color)
    {
        int r2 = r * r;
        for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(TexH - 1, cy + r); y++)
            for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(TexW - 1, cx + r); x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r2) pixels[y * TexW + x] = color;
    }

    // tratti codificati come x | y<<16; -1 = alza la penna
    private void Replay(int[] pts, int radius, Color32 color)
    {
        bool has = false;
        Vector2Int last = default;
        foreach (int k in pts)
        {
            if (k < 0) { has = false; continue; }
            var p = new Vector2Int(k & 0xFFFF, k >> 16);
            Segment(has ? last : p, p, radius, color);
            last = p;
            has = true;
        }
    }

    // ---------------- rete ----------------

    private void Flush()
    {
        nextSend = Time.unscaledTime + SendEvery;
        if (!PhotonNetwork.InRoom) { outPen.Clear(); outEraser.Clear(); return; }
        Send(outPen, false, penDown, lastPen);
        Send(outEraser, true, eraserDown, lastEraser);
    }

    private void Send(List<int> box, bool eraser, bool stillDown, Vector2Int last)
    {
        if (box.Count == 0 || (box.Count == 1 && box[0] < 0)) { box.Clear(); return; }
        photonView.RPC(nameof(StrokeRpc), RpcTarget.OthersBuffered, box.ToArray(), eraser);
        box.Clear();
        if (stillDown) box.Add(last.x | (last.y << 16)); // il prossimo pacchetto riparte da qui
    }

    [PunRPC]
    public void StrokeRpc(int[] pts, bool eraser)
    {
        if (tex == null) return;
        Replay(pts, eraser ? EraserRadius : PenRadius, eraser ? Clear : Ink);
    }

    [PunRPC]
    public void ClearBoardRpc()
    {
        if (pixels == null) return;
        Array.Clear(pixels, 0, pixels.Length);
        dirty = true;
        if (VRSession.Active) // chi ha cancellato avvisa il server: la lavagna è vuota
        {
            everDrawn = false;
            changedSinceUpload = false;
            StartCoroutine(Upload(false));
        }
    }

    // ---------------- foto per il server ----------------

    private IEnumerator Upload(bool withImage)
    {
        string b64 = "";
        if (withImage)
        {
            // inchiostro su fondo bianco, come la si vede in aula
            var flat = new Color32[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) flat[i] = pixels[i].a > 0 ? pixels[i] : new Color32(255, 255, 255, 255);
            var snap = new Texture2D(TexW, TexH, TextureFormat.RGB24, false);
            snap.SetPixels32(flat);
            snap.Apply(false);
            byte[] png = snap.EncodeToPNG();
            Destroy(snap);
            b64 = Convert.ToBase64String(png);
            SaveForLog(png);
        }
        using UnityWebRequest req = SimlearnBackend.PostJson("/v2/board",
            $"{{\"session_id\":\"{SimlearnBackend.SessionId}\",\"image\":\"{b64}\"}}");
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
            Debug.LogWarning($"[VRWhiteboard] foto non inviata: {req.responseCode} {req.error}");
    }

    private static void SaveForLog(byte[] png)
    {
        try
        {
            string dir = System.IO.Path.Combine(Application.dataPath, "..", "Logs", "Whiteboard");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                $"board_{SimlearnBackend.SessionId}_{DateTime.Now:yyyy-MM-dd_HH.mm.ss}.png"), png);
        }
        catch (Exception e) { Debug.LogWarning("[VRWhiteboard] foto non salvata: " + e.Message); }
    }
}
