using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;

// Avvio/arresto del visore a runtime (OpenXR via XR Plug-in Management).
// "Initialize XR on Startup" resta spento: il gioco parte sempre in modalita' desktop
// e il VR si accende solo se nel menu e' spuntato "VR" prima di Create/Connect.
public static class VRSession
{
    // Spuntato nel menu: quando si entra nella stanza si prova ad accendere il visore
    public static bool Requested;
    // Visore acceso e funzionante
    public static bool Active { get; private set; }

    public static IEnumerator Start()
    {
        if (Active) yield break;

        XRGeneralSettings general = XRGeneralSettings.Instance;
        if (general == null || general.Manager == null)
        {
            Fail("XR Plug-in Management non configurato (menu SENEM ▸ VR ▸ Configura OpenXR).");
            yield break;
        }

        XRManagerSettings manager = general.Manager;
        if (manager.activeLoader == null)
            yield return manager.InitializeLoader();

        if (manager.activeLoader == null)
        {
            Fail("nessun visore trovato. Controlla che il visore sia collegato e che il runtime OpenXR " +
                 "(Meta Quest Link / SteamVR) sia attivo.");
            yield break;
        }

        manager.StartSubsystems();
        Active = true;

        // origine "device": l'altezza degli occhi la decide il gioco, va bene seduti o in piedi
        var inputs = new List<XRInputSubsystem>();
        SubsystemManager.GetSubsystems(inputs);
        foreach (var s in inputs)
        {
            s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Device);
            s.TryRecenter();
        }

        Debug.Log($"[VR] visore attivo ({manager.activeLoader.name})");
        Logger.Instance.LogInfo("<color=#7FD1FF>VR attivo</color>");
    }

    public static void Stop()
    {
        XRGeneralSettings general = XRGeneralSettings.Instance;
        if (general != null && general.Manager != null && general.Manager.activeLoader != null)
        {
            general.Manager.StopSubsystems();
            general.Manager.DeinitializeLoader();
        }
        Active = false;
    }

    public static void Recenter()
    {
        var inputs = new List<XRInputSubsystem>();
        SubsystemManager.GetSubsystems(inputs);
        foreach (var s in inputs) s.TryRecenter();
    }

    private static void Fail(string why)
    {
        Active = false;
        Debug.LogWarning("[VR] " + why);
        Logger.Instance.LogError("VR non disponibile: " + why + " Continuo in modalita' desktop.");
    }
}

// Si spegne il visore alla chiusura del gioco (o all'uscita dal Play Mode)
public class VRShutdown : MonoBehaviour
{
    private void OnApplicationQuit()
    {
        VRSession.Stop();
    }
}
