using UnityEngine;
using System.Collections;
using Photon.Pun;
using Photon.Realtime;
using System;
using TMPro;
using System.Collections.Generic;

public class SmartStudentController : MonoBehaviourPun
{
    public AudioSource question;
    private Animator animatorController;
    private bool isHandRaised;
    private GameObject volumeIcon;
    private PhotonView textChatView;

    // Tratti di personalit� per ogni studente
    public Personality personality;
    public Intelligence intelligence;
    public Interest interest;
    public Happiness happiness;

    // Le 12 caratteristiche (StudentProfile): i 4 tratti qui sopra ne sono la sintesi. Impostate da SpawnStudents;
    // se mancano (studente creato senza la home) si ricavano dai 4 tratti.
    [NonSerialized] public StudentProfile profile;
    public StudentProfile Profile
    {
        get
        {
            if (profile == null || !profile.IsValid)
                profile = StudentProfile.FromTraits((int)personality, (int)intelligence, (int)interest, (int)happiness);
            return profile;
        }
    }

    private float questionTriggerProbability;
    private QuestionDispatcher questionDispatcher;
    private Queue<AudioClip> audioQueue = new Queue<AudioClip>();
    private Queue<string> stringQueue = new Queue<string>();
    private Queue<string> idQueue = new Queue<string>();   // id di ogni battuta (question_id per il log dello studio)
    private TMP_Text overhead;
    private TMP_Text rollDisplay; // Aggiunto per visualizzare il roll
    private TextChat textChat;

    // Identita' stabile per il server (memoria personale e scambio diretto).
    // Con un codice studio l'id e la voce sono quelli dello studio (StudySession), impostati da SpawnStudents.
    [NonSerialized] public string studyId;
    [NonSerialized] public string studyVoice;
    public string StudentId => !string.IsNullOrEmpty(studyId) ? studyId : photonView.ViewID.ToString();
    public string Voice => !string.IsNullOrEmpty(studyVoice) ? studyVoice : SimlearnBackend.VoiceFor(StudentId, IsFemale);
    // Nome simulato (StudentNames, scelto in StudentApperance); finché non c'è, i tratti
    public string StudentName { get; private set; }
    // Genere (per la voce): deciso da StudentApperance insieme al nome; null se non si sa
    public bool? IsFemale { get; private set; }
    public string DisplayName => string.IsNullOrEmpty(StudentName) ? $"{personality}, {interest} Student" : StudentName;
    public bool IsSpeaking => question != null && question.isPlaying;
    public bool IsHandRaised => isHandRaised;

    // Domanda pronta in coda (audio + testo) e da dove è nata: serve per capire se è invecchiata
    public bool HasPendingQuestion => audioQueue.Count > 0;
    public string PendingQuestionText => stringQueue.Count > 0 ? stringQueue.Peek() : null;
    public string PendingQuestionId => idQueue.Count > 0 ? idQueue.Peek() : null;
    // Per il log dello studio: quando ha alzato la mano, quando il prof gli ha parlato, come gli è stata data la parola
    public float HandRaisedAt { get; private set; } = -1f;
    private float spokenToAt = -1f;
    [NonSerialized] public string NextVia;
    public string QuestionTrigger { get; private set; }   // parole del professore che l'hanno fatta nascere
    public int QuestionStamp { get; private set; }        // ClassTimeline.Turn quando è stata chiesta al server
    public bool QuestionIsStale => HasPendingQuestion && ClassTimeline.Turn > QuestionStamp;
    private float questionRequestedAt = -999f;
    // richiesta partita e non ancora tornata (il server ci mette pochi secondi; dopo 30 s la considero persa)
    public bool QuestionInFlight => Time.time - questionRequestedAt < 30f;


    void Start()
    {
        textChat = GameObject.Find("TextChat").GetComponent<TextChat>();
        volumeIcon = transform.Find("PlayerOverhead").Find("VolumeIcon").gameObject;
        question = gameObject.AddComponent<AudioSource>();
        // le voci del server sono poche: un tono leggermente diverso per ognuno, così non sembrano tutti uguali
        question.pitch = UnityEngine.Random.Range(0.96f, 1.04f);
        animatorController = GetComponent<Animator>();

        // Il prefab ha un secondo Animator su "PlayerMesh" (controller del giocatore, idle in piedi)
        // che muove le stesse ossa: a seconda dell'ordine di valutazione circa 1 studente su 3
        // restava in piedi. Lo spengo, così comanda solo l'Animator dello studente (seduto).
        foreach (Animator other in GetComponentsInChildren<Animator>(true))
        {
            if (other != animatorController) other.enabled = false;
        }
        questionDispatcher = GameObject.Find("QuestionDispatcher").GetComponent<QuestionDispatcher>();

        isHandRaised = false;
        volumeIcon.SetActive(false);

        // contorno giallo quando alza la mano, azzurro quando ha la parola
        if (GetComponent<StudentHighlight>() == null) gameObject.AddComponent<StudentHighlight>();
        // cenni della testa a tempo con la voce e sguardo verso il professore
        if (GetComponent<StudentTalkMotion>() == null) gameObject.AddComponent<StudentTalkMotion>();

        questionTriggerProbability = CalculateQuestionProbability();
        overhead = transform.Find("PlayerOverhead").Find("PlayerName").gameObject.GetComponent<TMP_Text>();
        overhead.textWrappingMode = TextWrappingModes.NoWrap;
        UpdateOverhead();

        // Display roll value
        rollDisplay = transform.Find("PlayerOverhead").Find("RollDisplay").GetComponent<TMP_Text>();

    }

