using UnityEngine;
using Photon.Pun;
using TMPro;
using UnityEngine.UI;
using Photon.Realtime;
using UnityEngine.SceneManagement;
using ExitGames.Client.Photon;

public static class SerializableColor
{
    public static byte[] Serialize(object obj)
    {
        Color32 color = (Color32)obj;
        byte[] bytes = new byte[4];
        bytes[0] = color.r;
        bytes[1] = color.g;
        bytes[2] = color.b;
        bytes[3] = color.a;
        return bytes;
    }

    public static object Deserialize(byte[] bytes)
    {
        Color32 color = new Color32();
        color.r = bytes[0];
        color.g = bytes[1];
        color.b = bytes[2];
        color.a = bytes[3];
        return color;
    }
}

public class ConnectToServer : MonoBehaviourPunCallbacks
{
    public TMP_InputField nameInputField;
    public TMP_InputField passwordInputField;
    public TMP_InputField studentNumberInputField;
    public Toggle isTextOnlyToggle;
    public Slider interactionSlider;

    public GameObject initialGUI;
    public GameObject loggedGUI;

    public Button hostButton;
    public Button clientButton;
    public Button quitButton;
    public Button leaveButton;
    public Button editButton;

    public AudioSource buttonClick;    

    public PhotonView player;
    private QuestionDispatcher questionDispatcher;
    private SpawnStudents studentSpawner;
    private HomeMenu homeMenu;
    void Start()
    {
        //PhotonNetwork.OfflineMode = true;
        questionDispatcher = GameObject.Find("QuestionDispatcher").GetComponent<QuestionDispatcher>();
        studentSpawner = GameObject.Find("StudentSpawner").GetComponent<SpawnStudents>();

        PhotonNetwork.ConnectUsingSettings();
        loggedGUI.SetActive(false);
        CreateVRToggle();
        if (GetComponent<VRShutdown>() == null) gameObject.AddComponent<VRShutdown>();

        //clientButton.enabled = false;
        //hostButton.enabled = false;

        hostButton.onClick.AddListener(() => {
            buttonClick.Play();

            if (nameInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a name!");
                nameInputField.placeholder.GetComponent<TMP_Text>().text = "Inserisci il tuo nome!";
                return;
            }
            else if(passwordInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a topic!");
                passwordInputField.placeholder.GetComponent<TMP_Text>().text = "Inserisci l'argomento della lezione!";
                return;
            }

            else if (homeMenu != null && StudySession.Enabled)
            {
                // login con codice docente: codice -> sessione del server -> slide in quella sessione -> stanza
                if (!preparingLesson) StartCoroutine(StudyCreate());
            }
            else if (homeMenu != null)
            {
                // prima le slide scelte nella home (caricate sul server per questo argomento), poi la stanza
                if (!preparingLesson) StartCoroutine(PrepareSlidesThenCreate());
            }
            else CreateLesson();
        });

        clientButton.onClick.AddListener(() => {
            buttonClick.Play();

            if (nameInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a name!");
                nameInputField.placeholder.GetComponent<TMP_Text>().text = "Inserisci il tuo nome!";
                return;
            }
            else if (passwordInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a topic!");
                passwordInputField.placeholder.GetComponent<TMP_Text>().text = "Inserisci l'argomento della lezione!";
                return;
            }
            else 
                SessionManager.Instance.SetSubject(passwordInputField.text);
                SessionManager.Instance.SetParticipationLevel(interactionSlider.value);
                JoinRoom(passwordInputField.text);
        });

        quitButton.onClick.AddListener(() => {
            buttonClick.Play();
            Application.Quit();
        });

        leaveButton.onClick.AddListener(() => {
            buttonClick.Play();
            Leave();
        });

        editButton.onClick.AddListener(() => {
            buttonClick.Play();
            Destroy(gameObject);
            SceneManager.LoadScene("CharacterEditor");
        });

        // Home ridisegnata + "Configura classe" (riusa i controlli qui sopra, stessi listener)
        homeMenu = gameObject.AddComponent<HomeMenu>();
        homeMenu.Init(this, vrToggle);

        // codice revocato a lezione in corso (403 "Codice non più valido"): messaggio e lezione chiusa
        StudySession.Revoked += OnCodeRevoked;
    }

