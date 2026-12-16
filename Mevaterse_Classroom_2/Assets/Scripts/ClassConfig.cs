using System.Collections.Generic;
using UnityEngine;

// Uno studente della classe da creare: 12 caratteristiche, nome e genere (il genere guida l'aspetto).
// I 4 tratti (personalità, intelligenza, interesse, umore) si ricavano dalle caratteristiche (StudentProfile).
[System.Serializable]
public class StudentSpec
{
    public string name;
    public bool female;
    public StudentProfile profile = new StudentProfile();
    // true = scelto/modificato a mano: non viene rigenerato quando cambi preset o numero
    public bool custom;
    // Solo per la classe fissata da uno studio (StudySession): id dello studente nello studio e voce Piper scelta lì
    [System.NonSerialized] public string studyId;
    [System.NonSerialized] public string voice;
    [System.NonSerialized] public float voiceRate = 1f;
    [System.NonSerialized] public bool camOff;
    [System.NonSerialized] public int appearanceSeed;   // aspetto 3D salvato col codice (0 = casuale)

    public Personality personality => profile.Personality;
    public Intelligence intelligence => profile.Intelligence;
    public Interest interest => profile.Interest;
    public Happiness happiness => profile.Happiness;

    public StudentSpec Clone()
    {
        var c = (StudentSpec)MemberwiseClone();
        c.profile = profile.Clone();
        return c;
    }

    // stessa formula di SmartStudentController.CalculateQuestionProbability
    public float QuestionProbability => profile.QuestionProbability;
}

// Profilo predefinito: quanto pesa ogni livello (1..5) di ciascun tratto.
public class ClassPreset
{
    public string title;
    public string subtitle;
    public float[] personality, interest, intelligence, happiness;

    static readonly float[] Bell = { 1, 2, 3, 2, 1 };

    public static readonly ClassPreset[] All =
    {
        new ClassPreset { title = "Ben distribuita", subtitle = "Un po' di tutto, quasi tutti nella media",
            personality = Bell, interest = Bell, intelligence = Bell, happiness = Bell },
        new ClassPreset { title = "Tranquilla", subtitle = "Seguono con attenzione, ma intervengono poco",
            personality = new float[] { 3, 4, 2, 0.6f, 0.3f }, interest = new float[] { 0.5f, 1.5f, 3, 3, 1.5f },
            intelligence = Bell, happiness = new float[] { 0.5f, 1, 3, 3, 1.5f } },
        new ClassPreset { title = "Timida", subtitle = "Quasi tutti silenziosi: le domande vanno stimolate",
            personality = new float[] { 3, 5, 1.5f, 0.5f, 0.2f }, interest = new float[] { 1, 2.5f, 3, 2, 0.8f },
            intelligence = Bell, happiness = Bell },
        new ClassPreset { title = "Mista", subtitle = "Agli estremi: chi interviene sempre e chi si nasconde",
            personality = new float[] { 3, 1, 0.6f, 1, 3 }, interest = new float[] { 3, 1, 0.6f, 1, 3 },
            intelligence = new float[] { 2, 1.5f, 1, 1.5f, 2 }, happiness = Bell },
        new ClassPreset { title = "Vivace", subtitle = "Estroversi e curiosi: tante mani alzate",
            personality = new float[] { 0.3f, 0.8f, 2, 3.5f, 3 }, interest = new float[] { 0.5f, 1, 2, 3, 2.5f },
            intelligence = Bell, happiness = new float[] { 0.3f, 0.8f, 2, 3, 2.5f } },
        new ClassPreset { title = "Poco motivata", subtitle = "Interesse basso: l'attenzione va conquistata",
            personality = Bell, interest = new float[] { 4, 3.5f, 1.5f, 0.5f, 0.2f },
            intelligence = Bell, happiness = new float[] { 1.5f, 2.5f, 3, 1.5f, 0.5f } },
    };
}

// Configurazione della classe scelta nella home. Gli studenti "custom" restano fissi;
// gli altri sono generati dal preset in modo che la distribuzione sia esattamente quella
// del preset (quote col metodo dei resti più grandi), poi mescolati.
public class ClassConfig
{
    public int presetIndex;
    public List<StudentSpec> students = new List<StudentSpec>();

    public ClassPreset Preset => ClassPreset.All[Mathf.Clamp(presetIndex, 0, ClassPreset.All.Length - 1)];
    public int Count => students.Count;

    public int CustomCount
    {
        get { int n = 0; foreach (var s in students) if (s.custom) n++; return n; }
    }

    // Cambia il numero totale di studenti mantenendo quelli personalizzati
    public void SetCount(int total)
    {
        total = Mathf.Max(total, CustomCount);
        int autoCount = total - CustomCount;
        Regenerate(autoCount, keepNames: true);
    }

