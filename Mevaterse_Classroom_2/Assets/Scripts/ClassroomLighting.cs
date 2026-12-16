using UnityEngine;

// Stacca gli studenti dall'aula: abbassa un po' luce ambiente e luci della stanza, e
// crea due luci direzionali che illuminano SOLO il layer degli avatar ("PlayerName", dove stanno
// studenti e giocatori), così loro restano luminosi mentre lo sfondo si calma:
//   - luce di taglio: da dietro e dall'alto, fredda, accende teste e spalle -> silhouette leggibile
//   - luce frontale : dal lato della lavagna, calda e morbida, rende leggibili i volti dal prof
// Nessuna ombra (costano molto, soprattutto in VR). Tutto a runtime: la scena non viene toccata.
// Aggiunto da StudentHandler.Start; i valori si regolano nell'Inspector durante il Play.
public class ClassroomLighting : MonoBehaviour
{
    [SerializeField] private string avatarLayer = "PlayerName";

    [Header("Aula (rispetto ai valori della scena)")]
    [Tooltip("Moltiplicatore della luce ambiente: un po' più bassa = più contrasto con gli studenti.")]
    [Range(0f, 1.5f)] [SerializeField] private float ambientScale = 0.75f;
    [Tooltip("Moltiplicatore delle luci già presenti nella scena.")]
    [Range(0f, 1.5f)] [SerializeField] private float roomLightScale = 0.88f;

    [Header("Luce di taglio (da dietro)")]
    [SerializeField] private Color rimColor = new Color(0.78f, 0.87f, 1f);
    [SerializeField] private float rimIntensity = 1.0f;
    [SerializeField] private Vector3 rimRotation = new Vector3(25f, 0f, 0f);

    [Header("Luce frontale (dal prof)")]
    [SerializeField] private Color keyColor = new Color(1f, 0.93f, 0.82f);
    [SerializeField] private float keyIntensity = 0.55f;
    [SerializeField] private Vector3 keyRotation = new Vector3(30f, 200f, 0f);

    private Light rim;
    private Light key;
    private float baseAmbient;
    private Light[] roomLights;
    private float[] baseRoomIntensity;

    void Start()
    {
        // valori originali della scena, per poter scalare senza accumulare
        baseAmbient = RenderSettings.ambientIntensity;
        roomLights = FindObjectsByType<Light>();
        baseRoomIntensity = new float[roomLights.Length];
        for (int i = 0; i < roomLights.Length; i++) baseRoomIntensity[i] = roomLights[i].intensity;

        int layer = LayerMask.NameToLayer(avatarLayer);
        if (layer < 0)
        {
            Debug.LogWarning($"ClassroomLighting: layer '{avatarLayer}' non trovato, niente luci per gli avatar.");
            enabled = false;
            return;
        }

        rim = CreateLight("AvatarRimLight", 1 << layer);
        key = CreateLight("AvatarKeyLight", 1 << layer);
        Apply();
    }

    // permette di regolare i valori dall'Inspector mentre il gioco gira
    void OnValidate()
    {
        if (rim != null) Apply();
    }

    private void Apply()
    {
        RenderSettings.ambientIntensity = baseAmbient * ambientScale;
        for (int i = 0; i < roomLights.Length; i++)
        {
            if (roomLights[i] != null) roomLights[i].intensity = baseRoomIntensity[i] * roomLightScale;
        }
        DynamicGI.UpdateEnvironment();

        rim.color = rimColor;
        rim.intensity = rimIntensity;
        rim.transform.rotation = Quaternion.Euler(rimRotation);

        key.color = keyColor;
        key.intensity = keyIntensity;
        key.transform.rotation = Quaternion.Euler(keyRotation);
    }

    private Light CreateLight(string name, int cullingMask)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        Light light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.cullingMask = cullingMask;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel; // per-pixel: il taglio resta morbido sui bordi
        return light;
    }
}