    void OnDestroy()
    {
        StudySession.Revoked -= OnCodeRevoked;
    }

    private void OnCodeRevoked(string error)
    {
        string message = string.IsNullOrEmpty(error) ? "Codice non più valido" : error;
        Logger.Instance.LogError($"{message}: la lezione è stata chiusa.");
        if (PhotonNetwork.InRoom) Leave();
        if (homeMenu != null) homeMenu.ShowCodeMessage($"{message}: lezione chiusa");

    }

    // Crea la stanza con la classe configurata (dopo eventuali slide).
    // fixedRoster: con il login a codice, la classe già decisa (dallo studio, o dalla home con id e voci assegnati).
    private void CreateLesson(System.Collections.Generic.List<StudentSpec> fixedRoster = null)
    {
        // la classe configurata nella home decide numero e caratteristiche degli studenti
        if (homeMenu != null)
        {
            homeMenu.ApplyToForm(studentNumberInputField, interactionSlider);
            studentSpawner.SetRoster(fixedRoster ?? homeMenu.BuildRoster());
            if (fixedRoster != null) studentNumberInputField.text = fixedRoster.Count.ToString();
        }

        int studentNumber;
        bool isTextOnly = isTextOnlyToggle.isOn;

        int chairNumber = GameObject.Find("chairs").transform.childCount;

        if (studentNumberInputField.text == "")
        {
            studentNumber = 0;
        }

        else if (!int.TryParse(studentNumberInputField.text, out studentNumber))
        {
            Logger.Instance.LogError("Invalid number of students!");
            studentNumberInputField.placeholder.GetComponent<TMP_Text>().text = "Invalid number!";
            return;
        }

        else if((studentNumber > chairNumber) || (chairNumber < 0))
        {
            Logger.Instance.LogError("Not enough chairs for all students!");
            studentNumberInputField.placeholder.GetComponent<TMP_Text>().text = "Max: " + chairNumber;
            return;
        }

        Debug.Log("Student number: " + studentNumber);
        SessionManager.Instance.SetSubject(passwordInputField.text);
        // Il server (classe Student, slider "legacy") sposta i tratti in base a participation_level.
        // Con la classe configurata nella home i tratti di ogni studente sono già quelli voluti:
        // 0.5 = neutro, altrimenti verrebbero contati due volte (a 1.0 tutti diventano 4-5).
        SessionManager.Instance.SetParticipationLevel(homeMenu != null ? 0.5f : interactionSlider.value);
        studentSpawner.SetParticipationLevel(interactionSlider.value);
        CreateRoom(passwordInputField.text, studentNumber, isTextOnly);
    }

    private bool preparingLesson;

    private System.Collections.IEnumerator PrepareSlidesThenCreate()
    {
        preparingLesson = true;
        hostButton.interactable = false;
        if (homeMenu.SlidesBusy) Logger.Instance.LogInfo("Aspetto che le slide finiscano di caricarsi...");
        yield return homeMenu.PrepareSlides(passwordInputField.text);
        hostButton.interactable = true;
        preparingLesson = false;
        CreateLesson();
    }

    // ---------------- login con codice docente (StudySession) ----------------

