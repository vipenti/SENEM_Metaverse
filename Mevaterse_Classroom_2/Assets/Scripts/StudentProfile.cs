using UnityEngine;

// Le 12 caratteristiche di uno studente (stesso modello del backend di Marco, backend/v2_persona.py).
// Ogni valore va da 1 (molto basso) a 5 (molto alto). I nomi dei campi sono quelli del JSON mandato al server
// nel campo "characteristics": non rinominarli.
// I 4 tratti di prima (personalità, intelligenza, interesse, umore) non si impostano più a mano: si ricavano da qui
// con la formula di Marco, e il server li vuole ancora (sono obbligatori nelle richieste).
[System.Serializable]
public class StudentProfile
{
    public const int Count = 12;
    public const int Min = 1, Max = 5;

    public int motivation = 3;
    public int language_proficiency = 3;
    public int logical_reasoning = 3;
    public int ability_to_learn = 3;
    public int critical_thinking = 3;
    public int interest = 3;
    public int emotionality = 3;
    public int prior_knowledge = 3;
    public int concentration = 3;
    public int memory = 3;
    public int intuition = 3;
    public int creativity = 3;

    public StudentProfile Clone() => (StudentProfile)MemberwiseClone();

    // --- Accesso per indice (interfaccia) -----------------------------------------------

    public int this[int i]
    {
        get
        {
            switch (i)
            {
                case 0: return motivation;
                case 1: return language_proficiency;
                case 2: return logical_reasoning;
                case 3: return ability_to_learn;
                case 4: return critical_thinking;
                case 5: return interest;
                case 6: return emotionality;
                case 7: return prior_knowledge;
                case 8: return concentration;
                case 9: return memory;
                case 10: return intuition;
                default: return creativity;
            }
        }
        set
        {
            value = Mathf.Clamp(value, Min, Max);
            switch (i)
            {
                case 0: motivation = value; break;
                case 1: language_proficiency = value; break;
                case 2: logical_reasoning = value; break;
                case 3: ability_to_learn = value; break;
                case 4: critical_thinking = value; break;
                case 5: interest = value; break;
                case 6: emotionality = value; break;
                case 7: prior_knowledge = value; break;
                case 8: concentration = value; break;
                case 9: memory = value; break;
                case 10: intuition = value; break;
                default: creativity = value; break;
            }
        }
    }

    // Etichette per l'interfaccia. Il gruppo dice quale dei 4 tratti "vecchi" la caratteristica alimenta
    // (-1 = nessuno: entra solo nella descrizione dello studente per il server).
    public struct Info
    {
        public string label;      // "Motivazione"
        public string hint;       // una riga di spiegazione
        public char gender;       // 'f' / 'm' / 'p' (femminile plurale): per "Alta", "Alto", "Alte"
        public int group;         // 0 personalità, 1 intelligenza, 2 interesse, 3 umore, -1 nessuno
    }

    public const int GroupPersonality = 0, GroupIntelligence = 1, GroupInterest = 2, GroupHappiness = 3;

    public static readonly Info[] Infos =
    {
        new Info { label = "Motivazione", hint = "Voglia di partecipare e di mettersi in gioco", gender = 'f', group = GroupPersonality },
        new Info { label = "Competenza linguistica", hint = "Quanto si esprime con facilità", gender = 'f', group = GroupPersonality },
        new Info { label = "Ragionamento logico", hint = "Segue e costruisce un ragionamento", gender = 'm', group = GroupIntelligence },
        new Info { label = "Capacità di apprendimento", hint = "Quanto in fretta capisce le cose nuove", gender = 'f', group = GroupIntelligence },
        new Info { label = "Pensiero critico", hint = "Mette in dubbio, trova i punti deboli", gender = 'm', group = GroupIntelligence },
        new Info { label = "Interesse", hint = "Quanto gli interessa la materia", gender = 'm', group = GroupInterest },
        new Info { label = "Emotività", hint = "Umore e stato d'animo: da giù di morale a molto positivo", gender = 'f', group = GroupHappiness },
        new Info { label = "Conoscenze pregresse", hint = "Quanto sa già dell'argomento", gender = 'p', group = -1 },
        new Info { label = "Concentrazione", hint = "Quanto resta attento senza distrarsi", gender = 'f', group = -1 },
        new Info { label = "Memoria", hint = "Ricorda quello che è stato detto prima", gender = 'f', group = -1 },
        new Info { label = "Intuito", hint = "Arriva alle idee senza passaggi espliciti", gender = 'm', group = -1 },
        new Info { label = "Creatività", hint = "Collegamenti ed esempi originali", gender = 'f', group = -1 },
    };