    public void SetPreset(int index)
    {
        presetIndex = index;
        Regenerate(Count - CustomCount, keepNames: true);
    }

    // Nuovi tratti per gli studenti non personalizzati (stesse quote, nuovo ordine)
    public void Reshuffle() => Regenerate(Count - CustomCount, keepNames: false);

    public StudentSpec AddCustom()
    {
        var spec = new StudentSpec { female = Random.value < 0.5f, custom = true };
        spec.name = PickName(spec.female, null);
        students.Add(spec);
        return spec;
    }

    public void Remove(StudentSpec spec) => students.Remove(spec);

    // Nuovo nome (non già in classe) dello stesso genere
    public string PickName(bool female, StudentSpec except)
    {
        StudentNames.Reset();
        foreach (var s in students)
            if (s != except && !string.IsNullOrEmpty(s.name)) StudentNames.MarkUsed(s.name);
        return StudentNames.Pick(female);
    }

    // Copia da passare a SpawnStudents (nomi vuoti riempiti, niente doppioni)
    public List<StudentSpec> BuildRoster()
    {
        var roster = new List<StudentSpec>();
        foreach (var s in students)
        {
            var c = s.Clone();
            if (string.IsNullOrWhiteSpace(c.name)) c.name = PickName(c.female, s);
            c.name = c.name.Trim();
            roster.Add(c);
        }
        return roster;
    }

    // Livello di partecipazione 0..1 per il backend (0.5 = classe nella media)
    public float ParticipationLevel
    {
        get
        {
            if (students.Count == 0) return 0.5f;
            float sum = 0;
            foreach (var s in students)
                sum += (((int)s.personality - 1) / 4f + ((int)s.interest - 1) / 4f) * 0.5f;
            return sum / students.Count;
        }
    }

    public float MeanQuestionProbability
    {
        get
        {
            if (students.Count == 0) return 0;
            float sum = 0;
            foreach (var s in students) sum += s.QuestionProbability;
            return sum / students.Count;
        }
    }

    // Quanti studenti per livello 1..5 (indice 0..4) di un tratto
    public int[] Histogram(System.Func<StudentSpec, int> trait)
    {
        var h = new int[5];
        foreach (var s in students) h[Mathf.Clamp(trait(s) - 1, 0, 4)]++;
        return h;
    }

    private void Regenerate(int autoCount, bool keepNames)
    {
        // nomi/generi dei vecchi studenti automatici, riusati nello stesso ordine
        var oldAuto = new List<StudentSpec>();
        var kept = new List<StudentSpec>();
        foreach (var s in students) (s.custom ? kept : oldAuto).Add(s);

        ClassPreset p = Preset;
        int[] pers = Quota(p.personality, autoCount);
        int[] inte = Quota(p.interest, autoCount);
        int[] intl = Quota(p.intelligence, autoCount);
        int[] happ = Quota(p.happiness, autoCount);

        // nomi già presi: i personalizzati e i vecchi automatici che restano; Pick segna quelli nuovi
        StudentNames.Reset();
        foreach (var s in kept) StudentNames.MarkUsed(s.name);
        if (keepNames)
            for (int i = 0; i < autoCount && i < oldAuto.Count; i++) StudentNames.MarkUsed(oldAuto[i].name);

        var generated = new List<StudentSpec>(autoCount + kept.Count);
        for (int i = 0; i < autoCount; i++)
        {
            var spec = new StudentSpec { profile = StudentProfile.FromTraits(pers[i], intl[i], inte[i], happ[i]) };
            if (keepNames && i < oldAuto.Count)
            {
                spec.name = oldAuto[i].name;
                spec.female = oldAuto[i].female;
            }
            else
            {
                spec.female = Random.value < 0.5f;
                spec.name = StudentNames.Pick(spec.female);
            }
            generated.Add(spec);
        }
        // i personalizzati in fondo, nell'ordine in cui l'utente li ha messi
        generated.AddRange(kept);
        students = generated;
    }

    // n valori 1..5 distribuiti secondo i pesi: floor(n·p) a testa, i posti rimasti
    // ai resti più grandi (pareggi a caso), poi mescolati
    private static int[] Quota(float[] weights, int n)
    {
        var result = new int[n];
        if (n <= 0) return result;
        float total = 0;
        foreach (float w in weights) total += w;

        var counts = new int[5];
        var rest = new float[5];
        int assigned = 0;
        for (int k = 0; k < 5; k++)
        {
            float exact = n * weights[k] / total;
            counts[k] = Mathf.FloorToInt(exact);
            rest[k] = exact - counts[k] + Random.value * 1e-3f;
            assigned += counts[k];
        }
        while (assigned < n)
        {
            int best = 0;
            for (int k = 1; k < 5; k++) if (rest[k] > rest[best]) best = k;
            counts[best]++;
            rest[best] = -1;
            assigned++;
        }

        int idx = 0;
        for (int k = 0; k < 5; k++)
            for (int c = 0; c < counts[k]; c++) result[idx++] = k + 1;
        for (int i = n - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }
        return result;
    }