    // Chiamato da StudentApperance quando il nome è deciso (master) o ricevuto (altri client)
    public void SetName(string studentName, bool? female = null)
    {
        StudentName = studentName;
        IsFemale = female;
        UpdateOverhead();
    }

    // Etichetta compatta: nome in grande, sotto tratti e probabilità di fare domande
    private void UpdateOverhead()
    {
        if (overhead == null) return; // Start non ancora eseguito: lo farà lui
        string traits = $"{Pretty(personality.ToString())} · {Pretty(interest.ToString())} · {questionTriggerProbability * 100f:0}%";
        overhead.text = string.IsNullOrEmpty(StudentName)
            ? $"{traits}"
            : $"<b>{StudentName}</b>\n<size=60%><alpha=#B0>{traits}</size>";
    }

    void LateUpdate()
    {
        animatorController.SetBool("HandRaised", isHandRaised);
    }

    // "SLIGHTLY_INTERESTED" -> "Slightly interested"
    private static string Pretty(string enumName)
    {
        string s = enumName.Replace('_', ' ').ToLowerInvariant();
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
    }

    private float CalculateQuestionProbability()
    {
        // formula di Marco: 0.1 + (interesse + motivazione + concentrazione - 3) / 48  ->  da 0.10 a 0.35
        return Profile.QuestionProbability;
    }

    public bool Roll()
    {
        float roll = UnityEngine.Random.value;
        rollDisplay.text = $"\nRoll: {roll:F2}"; // Mostra il roll nell'overhead
        return (roll <= questionTriggerProbability);
    }

    // Parlato scritto dal docente: stesso "roll" dell'audio
    public bool EvaluateTextForQuestion(string spokenText)
    {
        if (Roll())
        {
            RequestClassReply(spokenText);
            return true;
        }
        return false;
    }

    // Chiede al server la sua battuta per la classe, senza tiro: una domanda, o una risposta se il prof
    // ha fatto una domanda alla classe (decide il server, che può anche lasciarlo zitto)
    public void RequestClassReply(string spokenText)
    {
        QuestionTrigger = spokenText;
        QuestionStamp = ClassTimeline.Turn;
        questionRequestedAt = Time.time;
        questionDispatcher.AddTextQuestionRequest(spokenText, this, personality, intelligence, interest, happiness);
    }

    // Cosa c'è in coda: una risposta a una domanda del prof (numeretto verde) o una domanda; e per il log il tipo
    public bool PendingIsAnswer { get; private set; }
    private string pendingMeta;
    public void SetPendingInfo(bool isAnswer, string meta)
    {
        PendingIsAnswer = isAnswer;
        pendingMeta = meta;
    }

    // La domanda è arrivata dal server (o è stata scartata): non più "in volo"
    public void QuestionArrived()
    {
        questionRequestedAt = -999f;
    }

    // Abbassa la mano e dimentica la domanda pronta (già fatta da un altro, o non più sensata)
    public void DropPendingQuestion()
    {
        audioQueue.Clear();
        stringQueue.Clear();
        idQueue.Clear();
        PendingIsAnswer = false;
        pendingMeta = null;
        questionRequestedAt = -999f;
        if (isHandRaised && photonView.IsMine)
        {
            isHandRaised = false;
            photonView.RPC("PlayAnimation", RpcTarget.All, "Idle");
        }
        isHandRaised = false;
    }

    // Sostituisce la domanda pronta con una nuova (rigenerata al momento in cui viene chiamato)
    public void ReplacePendingQuestion(AudioClip clip, string text, string questionId = null)
    {
        string oldId = PendingQuestionId;
        audioQueue.Clear();
        stringQueue.Clear();
        idQueue.Clear();
        audioQueue.Enqueue(clip);
        stringQueue.Enqueue(text);
        idQueue.Enqueue(questionId ?? oldId);
    }

    // Chiamato dal professore senza aver alzato la mano: risponde alla domanda che gli ha fatto
    public void AnswerWhenCalled(string professorText)
    {
        spokenToAt = Time.realtimeSinceStartup;
        questionDispatcher.AddTextQuestionRequest(professorText, this, personality, intelligence, interest, happiness, "called");
    }

    // Ha la parola e il professore gli ha risposto: niente tiro, risponde lui
    public void ReplyToProfessor(string professorText)
    {
        spokenToAt = Time.realtimeSinceStartup;
        questionDispatcher.AddTextQuestionRequest(professorText, this, personality, intelligence, interest, happiness, "followup");
    }

