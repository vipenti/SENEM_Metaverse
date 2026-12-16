using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

// Classe per gestire lo spawn degli studenti e assegnare tratti casuali
public class SpawnStudents : MonoBehaviourPunCallbacks
{
    private GameObject chairs; // GameObject che contiene tutte le sedie nella stanza
    private int chairNumber;
    private bool[] assignedSeats; // Array per tenere traccia delle sedie assegnate
    private int studentNumber;
    private List<Student> studentList;
    private float participationLevel = 0.5f;
    private List<StudentSpec> roster; // classe configurata nella home (HomeMenu); null = tratti dallo slider

    // --- Disposizione dei posti -------------------------------------------------
    // Ogni studente ha un punteggio di "estroversione" t in [0,1] (70% personalità, 30% interesse).
    // Gli studenti scelgono in ordine da t alto a t basso; per ciascuno si prende la sedia
    // libera col costo minimo:
    //   costo = |fila - filaIdeale| + lateralWeight * distanzaDalCentro
    //           + vicini * (shyNeighborPenalty * (1-t) - outgoingNeighborBonus * t) + rumore
    // filaIdeale va da 0 (il più estroverso) all'ultima fila "usata" (il meno estroverso), in base
    // alla classifica; le file usate sono le prime che bastano a ospitare la classe con densità roomDensity.
    [Header("Disposizione posti")]
    [Tooltip("Salto in profondità (m) oltre il quale due sedie appartengono a file diverse.")]
    [SerializeField] private float rowGap = 0.6f;
    [Tooltip("Quanto pesa sedersi ai lati, in 'file' (1 = il posto più laterale costa come una fila indietro).")]
    [SerializeField] private float lateralWeight = 0.6f;
    [Tooltip("Distanza laterale (m) entro cui una sedia della stessa fila conta come vicina.")]
    [SerializeField] private float neighborDistance = 1.5f;
    [Tooltip("Quanto uno studente timido evita di sedersi accanto a qualcuno.")]
    [SerializeField] private float shyNeighborPenalty = 0.8f;
    [Tooltip("Quanto uno studente estroverso preferisce sedersi accanto a qualcuno.")]
    [SerializeField] private float outgoingNeighborBonus = 0.3f;
    [Tooltip("Frazione di posti che la classe tende a occupare nelle file usate.")]
    [Range(0.2f, 1f)]
    [SerializeField] private float roomDensity = 0.6f;
    [Tooltip("Casualità per sedia, così la disposizione non è identica ogni volta.")]
    [SerializeField] private float seatNoise = 0.35f;

    private class Seat
    {
        public int index;      // indice del figlio dentro "chairs"
        public float depth;    // più alto = più vicino alla lavagna
        public float side;     // posizione laterale (m) rispetto al centro dell'aula
        public float lateral;  // |side| normalizzato in [0,1]
        public int row;        // 0 = prima fila
        public bool taken;
    }

    void Awake()
    {
        //DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        //DontDestroyOnLoad(gameObject);
        chairs = GameObject.Find("chairs");
        chairNumber = chairs.transform.childCount;
        assignedSeats = new bool[chairNumber];
    }

    public override void OnCreatedRoom()
    {
        base.OnCreatedRoom();

        if (photonView.IsMine)
        {
            InstantiateStudent(studentNumber);
        }
    }

