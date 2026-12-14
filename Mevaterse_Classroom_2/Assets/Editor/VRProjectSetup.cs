using System.IO;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

// Configura una volta sola XR Plug-in Management + OpenXR per Windows (Standalone):
//  - loader OpenXR assegnato
//  - "Initialize XR on Startup" SPENTO: il gioco parte in desktop, il VR si accende dal toggle del menu
//  - profili controller: Quest/Oculus Touch, Index, Vive, WMR, KHR simple
// Gira da solo all'apertura del progetto; si puo' rilanciare da SENEM ▸ VR ▸ Configura OpenXR.
[InitializeOnLoad]
public static class VRProjectSetup
{
    private const string DoneKey = "SENEM_VRSetupDone_v1";
    private const string AssetPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
    private static int retries;

    static VRProjectSetup()
    {
        if (!SessionState.GetBool(DoneKey, false))
            EditorApplication.delayCall += () => Configure(false);
    }

    [MenuItem("SENEM/VR/Configura OpenXR")]
    private static void ConfigureMenu() => Configure(true);

    private static void Configure(bool verbose)
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Configure(verbose);
            return;
        }

        var group = BuildTargetGroup.Standalone;

        // contenitore delle impostazioni XR
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
        {
            perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetPath);
            if (perTarget == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, AssetPath);
            }
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }

        if (!perTarget.HasManagerSettingsForBuildTarget(group))
            perTarget.CreateDefaultManagerSettingsForBuildTarget(group);

        XRGeneralSettings general = perTarget.SettingsForBuildTarget(group);
        general.InitManagerOnStart = false; // fondamentale: niente VR all'avvio
        EditorUtility.SetDirty(general);

        XRManagerSettings manager = general.Manager;
        bool hasOpenXR = false;
        foreach (var l in manager.activeLoaders)
            if (l is OpenXRLoader) hasOpenXR = true;
        if (!hasOpenXR && !XRPackageMetadataStore.AssignLoader(manager, typeof(OpenXRLoader).FullName, group))
        {
            // i metadati dei pacchetti XR si caricano in modo asincrono: riprova fra poco
            if (++retries > 200)
            {
                Debug.LogWarning("[VR] impossibile assegnare il loader OpenXR: abilitalo a mano in " +
                                 "Project Settings ▸ XR Plug-in Management (tab Windows) e rilancia SENEM ▸ VR ▸ Configura OpenXR.");
                return;
            }
            EditorApplication.delayCall += () => Configure(verbose);
            return;
        }

        // profili dei controller
        FeatureHelpers.RefreshFeatures(group);
        OpenXRSettings openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
        int enabledProfiles = 0;
        if (openxr != null)
        {
            enabledProfiles += Enable<OculusTouchControllerProfile>(openxr);
            enabledProfiles += Enable<MetaQuestTouchPlusControllerProfile>(openxr);
            enabledProfiles += Enable<ValveIndexControllerProfile>(openxr);
            enabledProfiles += Enable<HTCViveControllerProfile>(openxr);
            enabledProfiles += Enable<MicrosoftMotionControllerProfile>(openxr);
            enabledProfiles += Enable<KHRSimpleControllerProfile>(openxr);
            EditorUtility.SetDirty(openxr);
        }

        AssetDatabase.SaveAssets();
        SessionState.SetBool(DoneKey, true);

        string msg = $"[VR] OpenXR configurato per Windows: loader={(manager.activeLoaders.Count > 0 ? manager.activeLoaders[0].name : "nessuno")}, " +
                     $"profili controller={enabledProfiles}, avvio automatico XR=off";
        Debug.Log(msg);
        if (verbose) EditorUtility.DisplayDialog("VR", msg, "OK");
    }

    private static int Enable<T>(OpenXRSettings settings) where T : UnityEngine.XR.OpenXR.Features.OpenXRFeature
    {
        T f = settings.GetFeature<T>();
        if (f == null) return 0;
        if (!f.enabled) f.enabled = true;
        return 1;
    }
}
