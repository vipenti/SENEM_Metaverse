using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Contorno colorato attorno allo studente che vuole intervenire:
//   giallo  = ha alzato la mano (è in coda, premi Spazio per dargli la parola)
//   azzurro = ha la parola
//   bianco  = lo stai puntando/mirando per dargli la parola (QuestionSelector)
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
        bool wanted = hasFloor || student.IsHandRaised || aimed;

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
            outlineMaterial.SetColor(ColorId, hasFloor ? FloorColor : aimed ? QuestionSelector.AimColor : HandRaisedColor);
            // la mano alzata pulsa per farsi notare, chi ha la parola (o è mirato) resta fermo
            float pulse = hasFloor || aimed ? 0f : 0.5f + 0.5f * Mathf.Sin(Time.time * 4f);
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
