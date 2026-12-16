using Photon.Pun;
using UnityEngine;

// Mani dell'avatar sui controller VR.
// Chi è in VR legge la posa dei due controller; le mani del suo avatar ci vanno sopra con l'IK di Unity
// (livello "Upper Body", che ha l'IK Pass) e poi vengono orientate come i controller. Le pose viaggiano
// sulla PhotonView del giocatore (questo componente è tra gli ObservedComponents del prefab Player),
// così anche gli altri vedono le tue mani muoversi. Senza VR, o con un controller non tracciato,
// quella mano resta all'animazione normale.
[RequireComponent(typeof(Animator))]
public class AvatarHandIK : MonoBehaviourPun, IPunObservable
{
    // Il pugno che stringe il controller: le dita puntano un po' in giù rispetto al controller
    private const float GripPitch = 35f;
    // Dalla posa del controller (centro dell'impugnatura) al polso
    private const float WristBack = 0.07f;
    private const float FadeTime = 0.25f;     // entrata/uscita morbida dell'IK
    private const float RemoteSmoothing = 18f;
    private const float HintWeight = 0.6f;

    private class Hand
    {
        public bool right;
        public AvatarIKGoal goal;
        public AvatarIKHint hint;
        public Transform bone;
        public Quaternion boneFromGrip;   // rotazione del controller -> rotazione dell'osso della mano
        public bool valid;                // c'è una posa (locale o ricevuta)
        public Vector3 localPos;          // posa del polso nello spazio dell'avatar (radice)
        public Quaternion localRot;
        public Vector3 targetPos;         // per i giocatori remoti: ultima posa ricevuta
        public Quaternion targetRot = Quaternion.identity;
        public float weight;
    }

    private Animator animator;
    // Il modello (PlayerMesh) è spostato rispetto alla radice dove sta l'Animator (y = -0.75): l'IK di Unity
    // ragiona come se il corpo fosse alla radice, quindi i bersagli vanno spostati della stessa differenza
    private Transform meshRoot;
    private readonly Hand left = new Hand { right = false, goal = AvatarIKGoal.LeftHand, hint = AvatarIKHint.LeftElbow };
    private readonly Hand right = new Hand { right = true, goal = AvatarIKGoal.RightHand, hint = AvatarIKHint.RightElbow };

    void Awake()
    {
        animator = GetComponent<Animator>();

        // Come per gli studenti: il prefab ha un secondo Animator su "PlayerMesh" che muove le stesse ossa
        // con il suo idle e può sovrascrivere sia i comandi di PlayerController sia l'IK. Comanda solo questo.
        foreach (Animator other in GetComponentsInChildren<Animator>(true))
            if (other != animator) other.enabled = false;

        Transform hips = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        meshRoot = hips;
        while (meshRoot != null && meshRoot.parent != transform) meshRoot = meshRoot.parent;

        Setup(left, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftThumbProximal);
        Setup(right, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightThumbProximal);
    }

    // Ricava dagli assi della mano del modello come orientarla: dita lungo il controller (un po' in giù),
    // pollice verso l'alto del controller
    private void Setup(Hand h, HumanBodyBones handBone, HumanBodyBones middle, HumanBodyBones thumb)
    {
        if (animator == null || !animator.isHuman) return;
        h.bone = animator.GetBoneTransform(handBone);
        Transform m = animator.GetBoneTransform(middle);
        Transform t = animator.GetBoneTransform(thumb);
        if (h.bone == null || m == null || t == null) { h.bone = null; return; }

        Vector3 fingers = h.bone.InverseTransformPoint(m.position).normalized;
        Vector3 thumbDir = h.bone.InverseTransformPoint(t.position).normalized;
        // base della mano nello spazio dell'osso: avanti = dita, su = verso il pollice
        Quaternion handBasis = Quaternion.LookRotation(fingers, thumbDir);
        // stessa base nello spazio del controller: avanti = dita (inclinate in giù), su = in alto
        Quaternion gripBasis = Quaternion.Euler(GripPitch, 0f, 0f);
        h.boneFromGrip = gripBasis * Quaternion.Inverse(handBasis);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (photonView.IsMine)
        {
            ReadController(left);
            ReadController(right);
        }
        else
        {
            Follow(left, dt);
            Follow(right, dt);
        }
        left.weight = Mathf.MoveTowards(left.weight, left.valid ? 1f : 0f, dt / FadeTime);
        right.weight = Mathf.MoveTowards(right.weight, right.valid ? 1f : 0f, dt / FadeTime);
    }

#if UNITY_EDITOR
    // Solo nell'editor, per provare senza visore: pose finte dei controller (spazio del mondo)
    public static bool debugFakeControllers;
    public static Vector3 debugLeftPos, debugRightPos;
    public static Quaternion debugLeftRot = Quaternion.identity, debugRightRot = Quaternion.identity;