    public void EnqueueAudioResponse(AudioClip responseAudio, bool raiseHand = true)
    {
        audioQueue.Enqueue(responseAudio);
        if (raiseHand) RaiseHand();
    }

    public void EnqueueTextResponse(string responseText, string questionId = null)
    {
        stringQueue.Enqueue(responseText);
        idQueue.Enqueue(questionId);
    }

    // Metodo modificato per riprodurre solo quando chiamato da StudentHandler
    // newThread: true quando prende la parola dalla coda (nuovo scambio), false nelle repliche
    public void TriggerPlayNextAudio(bool newThread = true)
    {
        // This order is important to ensure the text will be sent first
        // Because it checks if the audio is playing before sending the next question
        SendNextQuestion(newThread);
        PlayNextAudio();
    }

    private void PlayNextAudio()
    {
        if (!question.isPlaying && audioQueue.Count > 0)
        {
            question.clip = audioQueue.Dequeue();
            question.Play();
            animatorController.SetBool("IsTalking", true);
            volumeIcon.SetActive(true);
            isHandRaised = false;
            // la mano alzata scendeva solo a fine ciclo della clip (fino a ~6 s dopo l'inizio della domanda)
            int upper = animatorController.GetLayerIndex("Upper Body");
            if (photonView.IsMine && upper >= 0 && !animatorController.GetCurrentAnimatorStateInfo(upper).IsName("Talking"))
            {
                photonView.RPC("PlayAnimation", RpcTarget.All, "Talking");
            }
            StartCoroutine(StopTalkingAnimation(question.clip.length));
        }
    }

    private void SendNextQuestion(bool newThread)
    {

        if (!question.isPlaying && stringQueue.Count > 0)
        {
            Debug.Log("Sending next question");
            string questionText = stringQueue.Dequeue();
            string questionId = idQueue.Count > 0 ? idQueue.Dequeue() : null;
            Debug.Log("Question: " + questionText);
            LogSpoke(questionId, questionText);
            photonView.RPC("WriteQuestionInChat", RpcTarget.All, questionText);
            if (pendingMeta != null)
            {
                // solo nel file di log della lezione (per l'analisi), non nella chat a schermo
                LogManager.Instance.LogInfo($"[{DisplayName}] tipo: {pendingMeta}");
                pendingMeta = null;
            }
            PendingIsAnswer = false;
            // entra nel trascritto della lezione solo quello che viene davvero detto in classe
            questionDispatcher.PostStudentSaid(this, questionText, newThread);
        }
    }

    // Log dello studio: l'audio parte adesso (SendNextQuestion precede sempre PlayNextAudio)
    private void LogSpoke(string questionId, string text)
    {
        string via = NextVia ?? "followup";
        NextVia = null;
        bool fromHand = via != "followup" && via != "called";
        float since = fromHand ? HandRaisedAt : spokenToAt;
        long waited = since >= 0f ? (long)((Time.realtimeSinceStartup - since) * 1000f) : -1;
        StudyLog.StudentSpoke(this, questionId, via, waited, text);
        if (fromHand) HandRaisedAt = -1f;
    }

    private IEnumerator StopTalkingAnimation(float clipLength)
    {
        yield return new WaitForSeconds(clipLength);
        volumeIcon.SetActive(false);
        volumeIcon.SetActive(false);
        animatorController.SetBool("IsTalking", false);

        if (audioQueue.Count > 0)
        {
            PlayNextAudio();
        }
        else if (photonView.IsMine)
        {
            photonView.RPC("PlayAnimation", RpcTarget.All, "Idle");
        }
    }

    void RaiseHand()
    {
        if (photonView.IsMine && !isHandRaised)
        {
            isHandRaised = true;
            HandRaisedAt = Time.realtimeSinceStartup;
            photonView.RPC("PlayAnimation", RpcTarget.All, "Hand Raise");
            photonView.RPC("NotifyHandRaised", RpcTarget.All); // Cambiato per corrispondere al metodo esistente
        }
    }


    [PunRPC]
    public void PlayAnimation(string animationName)
    {
        // sfumata invece del cambio secco (alzare/abbassare la mano, fine della domanda).
        // Mano e parlato stanno nel livello "Upper Body": lì, così l'idle seduto del corpo non riparte.
        int upper = animatorController.GetLayerIndex("Upper Body");
        int layer = upper >= 0 && animatorController.HasState(upper, Animator.StringToHash(animationName)) ? upper : -1;
        animatorController.CrossFadeInFixedTime(animationName, 0.25f, layer);
    }

    [PunRPC]
    public void NotifyHandRaised()
    {
        string msg = $"<color=\"yellow\">{DisplayName} </color>: Professor!";
        Logger.Instance.LogInfo(msg);
        LogManager.Instance.LogInfo(msg);
    }

    [PunRPC]
    public void WriteQuestionInChat(string question)
    {
        string msg = $"<color=\"yellow\">{DisplayName} </color>: {question}";
        Logger.Instance.LogInfo(msg);
        LogManager.Instance.LogInfo(msg); ;
    } 
}
