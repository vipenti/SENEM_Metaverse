using UnityEngine;
using UnityEngine.InputSystem;

// Comandi dei controller VR (binding per "usage", funzionano con Quest, Index, Vive, WMR).
//   stick sinistro   cammina            stick destro   gira a scatti
//   grilletto destro microfono on/off   (= Tab)
//   A                domanda successiva (= Spazio); se punti uno studente col controller destro, dai la parola a lui
//   B                chiude lo scambio  (= Q)
//   X                siediti / alzati   (= C)
//   Y                ricentra la vista
//   grip sx / dx     slide prec. / succ. (= frecce)
//   lavagna (VRWhiteboard): punta del controller dx = pennarello, controller sx = cancellino,
//                    grilletto sinistro tenuto 1 s = cancella tutto
// Tutto e' sempre "false" se il VR non e' attivo, quindi gli script desktop non cambiano.
public static class VRInput
{
    private static InputAction move, turn, mic, nextQuestion, closeFloor, sit, recenter, prevSlide, nextSlide, leftTrigger;
    private static InputAction rightPosition, rightRotation, leftPosition, leftRotation;
    private static bool created;

    private static void Ensure()
    {
        if (created) return;
        created = true;
        move = Vec2("<XRController>{LeftHand}/{Primary2DAxis}");
        turn = Vec2("<XRController>{RightHand}/{Primary2DAxis}");
        mic = Button("<XRController>{RightHand}/{TriggerButton}");
        nextQuestion = Button("<XRController>{RightHand}/{PrimaryButton}");
        closeFloor = Button("<XRController>{RightHand}/{SecondaryButton}");
        sit = Button("<XRController>{LeftHand}/{PrimaryButton}");
        recenter = Button("<XRController>{LeftHand}/{SecondaryButton}");
        prevSlide = Button("<XRController>{LeftHand}/{GripButton}");
        nextSlide = Button("<XRController>{RightHand}/{GripButton}");
        leftTrigger = Button("<XRController>{LeftHand}/{TriggerButton}");
        rightPosition = Value("<XRController>{RightHand}/devicePosition", "Vector3");
        rightRotation = Value("<XRController>{RightHand}/deviceRotation", "Quaternion");
        leftPosition = Value("<XRController>{LeftHand}/devicePosition", "Vector3");
        leftRotation = Value("<XRController>{LeftHand}/deviceRotation", "Quaternion");
    }

    private static InputAction Vec2(string path)
    {
        var a = new InputAction(type: InputActionType.Value, binding: path, expectedControlType: "Vector2");
        a.Enable();
        return a;
    }

    private static InputAction Value(string path, string controlType)
    {
        var a = new InputAction(type: InputActionType.Value, binding: path, expectedControlType: controlType);
        a.Enable();
        return a;
    }

    // Posa del controller destro nello spazio di tracking (lo stesso della testa, figlia del rig). false se non tracciato.
    public static bool RightPointer(out Vector3 position, out Quaternion rotation) => HandPose(true, out position, out rotation);

    // Posa di un controller (destro o sinistro) nello spazio di tracking. false se non tracciato.
    public static bool HandPose(bool right, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!VRSession.Active) return false;
        Ensure();
        InputAction pos = right ? rightPosition : leftPosition;
        InputAction rot = right ? rightRotation : leftRotation;
        if (rot.activeControl == null) return false;
        Quaternion q = rot.ReadValue<Quaternion>();
        if (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w < 0.5f) return false;
        position = pos.ReadValue<Vector3>();
        rotation = q;
        return true;
    }

    private static InputAction Button(string path)
    {
        var a = new InputAction(type: InputActionType.Button, binding: path);
        a.Enable();
        return a;
    }

    private static bool Pressed(ref InputAction a)
    {
        if (!VRSession.Active) return false;
        Ensure();
        return a.WasPressedThisFrame();
    }

    public static Vector2 Move { get { if (!VRSession.Active) return Vector2.zero; Ensure(); return move.ReadValue<Vector2>(); } }
    public static Vector2 Turn { get { if (!VRSession.Active) return Vector2.zero; Ensure(); return turn.ReadValue<Vector2>(); } }

    public static bool ToggleMic => Pressed(ref mic);
    public static bool LeftTriggerHeld { get { if (!VRSession.Active) return false; Ensure(); return leftTrigger.IsPressed(); } }
    public static bool NextQuestion => Pressed(ref nextQuestion);
    public static bool CloseFloor => Pressed(ref closeFloor);
    public static bool Sit => Pressed(ref sit);
    public static bool Recenter => Pressed(ref recenter);
    public static bool PrevSlide => Pressed(ref prevSlide);
    public static bool NextSlide => Pressed(ref nextSlide);
}