    private static readonly string[][] Levels =
    {
        new[] { "Molto bassa", "Bassa", "Media", "Alta", "Molto alta" },
        new[] { "Molto basso", "Basso", "Medio", "Alto", "Molto alto" },
        new[] { "Molto scarse", "Scarse", "Medie", "Buone", "Ottime" },
    };

    public static string LevelLabel(int index, int value)
    {
        char g = Infos[index].gender;
        string[] set = g == 'm' ? Levels[1] : g == 'p' ? Levels[2] : Levels[0];
        return set[Mathf.Clamp(value, Min, Max) - 1];
    }

    // --- I 4 tratti ricavati (formula di Marco) -----------------------------------------
    // media arrotondata per eccesso (x.5 -> su) e limitata a 1..5

    private static int Avg(params int[] v)
    {
        float s = 0;
        foreach (int x in v) s += x;
        return Mathf.Clamp(Mathf.FloorToInt(s / v.Length + 0.5f), Min, Max);
    }

    public Personality Personality => (Personality)Avg(motivation, language_proficiency);
    public Intelligence Intelligence => (Intelligence)Avg(logical_reasoning, ability_to_learn, critical_thinking);
    public Interest Interest => (Interest)Mathf.Clamp(interest, Min, Max);
    public Happiness Happiness => (Happiness)Mathf.Clamp(emotionality, Min, Max);

    // Probabilità di farsi venire una domanda (formula di Marco): 0.10 .. 0.35
    public float QuestionProbability => Mathf.Clamp01(0.1f + (interest + motivation + concentration - 3) / 48f);

    // Valori 0..1 comodi per i comportamenti in classe
    public float Concentration01 => (concentration - 1) / 4f;
    public float PriorKnowledge01 => (prior_knowledge - 1) / 4f;

    // --- Generazione ----------------------------------------------------------------------

    // Studente coerente a partire dai 4 tratti: ogni caratteristica parte dal tratto a cui appartiene
    // e si sposta di poco. Le caratteristiche che fanno la media di un tratto si spostano in modo simmetrico
    // (+1 / -1), così il tratto ricavato resta esattamente quello di partenza.
    public static StudentProfile FromTraits(int personality, int intelligence, int interest, int happiness)
    {
        var p = new StudentProfile();
        personality = Mathf.Clamp(personality, Min, Max);
        intelligence = Mathf.Clamp(intelligence, Min, Max);
        interest = Mathf.Clamp(interest, Min, Max);
        happiness = Mathf.Clamp(happiness, Min, Max);

        // personalità = media(motivazione, competenza linguistica)
        int d = Spread(personality);
        bool flip = Random.value < 0.5f;
        p.motivation = personality + (flip ? d : -d);
        p.language_proficiency = personality - (flip ? d : -d);

        // intelligenza = media(ragionamento logico, apprendimento, pensiero critico)
        int e = Spread(intelligence);
        int[] intel = { intelligence + e, intelligence, intelligence - e };
        Shuffle(intel);
        p.logical_reasoning = intel[0];
        p.ability_to_learn = intel[1];
        p.critical_thinking = intel[2];

        p.interest = interest;
        p.emotionality = happiness;

        // le altre 5: vicine al tratto più affine, con un po' di varietà
        p.prior_knowledge = Near(Mathf.RoundToInt((intelligence + interest) / 2f), 0.6f);
        p.memory = Near(intelligence, 0.5f);
        p.concentration = Near(Mathf.RoundToInt((interest * 2 + personality) / 3f), 0.5f);
        p.intuition = Near(intelligence, 0.6f);
        p.creativity = Near(Mathf.RoundToInt((intelligence + personality) / 2f), 0.7f);
        return p;
    }

    // 0 o 1, ma solo se value±1 resta nel range
    private static int Spread(int value)
    {
        if (value <= Min || value >= Max) return 0;
        return Random.value < 0.5f ? 1 : 0;
    }

    // value, oppure ±1 con probabilità "change"
    private static int Near(int value, float change)
    {
        int v = value;
        if (Random.value < change) v += Random.value < 0.5f ? -1 : 1;
        return Mathf.Clamp(v, Min, Max);
    }

    private static void Shuffle(int[] a)
    {
        for (int i = a.Length - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    // Sposta di "delta" tutte le caratteristiche di un gruppo (i pulsanti rapidi nell'elenco studenti)
    public void ShiftGroup(int group, int delta)
    {
        for (int i = 0; i < Count; i++)
            if (Infos[i].group == group) this[i] = this[i] + delta;
    }

    // Un salvataggio vecchio, o un oggetto mai inizializzato, ha i valori a 0
    public bool IsValid
    {
        get
        {
            for (int i = 0; i < Count; i++)
                if (this[i] < Min || this[i] > Max) return false;
            return true;
        }
    }

    public override string ToString()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(Infos[i].label).Append(' ').Append(this[i]);
        }
        return sb.ToString();
    }
}