    public void InstantiateStudent(int studentNumber)
    {
        if (chairs == null)
        {
            throw new System.Exception("Chairs GameObject is null!");
        }

        if (chairNumber == 0)
        {
            throw new System.Exception("Number of chairs is 0!");
        }

        if (studentNumber <= 0)
        {
            return;
        }
        else if (studentNumber > chairNumber)
        {
            Debug.LogError("Not enough chairs for all students! \nSetting maximum number of students to number of chairs.");
            studentNumber = chairNumber;
        }

        studentList = new List<Student>();
        StudentNames.Reset(); // nuova classe: nessun nome ancora usato

        // 1) Genera prima i tratti di tutti gli studenti (servono per scegliere i posti)
        var personalities = new Personality[studentNumber];
        var intelligences = new Intelligence[studentNumber];
        var interests = new Interest[studentNumber];
        var happinesses = new Happiness[studentNumber];
        var profiles = new StudentProfile[studentNumber];   // le 12 caratteristiche
        var outgoing = new float[studentNumber];
        bool useRoster = roster != null && roster.Count >= studentNumber;
        for (int i = 0; i < studentNumber; i++)
        {
            profiles[i] = useRoster
                ? roster[i].profile.Clone()
                : StudentProfile.FromTraits(AdaptTraitFromSlider(participationLevel), AdaptTraitFromSlider(participationLevel),
                                            AdaptTraitFromSlider(participationLevel), AdaptTraitFromSlider(participationLevel));
            // i 4 tratti sono la sintesi delle 12 caratteristiche
            personalities[i] = profiles[i].Personality;
            intelligences[i] = profiles[i].Intelligence;
            interests[i] = profiles[i].Interest;
            happinesses[i] = profiles[i].Happiness;
            outgoing[i] = 0.7f * ((int)personalities[i] - 1) / 4f + 0.3f * ((int)interests[i] - 1) / 4f;
        }

        // 2) Assegna le sedie: estroversi davanti e al centro, timidi più indietro e distanziati
        int[] seatOf = AssignSeats(outgoing);

        // 3) Instanzia gli studenti sulle sedie scelte
        for (int i = 0; i < studentNumber; i++)
        {
            if (seatOf[i] < 0)
            {
                Debug.LogError("No free chair left for student " + i);
                break;
            }

            assignedSeats[seatOf[i]] = true;
            Transform chair = chairs.transform.GetChild(seatOf[i]);

            // La sedia risulta occupata anche per i giocatori (niente prof seduto in braccio a uno studente)
            ChairController chairController = chair.GetComponent<ChairController>();
            if (chairController != null)
            {
                chairController.SetBusy(true);
            }

            Vector3 spawnPosition = chair.position + new Vector3(0, .6f, .1f);

            Personality randomPersonality = personalities[i];
            Intelligence randomIntelligence = intelligences[i];
            Interest randomInterest = interests[i];
            Happiness randomHappiness = happinesses[i];

            Debug.Log($"Participation: {participationLevel} | Student traits: {randomPersonality}, {randomIntelligence}, {randomInterest}, {randomHappiness} | {profiles[i]}");
            //Logger.Instance.LogInfo($"Spawned a {randomPersonality}, {randomIntelligence}, {randomInterest}, {randomHappiness} student!");

            // Instanzia lo studente nella posizione specificata e con tratti casuali
            GameObject student = PhotonNetwork.Instantiate("Student", spawnPosition, Quaternion.identity);
            studentList.Add(new Student(spawnPosition, randomPersonality, randomIntelligence, randomInterest, randomHappiness));

            if (student == null)
            {
                throw new System.Exception("Failed to instantiate SmartStudent!");
            }

            // Nome e genere scelti nella home: StudentApperance li usa nel suo Start (che arriva dopo)
            if (useRoster)
            {
                StudentApperance appearance = student.GetComponent<StudentApperance>();
                if (appearance != null) appearance.SetIdentity(roster[i].name, roster[i].female, roster[i].appearanceSeed);
            }

            // Imposta l'animazione di idle dello studente
            Animator studentAnimator = student.GetComponent<Animator>();
            studentAnimator.Play("Idle");

            // Imposta i tratti di personalit� sul componente SmartStudentController
            SmartStudentController studentController = student.GetComponent<SmartStudentController>();
            if (studentController != null)
            {
                studentController.personality = randomPersonality;
                studentController.intelligence = randomIntelligence;
                studentController.interest = randomInterest;
                studentController.happiness = randomHappiness;
                studentController.profile = profiles[i];
                if (useRoster)
                {
                    // classe fissata da uno studio: id e voce dello studio (null nelle classi della home)
                    studentController.studyId = roster[i].studyId;
                    studentController.studyVoice = roster[i].voice;
                }
            }

            // Aggiorna la lista di studenti condivisa in rete
            string studentString = JsonUtility.ToJson(studentList);
            photonView.RPC("SetStudentData", RpcTarget.OthersBuffered, studentString);
        }
    }

    // Legge le sedie dalla scena e le raggruppa in file, dalla più vicina alla lavagna
    private List<Seat> BuildSeats()
    {
        int n = chairs.transform.childCount;
        var seats = new List<Seat>(n);

        Vector3 centroid = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            centroid += chairs.transform.GetChild(i).position;
        }
        centroid /= n;

