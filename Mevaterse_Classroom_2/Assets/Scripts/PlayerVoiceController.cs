using System;
using System.Threading;
using Photon.Voice.Unity;
using UnityEngine;
using TMPro;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public class PlayerVoiceController : MonoBehaviourPunCallbacks
{
    readonly string muteMsg = "<sprite index=2> \n     You are muted";
    readonly string unmuteMsg = "<sprite index=1> \n     Your mic is on!";

    private Recorder recorder;
    private TMP_Text info;
    private TMP_Text microphoneIndicator;
    private TMP_Text microphoneInfo;
    private PhotonView view;
    private TextChat textChat;

    public Speaker speaker;
    public AudioSource audioSource,
                    outputSource; // Audio source for the output audio
    public bool isTalking;
    private bool isTyping;

    private QuestionDispatcher questionDispatcher;
    private const float leniencyPeriod = 3.0f;
    private const int maxRecordingTime = 40;
    private const int minRecordingTime = 3;
    private float silenceTimer = 0.0f;

    // Parlato scritto (tasto T): un campo separato dalla chat il cui testo vale come voce
    private const KeyCode speechKey = KeyCode.T;
    private GameObject speechInputRoot;
    private TMP_InputField speechInput;
    private bool speechInputOpen;
    private PlayerController playerController;

    private void Start()
    {
        outputSource = gameObject.AddComponent<AudioSource>();
        recorder = GameObject.Find("VoiceManager").GetComponent<Recorder>();
        info = GameObject.Find("SoundState").GetComponent<TMP_Text>();
        microphoneIndicator = GameObject.Find("MicState").GetComponent<TMP_Text>();
        microphoneInfo = GameObject.Find("MicInfo").GetComponent<TMP_Text>();

        view = GetComponent<PhotonView>();
        textChat = GameObject.Find("TextChat").GetComponent<TextChat>();

        info.text = "";
        isTalking = false;
        isTyping = false;
        speaker.enabled = false;

        if (photonView.IsMine)
        {
            microphoneIndicator.text = muteMsg;
            if (Microphone.devices.Length > 0)
                microphoneInfo.text = $"Using: {Microphone.devices[0]}";

            playerController = GetComponent<PlayerController>();
            CreateSpeechInput();
        }
    }

    private void Update()
    {
        if (!view.IsMine) return;

        if (HandleSpeechInput()) return;

        // Tab, o grilletto destro in VR
        bool micToggle = Input.GetKeyUp(KeyCode.Tab) || VRInput.ToggleMic;
        if (micToggle && !speaker.enabled && !textChat.isSelected && !isTyping)
        {
            view.RPC("ToggleMicRpc", RpcTarget.All, true);
            microphoneIndicator.text = unmuteMsg;
        }
        else if (micToggle && speaker.enabled && !textChat.isSelected && !isTyping)
        {
            view.RPC("ToggleMicRpc", RpcTarget.All, false);
            microphoneIndicator.text = muteMsg;
        }

        if (speaker.enabled && recorder.LevelMeter.CurrentAvgAmp > 0.01f)
        {
            isTalking = true;
            info.text = "<color=\"green\">Transmitting audio</color>";
            if (Microphone.IsRecording(null))
            {
                silenceTimer = 0.0f;
            }
            else
            {
                Debug.Log("Starting recording");
                outputSource.clip = Microphone.Start(null, false, maxRecordingTime, 44100);
            }
        }
        else
        {
            isTalking = false;
            info.text = "";

            if (Microphone.IsRecording(null) && (Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId))
            {
                silenceTimer += Time.deltaTime;
            }
        }

        if (silenceTimer >= leniencyPeriod && (Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId))
        {
            StopRecording();
            silenceTimer = 0.0f;
        }
    }

    private void StopRecording()
    {
        Debug.Log("Stopping recording");

        if (Microphone.devices.Length == 0)
        {
            Debug.LogError("No microphone detected.");
            return;
        }

        int position = Microphone.GetPosition(null);
        Microphone.End(null);

        if (outputSource == null || outputSource.clip == null || position <= 0)
        {
            Debug.LogWarning("No audio data recorded.");
            return;
        }

        CorrectAudioClipLength(outputSource, position);

        if (outputSource.clip == null || outputSource.clip.length <= minRecordingTime)
        {
            Debug.Log("Audio clip is too short");
            return;
        }

        NotifyStudents(outputSource.clip); // Notifica agli studenti che la clip � pronta

        AudioClip.Destroy(outputSource.clip);
    }

    private void CorrectAudioClipLength(AudioSource audioClip, int position)
    {
        float[] soundData = new float[audioClip.clip.samples * audioClip.clip.channels];
        audioClip.clip.GetData(soundData, 0);

        float[] newData = new float[position * audioClip.clip.channels];
        Array.Copy(soundData, newData, newData.Length);

        AudioClip newClip = AudioClip.Create(audioClip.clip.name, position, audioClip.clip.channels, audioClip.clip.frequency, false);
        newClip.SetData(newData, 0);
        AudioClip.Destroy(audioClip.clip);
        audioClip.clip = newClip;
    }

    private void NotifyStudents(AudioClip audioClip)
    {
        // Trascritto una sola volta dal server, registrato nella lezione e poi instradato
        // (alla classe col "roll" di ogni studente, o allo studente che ha la parola)
        Dispatcher().SubmitProfessorSpeech(audioClip);
    }

    private QuestionDispatcher Dispatcher()
    {
        if (questionDispatcher == null)
            questionDispatcher = GameObject.Find("QuestionDispatcher").GetComponent<QuestionDispatcher>();
        return questionDispatcher;
    }

    [PunRPC]
    public void ToggleMicRpc(bool value)
    {
        speaker.enabled = value;
        audioSource.enabled = value;
    }

    // ---------------- Parlato scritto ----------------

    // Ritorna true mentre il campo e' aperto (blocca il resto dell'Update, es. Tab per il microfono)
    private bool HandleSpeechInput()
    {
        if (speechInput == null) return false;

        if (speechInputOpen)
        {
            if (Input.GetKeyUp(KeyCode.Escape))
            {
                CloseSpeechInput();
            }
            else if (Input.GetKeyUp(KeyCode.Return) || Input.GetKeyUp(KeyCode.KeypadEnter))
            {
                string spoken = speechInput.text.Trim();
                CloseSpeechInput();
                if (spoken.Length > 0) SpeakTypedText(spoken);
            }
            return true;
        }

        if (Input.GetKeyUp(speechKey) && CanOpenSpeechInput())
        {
            OpenSpeechInput();
            return true;
        }
        return false;
    }

    private bool CanOpenSpeechInput()
    {
        if (textChat.isSelected || isTyping) return false;
        if (playerController != null && playerController.isTyping) return false; // sta scrivendo sulla lavagna
        // Un altro campo di testo (tablet, lavagna...) ha gia' il focus
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && selected.GetComponent<TMP_InputField>() != null) return false;
        return true;
    }

    private void OpenSpeechInput()
    {
        speechInputOpen = true;
        speechInputRoot.SetActive(true);
        speechInput.text = "";
        textChat.isSelected = true;          // ferma movimento e scorciatoie come la chat
        textChat.speechInputActive = true;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(speechInput.gameObject);
        speechInput.ActivateInputField();
    }

    private void CloseSpeechInput()
    {
        speechInputOpen = false;
        speechInput.DeactivateInputField();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        speechInputRoot.SetActive(false);
        textChat.isSelected = false;
        textChat.speechInputActive = false;
        textChat.ignoreKeysUntilFrame = Time.frameCount; // l'Invio/Esc di questo frame non deve aprire la chat
    }

    private void SpeakTypedText(string spoken)
    {
        view.RPC("TypedSpeechRpc", RpcTarget.All, PhotonNetwork.NickName, spoken);

        // Come per il microfono: gli studenti reagiscono solo a quello che dice il presentatore
        if (Presenter.Instance.presenterID == PhotonNetwork.LocalPlayer.UserId)
        {
            Dispatcher().SubmitProfessorSpeech(spoken);
        }
        else
        {
            Logger.Instance.LogWarning("Gli studenti ascoltano solo il presentatore.");
        }
    }

    [PunRPC]
    public void TypedSpeechRpc(string sender, string spoken)
    {
        Logger.Instance.LogInfo($"<color=#7FD4FF>{sender} (voce)</color>: <i>{spoken}</i>");
        LogManager.Instance.LogInfo($"{sender} said (typed speech): \"{spoken}\"");
    }

    private void CreateSpeechInput()
    {
        GameObject canvasGO = new GameObject("TypedSpeechCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        CanvasScaler scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        // Pannello con etichetta + campo
        GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvasGO.transform, false);
        RectTransform prt = (RectTransform)panel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0f);
        prt.pivot = new Vector2(0.5f, 0f);
        prt.anchoredPosition = new Vector2(0, 120);
        prt.sizeDelta = new Vector2(960, 110);
        panel.GetComponent<Image>().color = new Color(0.05f, 0.09f, 0.16f, 0.88f);

        GameObject labelGO = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGO.transform.SetParent(panel.transform, false);
        RectTransform lrt = (RectTransform)labelGO.transform;
        lrt.anchorMin = new Vector2(0, 1); lrt.anchorMax = new Vector2(1, 1);
        lrt.pivot = new Vector2(0.5f, 1);
        lrt.anchoredPosition = new Vector2(0, -8);
        lrt.sizeDelta = new Vector2(-32, 30);
        TextMeshProUGUI label = labelGO.GetComponent<TextMeshProUGUI>();
        label.text = "<b>PARLA SCRIVENDO</b>  <color=#9AA8BD>- Invio per dirlo alla classe, Esc per annullare</color>";
        label.fontSize = 20;
        label.color = new Color(0.5f, 0.83f, 1f);

        GameObject field = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
        field.name = "TypedSpeechInput";
        field.transform.SetParent(panel.transform, false);
        RectTransform frt = (RectTransform)field.transform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(1, 0);
        frt.pivot = new Vector2(0.5f, 0);
        frt.anchoredPosition = new Vector2(0, 14);
        frt.sizeDelta = new Vector2(-32, 52);
        field.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.95f);

        speechInput = field.GetComponent<TMP_InputField>();
        speechInput.lineType = TMP_InputField.LineType.SingleLine;
        speechInput.characterLimit = 500;
        speechInput.pointSize = 24;
        speechInput.textComponent.color = new Color(0.08f, 0.1f, 0.14f);
        TextMeshProUGUI placeholder = speechInput.placeholder as TextMeshProUGUI;
        if (placeholder != null) placeholder.text = "Cosa vuoi dire alla classe?";

        speechInputRoot = canvasGO;
        speechInputRoot.SetActive(false);
    }
}
