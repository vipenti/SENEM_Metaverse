using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Contorno colorato, al massimo su due studenti (chi ha la parola e chi stai mirando):
//   azzurro = ha la parola
//   giallo  = ha la mano alzata e lo stai mirando: clic o Spazio gli danno la parola (QuestionSelector)
//   bianco  = in VR, lo stai puntando col controller senza che abbia la mano alzata
// Chi ha la mano alzata ma non è mirato non ha contorno: si riconosce dalla mano e dal numeretto.
// Duplica le mesh visibili dello studente con il materiale SENEM/Outline (Resources/Shaders).
// I duplicati usano le stesse ossa, quindi seguono le animazioni; vengono creati solo la prima
// volta che servono e poi accesi/spenti. Aggiunto da SmartStudentController.Start.
[RequireComponent(typeof(SmartStudentController))]
public class StudentHighlight : MonoBehaviour
{
    public static readonly Color HandRaisedColor = new Color(1f, 0.78f, 0.15f);
    public static readonly Color FloorColor = new Color(0.35f, 0.8f, 1f);

    private const float BaseWidth = 1.2f;   // pixel
    private const float PulseWidth = 0.6f;  // pixel in più al massimo della pulsazione
    private static readonly int ColorId = Shader.PropertyToID("_OutlineColor");
    private static readonly int WidthId = Shader.PropertyToID("_OutlineWidth");

    private SmartStudentController student;
    private StudentHandler handler;
    private Material outlineMaterial;
    private readonly List<GameObject> shells = new List<GameObject>();
    private bool built;
    private bool shown;

    void Start()
    {
        student = GetComponent<SmartStudentController>();
        handler = FindAnyObjectByType<StudentHandler>();
    }

    void LateUpdate()
    {
        bool hasFloor = handler != null && handler.FloorHolder == student;
        bool aimed = !hasFloor && QuestionSelector.Instance != null && QuestionSelector.Instance.HighlightAimed == student;
        bool wanted = hasFloor || aimed;

        if (wanted && !built)
        {
            Build();
        }

        if (wanted != shown)
        {
            foreach (GameObject shell in shells)
            {
                if (shell != null) shell.SetActive(wanted);
            }
            shown = wanted;
        }

        if (wanted && outlineMaterial != null)
        {
            bool raised = student.IsHandRaised || student.HasPendingQuestion;
            outlineMaterial.SetColor(ColorId, hasFloor ? FloorColor : raised ? HandRaisedColor : QuestionSelector.AimColor);
            // mirato con la mano alzata: pulsa (clic o Spazio lo fanno parlare); chi ha la parola resta fermo
            float pulse = !hasFloor && raised ? 0.5f + 0.5f * Mathf.Sin(Time.time * 4f) : 0f;
            outlineMaterial.SetFloat(WidthId, BaseWidth + PulseWidth * pulse);
        }
    }

    private void Build()
    {
        built = true;

        Shader shader = Resources.Load<Shader>("Shaders/SENEMOutline");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("StudentHighlight: shader SENEM/Outline non disponibile, niente contorno.");
            return;
        }
        outlineMaterial = new Material(shader);

        // solo le parti attive (capelli, barba, occhiali scelti da StudentApperance)
        foreach (SkinnedMeshRenderer source in GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!source.enabled || source.sharedMesh == null) continue;

            GameObject shell = new GameObject(source.name + "_Outline");
            shell.layer = source.gameObject.layer;
            shell.transform.SetParent(source.transform.parent, false);
            shell.transform.localPosition = source.transform.localPosition;
            shell.transform.localRotation = source.transform.localRotation;
            shell.transform.localScale = source.transform.localScale;

            SkinnedMeshRenderer copy = shell.AddComponent<SkinnedMeshRenderer>();
            copy.sharedMesh = source.sharedMesh;
            copy.rootBone = source.rootBone;
            copy.bones = source.bones;
            copy.localBounds = source.localBounds;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            copy.receiveShadows = false;
            copy.lightProbeUsage = LightProbeUsage.Off;
            copy.reflectionProbeUsage = ReflectionProbeUsage.Off;

            var materials = new Material[source.sharedMesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++) materials[i] = outlineMaterial;
            copy.sharedMaterials = materials;

            shell.SetActive(false);
            shells.Add(shell);
        }
    }

    void OnDestroy()
    {
        if (outlineMaterial != null) Destroy(outlineMaterial);
    }
}
