using System.Linq;
using Vipenti.Singletons;
using TMPro;
using UnityEngine;
using System;

public class Logger : Singleton<Logger>
{
    [SerializeField]
    private TextMeshProUGUI debugAreaText = null;

#pragma warning disable 0414 // serializzato nell'Inspector, al momento non letto dal codice
    [SerializeField]
    private bool enableDebug = true;
#pragma warning restore 0414

    private int currentLines = 0;

    void Awake()
    {
        if (debugAreaText == null)
        {
            debugAreaText = GetComponent<TextMeshProUGUI>();
        }
        debugAreaText.text = string.Empty;

    }

    void OnEnable()
    {        
        debugAreaText.enabled = true;
        enabled = true;

        if (enabled)
        {
            debugAreaText.text += $"<color=\"white\">{DateTime.Now.ToString("HH:mm:ss.fff")} {this.GetType().Name} enabled</color>\n";
        }
    }

    public void LogInfo(string message)
    {
        ClearLines();
        currentLines++;
        debugAreaText.text += $"<color=\"green\">{DateTime.Now.ToString("HH:mm:ss")}</color> <color=\"white\">{message}</color>\n";
    }

    public void LogError(string message)
    {
        ClearLines();
        currentLines++;
        debugAreaText.text += $"<color=\"red\">{DateTime.Now.ToString("HH:mm:ss")} {message}</color>\n";
    }

    public void LogWarning(string message)
    {
        ClearLines();
        currentLines++;
        debugAreaText.text += $"<color=\"yellow\">{DateTime.Now.ToString("HH:mm:ss")} {message}</color>\n";
    }

    private void ClearLines()
    {
        if (debugAreaText.text.Length >= 800 || currentLines >= 8)
        {
            debugAreaText.text = "";
            currentLines = 0;
        }
    }
}