    // --- Salvataggio tra una sessione e l'altra (PlayerPrefs) -------------------------

    [System.Serializable]
    private class Saved
    {
        public int version;   // 2 = con le 12 caratteristiche; 0 = formato vecchio (solo 4 tratti)
        public int presetIndex;
        public int count;
        public List<SavedSpec> custom = new List<SavedSpec>();
    }

    // Come StudentSpec, più i 4 tratti del formato vecchio (prima delle 12 caratteristiche):
    // un salvataggio vecchio non ha "profile" e viene convertito dai 4 tratti
    [System.Serializable]
    private class SavedSpec
    {
        public string name;
        public bool female;
        public StudentProfile profile;
        public int personality, intelligence, interest, happiness;
    }

    private const string PrefsKey = "SENEM.ClassConfig";

    public void Save()
    {
        var saved = new Saved { version = 2, presetIndex = presetIndex, count = Count };
        foreach (var s in students)
            if (s.custom) saved.custom.Add(new SavedSpec { name = s.name, female = s.female, profile = s.profile });
        PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(saved));
        PlayerPrefs.Save();
    }

    public static ClassConfig Load(int defaultCount, int maxCount)
    {
        var config = new ClassConfig();
        int count = defaultCount;
        string json = PlayerPrefs.GetString(PrefsKey, "");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                var saved = JsonUtility.FromJson<Saved>(json);
                config.presetIndex = Mathf.Clamp(saved.presetIndex, 0, ClassPreset.All.Length - 1);
                foreach (var s in saved.custom)
                {
                    if (config.students.Count >= maxCount) break;
                    StudentProfile profile = saved.version >= 2 && s.profile != null && s.profile.IsValid
                        ? s.profile
                        : StudentProfile.FromTraits(Legacy(s.personality), Legacy(s.intelligence), Legacy(s.interest), Legacy(s.happiness));
                    config.students.Add(new StudentSpec { name = s.name, female = s.female, profile = profile, custom = true });
                }
                count = saved.count;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("ClassConfig: salvataggio non leggibile, uso i valori predefiniti. " + e.Message);
            }
        }
        config.SetCount(Mathf.Clamp(count, 0, maxCount));
        return config;
    }

    private static int Legacy(int trait) => trait >= 1 && trait <= 5 ? trait : 3;

    // --- Etichette in italiano ----------------------------------------------------------

    public static string Label(Personality p, bool female)
    {
        string a = female ? "a" : "o";
        switch (p)
        {
            case Personality.SILENT: return "Silenzios" + a;
            case Personality.SHY: return "Timid" + a;
            case Personality.TALKATIVE: return "Chiacchieron" + (female ? "a" : "e");
            case Personality.OUTGOING: return "Estrovers" + a;
            default: return "Sicur" + a + " di sé";
        }
    }

    public static string Label(Interest i, bool female)
    {
        string a = female ? "a" : "o";
        switch (i)
        {
            case Interest.UNINTERESTED: return "Disinteressat" + a;
            case Interest.SLIGHTLY_INTERESTED: return "Poco interessat" + a;
            case Interest.NEUTRAL: return "Neutrale";
            case Interest.INTERESTED: return "Interessat" + a;
            default: return "Molto interessat" + a;
        }
    }

    public static string Label(Intelligence i)
    {
        switch (i)
        {
            case Intelligence.VERY_LOW: return "Molto bassa";
            case Intelligence.LOW: return "Bassa";
            case Intelligence.MEDIUM: return "Media";
            case Intelligence.HIGH: return "Alta";
            default: return "Molto alta";
        }
    }

    public static string Label(Happiness h)
    {
        switch (h)
        {
            case Happiness.SAD: return "Triste";
            case Happiness.UNHAPPY: return "Giù di morale";
            case Happiness.NEUTRAL: return "Neutrale";
            case Happiness.HAPPY: return "Felice";
            default: return "Molto felice";
        }
    }

    public static readonly string[] PersonalityShort = { "Silenz.", "Timidi", "Loquaci", "Estrov.", "Sicuri" };
    public static readonly string[] InterestShort = { "Nullo", "Basso", "Medio", "Alto", "Molto" };
}