    private System.Collections.IEnumerator StudyCreate()
    {
        preparingLesson = true;
        hostButton.interactable = false;
        try
        {
            // 1. il codice (se non è già stato verificato uscendo dal campo)
            while (homeMenu.CheckingCode) yield return null;
            if (!StudySession.Verified || StudySession.Code != StudySession.Normalize(homeMenu.CodeText))
                yield return homeMenu.VerifyCode();
            if (!StudySession.Verified)
            {
                Logger.Instance.LogError(homeMenu.CodeText.Trim().Length == 0
                    ? "Scrivi il codice docente per creare la lezione."
                    : "Codice docente non valido: la lezione non parte.");
                yield break;
            }

            // 2. la classe del codice: già salvata (dal web o da una lezione VR precedente), oppure quella configurata
            //    nella home, che adesso viene salvata per questo codice e da qui in poi è la stessa per web e VR
            if (!StudySession.HasFixedClass)
            {
                var mine = homeMenu.BuildRoster();
                if (mine.Count < 1 || mine.Count > StudySession.MaxClass)
                {
                    Logger.Instance.LogError($"La classe deve avere da 1 a {StudySession.MaxClass} studenti (ora {mine.Count}).");
                    yield break;
                }
                foreach (StudentSpec s in mine) s.voice = SimlearnBackend.VoiceFor(s.name, s.female);
                Logger.Instance.LogInfo("Salvo la classe per questo codice...");
                StudySession.SaveResult saved = StudySession.SaveResult.Failed;
                string saveError = null;
                yield return StudySession.SaveClass(mine, (r, e) => { saved = r; saveError = e; });
                if (saved == StudySession.SaveResult.AlreadySaved)
                    Logger.Instance.LogWarning("La classe di questo codice era già stata salvata (sul web o in VR): uso quella.");
                else if (saved == StudySession.SaveResult.Saved)
                    Logger.Instance.LogInfo($"Classe salvata per il codice {StudySession.Code}: web e VR useranno questa.");
                else
                {
                    Logger.Instance.LogError($"Classe non salvata: {saveError}");
                    homeMenu.ShowCodeMessage($"Classe non salvata: {saveError}");
                    yield break;
                }
                homeMenu.RefreshCode();
            }
            var roster = new System.Collections.Generic.List<StudentSpec>(StudySession.FixedClass);
            int chairs = GameObject.Find("chairs").transform.childCount;
            if (roster.Count > chairs)
            {
                Logger.Instance.LogWarning($"Lo studio ha {roster.Count} studenti ma in aula ci sono {chairs} sedie: ne entrano {chairs}.");
                roster.RemoveRange(chairs, roster.Count - chairs);
            }

            // 3. la sessione del server (il config finisce nel database così com'è)
            string pdf = homeMenu.SlidesPdfPath;
            if (pdf == null && StudySession.SlidesRequired)
            {
                Logger.Instance.LogError("Lo studio chiede le slide: scegli il PDF della lezione prima di crearla.");
                yield break;
            }
            var config = StudySession.BuildConfig(passwordInputField.text.Trim(), roster, pdf != null ? homeMenu.SlidesLocalPages : 0,
                                                  pdf != null ? System.IO.Path.GetFileName(pdf) : null,
                                                  vrToggle != null && vrToggle.isOn);
            bool ok = false;
            string error = null;
            Logger.Instance.LogInfo("Apro la lezione sul server...");
            yield return StudySession.OpenSession(config, (o, e) => { ok = o; error = e; });
            if (!ok)
            {
                Logger.Instance.LogError($"Lezione non aperta: {error}");
                if (!StudySession.Verified) homeMenu.ShowCodeMessage(error ?? "Codice non più valido");
                yield break;
            }

            // 4. le slide scelte nella home, nella sessione appena aperta
            if (pdf != null)
            {
                Logger.Instance.LogInfo("Carico le slide...");
                yield return homeMenu.UploadSlidesForSession(StudySession.SessionId);
                StudyLog.Pdf(pdf); // facoltativo (sezione 7)
            }

            // 5. la stanza (il session_id passa agli altri client nelle proprietà della stanza)
            CreateLesson(roster);
        }
        finally
        {
            hostButton.interactable = true;
            preparingLesson = false;
        }
    }

    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        base.OnCreateRoomFailed(returnCode, message);
        if (StudySession.Owner)
        {
            // la sessione aperta non serve più: la prossima volta se ne apre un'altra
            Logger.Instance.LogError($"Stanza non creata ({message}).");
            StudySession.EndLesson();
        }
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        photonView.RPC("NotifyNewMaster", RpcTarget.All, newMasterClient.NickName);
    }    

    public override void OnConnectedToMaster()
    {
        Logger.Instance.LogInfo("Connected to Master");
        hostButton.enabled = true;
        clientButton.enabled = true;

    }

    public override void OnJoinedRoom()
    {
        PhotonNetwork.NickName = nameInputField.text;
        SetCustomProperties();

        initialGUI.SetActive(false);
        loggedGUI.SetActive(true);
        GameObject myPlayer = PhotonNetwork.Instantiate(player.name, Vector3.zero, Quaternion.identity);

        Transform playerCam = GameObject.FindWithTag("MainCamera").transform;
        if (playerCam != null)
        {
            CameraController followScript = playerCam.GetComponent<CameraController>();
            if (followScript != null)
            {
                followScript.target = myPlayer;
            }
        }

        VRSession.Requested = vrToggle != null && vrToggle.isOn;
        if (VRSession.Requested)
            StartCoroutine(EnterVR(myPlayer));
    }

    // ---------------- VR ----------------

    private Toggle vrToggle;

    // Toggle "VR" nel menu, sotto Create/Connect (clonato dal toggle "text only" per avere lo stesso stile)
    private void CreateVRToggle()
    {
        if (isTextOnlyToggle == null) return;
        GameObject go = Instantiate(isTextOnlyToggle.gameObject, isTextOnlyToggle.transform.parent, false);
        go.name = "VRToggle";
        go.SetActive(true);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchoredPosition = new Vector2(0f, -58f);
        rt.localScale = Vector3.one * 0.4f;

        vrToggle = go.GetComponent<Toggle>();
        vrToggle.onValueChanged.RemoveAllListeners();
        vrToggle.isOn = false;

        TMP_Text tmp = go.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = "VR (visore OpenXR)";
        Text legacy = go.GetComponentInChildren<Text>(true);
        if (legacy != null) legacy.text = "VR (visore OpenXR)";
    }

    private System.Collections.IEnumerator EnterVR(GameObject myPlayer)
    {
        Logger.Instance.LogInfo("Accendo il visore...");
        yield return VRSession.Start();
        if (VRSession.Active && myPlayer != null && myPlayer.GetComponent<VRRig>() == null)
            myPlayer.AddComponent<VRRig>();
    }

    private void CreateRoom(string name, int studentNumber, bool isTextOnly)
    {
        // Set the number of students to spawn
        studentSpawner.SetStudentNumber(studentNumber);

        // Set the text only mode
        questionDispatcher.SetIsTextOnly(isTextOnly);

        var options = new RoomOptions() { BroadcastPropsChangeToAll = true, EmptyRoomTtl = 0, CleanupCacheOnLeave = true };
        if (StudySession.Owner)
        {
            // gli altri client usano la stessa sessione del server (SimlearnBackend.SessionId)
            options.CustomRoomProperties = new ExitGames.Client.Photon.Hashtable { { StudySession.RoomKey, StudySession.SessionId } };
        }
        PhotonNetwork.CreateRoom(name, options);

        // Start the student model with room name as topic
        //questionDispatcher.StartStudent(name);

        LogManager.Instance.LogInfo($"{nameInputField.text} created room {name}");
        Presenter.Instance.presenterID = PhotonNetwork.LocalPlayer.UserId;
    }

    private void JoinRoom(string roomName)
    {
        PhotonNetwork.JoinRoom(roomName);
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        Logger.Instance.LogInfo($"<color=yellow>{otherPlayer.NickName}</color> left the room");
        LogManager.Instance.LogInfo($"{otherPlayer.NickName} left the room");
    }

    private void Leave()
    {
        if (StudySession.Owner)
        {
            // fine lezione per lo studio: ultimi eventi + lesson_end, poi la sessione si chiude (il codice resta)
            StudentHandler handler = FindAnyObjectByType<StudentHandler>();
            StudyLog.LessonEnd(handler != null ? handler.UnansweredCount : 0);
            StudySession.EndLesson();
        }
        PhotonNetwork.LeaveRoom(becomeInactive: false);
        initialGUI.SetActive(true);
        loggedGUI.SetActive(false);

        if (homeMenu != null) homeMenu.ResetPlaceholders();
        Cursor.lockState = CursorLockMode.None;
    }

    private void SetCustomProperties()
    {
        PhotonPeer.RegisterType(typeof(Color32), (byte)'C', SerializableColor.Serialize, SerializableColor.Deserialize);
    }

    [PunRPC]
    public void NotifyRpc(string msg)
    {
        Logger.Instance.LogInfo(msg);
    }

    [PunRPC]
    public void NotifyNewMaster(string name)
    {
        Logger.Instance.LogInfo("Old room owner disconnected. New owner is now <color=yellow>" + name + "</color>.");
    }
}
