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
                nameInputField.placeholder.GetComponent<TMP_Text>().text = "You must enter a name!";
                return;
            }
            else if(passwordInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a topic!");
                passwordInputField.placeholder.GetComponent<TMP_Text>().text = "You must enter a topic!";
                return;
            }

            else {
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
                SessionManager.Instance.SetParticipationLevel(interactionSlider.value);
                studentSpawner.SetParticipationLevel(interactionSlider.value);
                CreateRoom(passwordInputField.text, studentNumber, isTextOnly);
            }
        });

        clientButton.onClick.AddListener(() => {
            buttonClick.Play();

            if (nameInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a name!");
                nameInputField.placeholder.GetComponent<TMP_Text>().text = "You must enter a name!";
                return;
            }
            else if (passwordInputField.text == "")
            {
                Logger.Instance.LogError("You must enter a topic!");
                passwordInputField.placeholder.GetComponent<TMP_Text>().text = "You must enter a topic!";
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

        PhotonNetwork.CreateRoom(name, new RoomOptions() { BroadcastPropsChangeToAll = true, EmptyRoomTtl = 0, CleanupCacheOnLeave = true});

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
        PhotonNetwork.LeaveRoom(becomeInactive: false);
        initialGUI.SetActive(true);
        loggedGUI.SetActive(false);

        nameInputField.placeholder.GetComponent<TMP_Text>().text = "Enter player name...";
        passwordInputField.placeholder.GetComponent<TMP_Text>().text = "Enter password...";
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
