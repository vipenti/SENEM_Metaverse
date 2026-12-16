using System.Collections.Generic;
using UnityEngine;

// Nomi italiani simulati lato client per gli studenti (il backend non ne fornisce).
// Il master li sceglie in StudentApperance insieme all'aspetto e li sincronizza con lo stesso RPC,
// così tutti i client vedono lo stesso nome. Niente doppioni nella stessa classe.
public static class StudentNames
{
    private static readonly string[] Female =
    {
        "Giulia", "Sofia", "Aurora", "Alice", "Ginevra", "Emma", "Giorgia", "Beatrice", "Vittoria", "Anna",
        "Chiara", "Martina", "Sara", "Francesca", "Elena", "Noemi", "Matilde", "Gaia", "Arianna", "Camilla",
        "Bianca", "Ludovica", "Rebecca", "Nicole", "Marta", "Valentina", "Federica", "Ilaria", "Serena", "Elisa"
    };

    private static readonly string[] Male =
    {
        "Leonardo", "Francesco", "Alessandro", "Lorenzo", "Mattia", "Tommaso", "Gabriele", "Andrea", "Riccardo", "Edoardo",
        "Matteo", "Giuseppe", "Antonio", "Federico", "Marco", "Luca", "Davide", "Simone", "Pietro", "Giovanni",
        "Filippo", "Samuele", "Emanuele", "Michele", "Diego", "Nicolò", "Stefano", "Daniele", "Salvatore", "Vincenzo"
    };

    private static readonly HashSet<string> used = new HashSet<string>();

    // Chiamato da SpawnStudents prima di creare una nuova classe
    public static void Reset()
    {
        used.Clear();
    }

    // true se il nome viene dagli elenchi qui sopra (cioè non l'ha scritto l'utente)
    public static bool IsKnown(string name)
    {
        return System.Array.IndexOf(Female, name) >= 0 || System.Array.IndexOf(Male, name) >= 0;
    }

    // Genere di un nome degli elenchi (anche "Giulia R."), null se non lo conosce (nome scritto a mano)
    public static bool? IsFemale(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string first = name.Split(' ')[0];
        if (System.Array.IndexOf(Female, first) >= 0) return true;
        if (System.Array.IndexOf(Male, first) >= 0) return false;
        return null;
    }

    // Segna un nome come già preso (es. scelto a mano nella configurazione della classe)
    public static void MarkUsed(string name)
    {
        if (!string.IsNullOrEmpty(name)) used.Add(name);
    }

    // female: true/false se l'aspetto lo suggerisce, null se è indifferente
    public static string Pick(bool? female)
    {
        bool isFemale = female ?? Random.value < 0.5f;
        string[] list = isFemale ? Female : Male;

        // parte da un punto a caso e prende il primo nome libero
        int start = Random.Range(0, list.Length);
        for (int i = 0; i < list.Length; i++)
        {
            string name = list[(start + i) % list.Length];
            if (used.Add(name)) return name;
        }

        // lista esaurita (più di 30 studenti dello stesso genere): nome + iniziale del cognome
        for (int attempt = 0; attempt < 100; attempt++)
        {
            string name = $"{list[Random.Range(0, list.Length)]} {(char)('A' + Random.Range(0, 26))}.";
            if (used.Add(name)) return name;
        }
        return list[start];
    }
}