        // "Avanti" = dal centro dei banchi verso la lavagna (se non c'è, +Z)
        GameObject board = GameObject.Find("Board");
        Vector3 front = board != null ? board.transform.position - centroid : Vector3.forward;
        front.y = 0f;
        front = front.sqrMagnitude > 1e-4f ? front.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, front);

        float maxSide = 0.001f;
        for (int i = 0; i < n; i++)
        {
            Vector3 offset = chairs.transform.GetChild(i).position - centroid;
            var seat = new Seat
            {
                index = i,
                depth = Vector3.Dot(offset, front),
                side = Vector3.Dot(offset, right),
                taken = assignedSeats[i]
            };
            maxSide = Mathf.Max(maxSide, Mathf.Abs(seat.side));
            seats.Add(seat);
        }

        // Ordina dalla lavagna verso il fondo; un salto > rowGap inizia una nuova fila
        seats.Sort((a, b) => b.depth.CompareTo(a.depth));
        int row = 0;
        for (int i = 0; i < seats.Count; i++)
        {
            if (i > 0 && seats[i - 1].depth - seats[i].depth > rowGap)
            {
                row++;
            }
            seats[i].row = row;
            seats[i].lateral = Mathf.Abs(seats[i].side) / maxSide;
        }
        return seats;
    }

    // Restituisce, per ogni studente, l'indice della sedia (figlio di "chairs"), o -1 se finite
    private int[] AssignSeats(float[] outgoing)
    {
        List<Seat> seats = BuildSeats();
        int studentCount = outgoing.Length;

        // Quante file usa la classe: le prime che contengono studentCount / roomDensity posti (almeno 2)
        int rowCount = seats[seats.Count - 1].row + 1;
        int[] seatsPerRow = new int[rowCount];
        foreach (Seat s in seats)
        {
            seatsPerRow[s.row]++;
        }
        int needed = Mathf.CeilToInt(studentCount / Mathf.Max(0.05f, roomDensity));
        int capacity = 0, usedRows = 0;
        while (usedRows < rowCount && capacity < needed)
        {
            capacity += seatsPerRow[usedRows++];
        }
        usedRows = Mathf.Clamp(Mathf.Max(usedRows, 2), 1, rowCount);

        float[] noise = new float[seats.Count];
        for (int i = 0; i < noise.Length; i++)
        {
            noise[i] = Random.Range(0f, seatNoise);
        }

        // Scelgono prima i più estroversi
        int[] order = new int[studentCount];
        for (int i = 0; i < studentCount; i++) order[i] = i;
        System.Array.Sort(order, (a, b) => outgoing[b].CompareTo(outgoing[a]));

        int[] result = new int[studentCount];
        for (int rank = 0; rank < studentCount; rank++)
        {
            int k = order[rank];
            float t = outgoing[k];
            // La fila ideale dipende dalla posizione in classifica, così la prima fila si riempie
            // sempre coi più estroversi di QUESTA classe, anche se sono tutti simili
            float targetRow = (float)rank / Mathf.Max(1, studentCount - 1) * (usedRows - 1);
            float neighborCost = shyNeighborPenalty * (1f - t) - outgoingNeighborBonus * t;

            int best = -1;
            float bestCost = float.MaxValue;
            for (int i = 0; i < seats.Count; i++)
            {
                Seat s = seats[i];
                if (s.taken) continue;

                int neighbors = 0;
                foreach (Seat o in seats)
                {
                    if (o.taken && o.row == s.row && Mathf.Abs(o.side - s.side) < neighborDistance)
                    {
                        neighbors++;
                    }
                }

                float cost = Mathf.Abs(s.row - targetRow)
                           + lateralWeight * s.lateral
                           + neighbors * neighborCost
                           + noise[i];
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = i;
                }
            }

            if (best < 0)
            {
                result[k] = -1;
                continue;
            }
            seats[best].taken = true;
            result[k] = seats[best].index;
        }
        return result;
    }

    // Metodo pubblico chiamato in ConnectToServer.cs per impostare il numero di studenti
    public void SetStudentNumber(int number)
    {
        studentNumber = number;
    }

    // Studenti già decisi nella home (stesso ordine dello spawn); null per tornare allo slider
    public void SetRoster(List<StudentSpec> students)
    {
        roster = students;
    }

    public void SetParticipationLevel(float value)
    {
        participationLevel = Mathf.Clamp01(value);
    }

    private int AdaptTraitFromSlider(float sliderValue)
    {
        sliderValue = Mathf.Clamp01(sliderValue);

        // zona neutra
        if (sliderValue >= 0.4f && sliderValue <= 0.6f)
        {
            return UnityEngine.Random.Range(1, 6); // 1..5
        }

        // verso il minimo
        if (sliderValue < 0.4f)
        {
            if (sliderValue <= 0.15f)
                return 1;

            if (sliderValue <= 0.30f)
                return UnityEngine.Random.Range(1, 3); // 1..2

            return UnityEngine.Random.Range(1, 4); // 1..3
        }

        // verso il massimo
        if (sliderValue > 0.6f)
        {
            if (sliderValue >= 0.85f)
                return UnityEngine.Random.Range(4, 6); // 4..5

            if (sliderValue >= 0.70f)
                return UnityEngine.Random.Range(3, 6); // 3..5

            return UnityEngine.Random.Range(2, 5); // 2..4
        }

        return UnityEngine.Random.Range(1, 6);
    }

    [PunRPC]
    public void SetStudentData(string studentString)
    {
        studentList = JsonUtility.FromJson<List<Student>>(studentString);

        foreach (Student student in studentList)
        {
            GameObject studentObject = PhotonNetwork.Instantiate("Student", student.studentPosition, Quaternion.identity);

            // Imposta i tratti di personalit� su SmartStudentController
            SmartStudentController studentController = studentObject.GetComponent<SmartStudentController>();
            if (studentController != null)
            {
                studentController.personality = student.personality;
                studentController.intelligence = student.intelligence;
                studentController.interest = student.interest;
                studentController.happiness = student.happiness;
            }
        }
    }
}

// Classe per rappresentare uno studente con posizione e tratti di personalit�
[System.Serializable]
class Student
{
    public Vector3 studentPosition;
    public Personality personality;
    public Intelligence intelligence;
    public Interest interest;
    public Happiness happiness;

    public Student(Vector3 position, Personality personalityType, Intelligence intelligenceLevel, Interest interestLevel, Happiness happinessLevel)
    {
        studentPosition = position;
        personality = personalityType;
        intelligence = intelligenceLevel;
        interest = interestLevel;
        happiness = happinessLevel;
    }
}