    // l'editor può tenere le statiche tra un Play e l'altro: le prove non devono restare accese
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDebug() { debugFakeControllers = false; }
#endif

    // Posa del controller nel mondo: il tracking (spazio del rig, come la testa) portato nel mondo
    private static bool ControllerPose(bool right, out Vector3 gripPos, out Quaternion gripRot)
    {
        gripPos = Vector3.zero;
        gripRot = Quaternion.identity;
#if UNITY_EDITOR
        if (debugFakeControllers)
        {
            gripPos = right ? debugRightPos : debugLeftPos;
            gripRot = right ? debugRightRot : debugLeftRot;
            return true;
        }
#endif
        if (!VRSession.Active) return false;
        Camera cam = Camera.main;
        Transform rig = cam != null ? cam.transform.parent : null;
        if (rig == null || !VRInput.HandPose(right, out Vector3 pos, out Quaternion rot)) return false;
        gripPos = rig.TransformPoint(pos);
        gripRot = rig.rotation * rot;
        return true;
    }

    private void ReadController(Hand h)
    {
        h.valid = false;
        if (h.bone == null || !ControllerPose(h.right, out Vector3 gripPos, out Quaternion grip)) return;

        Quaternion handRot = grip * h.boneFromGrip;
        Vector3 fingersWorld = grip * Quaternion.Euler(GripPitch, 0f, 0f) * Vector3.forward;
        Vector3 wrist = gripPos - fingersWorld * WristBack;

        h.localPos = transform.InverseTransformPoint(wrist);
        h.localRot = Quaternion.Inverse(transform.rotation) * handRot;
        h.valid = true;
    }

    private void Follow(Hand h, float dt)
    {
        if (!h.valid) return;
        float k = 1f - Mathf.Exp(-RemoteSmoothing * dt);
        h.localPos = Vector3.Lerp(h.localPos, h.targetPos, k);
        h.localRot = Quaternion.Slerp(h.localRot, h.targetRot, k);
    }

    // Braccia: il polso va sul controller, il gomito verso il basso e un po' in fuori
    void OnAnimatorIK(int layerIndex)
    {
        ApplyIK(left);
        ApplyIK(right);
    }

    private void ApplyIK(Hand h)
    {
        if (h.weight <= 0f || h.bone == null) return;
        Vector3 offset = meshRoot != null ? transform.position - meshRoot.position : Vector3.zero;
        Vector3 wrist = transform.TransformPoint(h.localPos);
        animator.SetIKPositionWeight(h.goal, h.weight);
        animator.SetIKPosition(h.goal, wrist + offset);

        Transform shoulder = animator.GetBoneTransform(h.right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
        if (shoulder != null)
        {
            Vector3 elbow = (shoulder.position + wrist) * 0.5f - transform.up * 0.25f
                            + transform.right * (h.right ? 0.2f : -0.2f) - transform.forward * 0.05f;
            animator.SetIKHintPositionWeight(h.hint, HintWeight * h.weight);
            animator.SetIKHintPosition(h.hint, elbow + offset);
        }
    }

    // Orientamento delle mani: dopo animazione e IK, direttamente sull'osso (il polso resta dov'è)
    void LateUpdate()
    {
        Orient(left);
        Orient(right);
    }

    private void Orient(Hand h)
    {
        if (h.weight <= 0f || h.bone == null) return;
        h.bone.rotation = Quaternion.Slerp(h.bone.rotation, transform.rotation * h.localRot, h.weight);
    }

    // ---------------- rete ----------------

    public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
    {
        if (stream.IsWriting)
        {
            byte flags = (byte)((left.valid ? 1 : 0) | (right.valid ? 2 : 0));
            stream.SendNext(flags);
            if (left.valid) { stream.SendNext(left.localPos); stream.SendNext(left.localRot); }
            if (right.valid) { stream.SendNext(right.localPos); stream.SendNext(right.localRot); }
        }
        else
        {
            byte flags = (byte)stream.ReceiveNext();
            Receive(left, (flags & 1) != 0, stream);
            Receive(right, (flags & 2) != 0, stream);
        }
    }

    private static void Receive(Hand h, bool valid, PhotonStream stream)
    {
        if (valid)
        {
            h.targetPos = (Vector3)stream.ReceiveNext();
            h.targetRot = (Quaternion)stream.ReceiveNext();
            if (!h.valid) { h.localPos = h.targetPos; h.localRot = h.targetRot; } // prima posa: niente scivolata
        }
        h.valid = valid;
    }
}
