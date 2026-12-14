using Vipenti.Singletons;
using System;
using System.IO;
using UnityEngine;
using Photon.Pun;

public class LogManager : Singleton<LogManager>
{
    string filePath;
    string whiteboardPath;
    private void Start()
    {
        //if (!PhotonNetwork.IsMasterClient) return;
        filePath = $"{Application.dataPath}/log{DateTime.UtcNow.Date.ToString("MM-dd-yyyy")}_{DateTime.Now.ToString("HH.mm.ss")}.txt";
        whiteboardPath = $"{Application.dataPath}/Whiteboard{DateTime.UtcNow.Date.ToString("MM-dd-yyyy")}_{DateTime.Now.ToString("HH.mm.ss")}.txt";
        // File.Create restituisce uno stream aperto: va chiuso subito, altrimenti il file resta
        // bloccato e le scritture successive falliscono con "Sharing violation".
        if (!File.Exists(filePath))
        {
            File.Create(filePath).Dispose();
            Debug.Log("Created file in " + filePath);
        }
        if (!File.Exists(whiteboardPath))
        {
            File.Create(whiteboardPath).Dispose();
            Debug.Log("Created file in " + whiteboardPath);
        }
    }

    // Update is called once per frame
    public void LogInfo(string msg)
    {
        //if (!PhotonNetwork.IsMasterClient) return;
        string text = $"{DateTime.Now.ToString("HH:mm:ss")}: {msg}";
        SafeAppend(filePath, text);
    }

    // Un errore di logging non deve mai interrompere il chiamante (es. PlayerController.Start via RPC).
    private static void SafeAppend(string path, string line)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            using (StreamWriter writer = File.AppendText(path))
            {
                writer.WriteLine(line);
            }
        }
        catch (IOException e)
        {
            Debug.LogWarning($"LogManager: impossibile scrivere su {path}: {e.Message}");
        }
    }

    public void SaveNotes(string msg)
    {
        string text = $"{msg}";
        //File.WriteAllText(notesPath, text);
    }

    public void LogWhiteboard(string msg)
    {
        SafeAppend(whiteboardPath, msg);
    }
}
