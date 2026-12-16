using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// "Sto scrivendo?": chat (Invio), parlato scritto (T, imposta anche textChat.isSelected), lavagna, o un altro campo di
// testo con il cursore dentro. Le scorciatoie da tastiera (Z, X, P, frecce...) lo controllano prima di reagire.
public static class KeyboardFocus
{
    private static TextChat chat;

    public static bool IsTyping
    {
        get
        {
            if (chat == null) chat = Object.FindAnyObjectByType<TextChat>();
            if (chat != null && (chat.isSelected || chat.speechInputActive)) return true;
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null || !selected.activeInHierarchy) return false;
            TMP_InputField tmp = selected.GetComponent<TMP_InputField>();
            if (tmp != null) return tmp.isFocused;
            InputField legacy = selected.GetComponent<InputField>();
            return legacy != null && legacy.isFocused;
        }
    }
}
