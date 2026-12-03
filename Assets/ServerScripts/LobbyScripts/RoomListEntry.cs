using UnityEngine;
using UnityEngine.UI;
using System;
using TMPro;
using ExitGames.Client.Photon;
using System.Security.Cryptography;
using System.Text;

public class RoomListEntry : MonoBehaviour
{
    [Header("UI refs")]
    public TextMeshProUGUI roomNameText;
    public TextMeshProUGUI playersText;
    public Button joinButton;

    [Header("Password UI (single-field variant)")]
    // У тебя поле пароля — отдельный InputField внутри строки (не отдельная панель).
    // Свяжи passwordToJoinInput и (опционально) passwordSubmitButton.
    public TMP_InputField passwordToJoinInput; // сам InputField (обязательно привязать если есть)
    public Button passwordSubmitButton;        // кнопка Submit рядом с полем (опционально)
    public TextMeshProUGUI passwordErrorText;  // (опционально) текст ошибки

    // internal
    private string roomName;
    private string storedPwHash = null;
    private bool pwProtected = false;
    private Action<string> onJoinCallback;

    void Awake()
    {
        if (GetComponent<RectTransform>() == null)
            gameObject.AddComponent<RectTransform>();

        // скрываем поле пароля по умолчанию (если задано)
        if (passwordToJoinInput != null) passwordToJoinInput.gameObject.SetActive(false);
        if (passwordErrorText != null) passwordErrorText.gameObject.SetActive(false);

        if (joinButton != null) joinButton.onClick.AddListener(OnJoinPressed);
        if (passwordSubmitButton != null) passwordSubmitButton.onClick.AddListener(OnPasswordSubmit);

        // подпишемся на Enter в поле (если TMP привязан)
        if (passwordToJoinInput != null)
        {
            passwordToJoinInput.onSubmit.AddListener((s) =>
            {
                // onSubmit вызывается при Enter — просто передаём на валидацию.
                OnPasswordSubmit();
            });
            // убедимся, что onEndEdit не мешает (не удаляем — но onSubmit достаточно)
        }
    }

    void OnDestroy()
    {
        if (joinButton != null) joinButton.onClick.RemoveListener(OnJoinPressed);
        if (passwordSubmitButton != null) passwordSubmitButton.onClick.RemoveListener(OnPasswordSubmit);

        if (passwordToJoinInput != null)
        {
            try { passwordToJoinInput.onSubmit.RemoveAllListeners(); } catch { }
        }
    }

    /// <summary>
    /// Заполняется каждый раз, когда приходит обновление комнаты.
    /// customProps может быть null (при первом вызове) — в последующих вызовах SetInfo придёт хэш.
    /// </summary>
    public void SetInfo(string name, int players, int maxPlayers, Action<string> onJoin, Hashtable customProps = null)
    {
        roomName = name;
        onJoinCallback = onJoin;

        Debug.Log($"[RoomListEntry] SetInfo '{name}' players {players}/{maxPlayers}");

        if (roomNameText != null) roomNameText.text = name;
        if (playersText != null) playersText.text = $"{players}/{maxPlayers}";

        // Сбрасываем UI ошибок, но не трогаем поле пароля видимым/невидимым - только при запросе Join показываем
        if (passwordErrorText != null) passwordErrorText.gameObject.SetActive(false);

        // Читаем custom props, если есть
        if (customProps != null)
        {
            bool prevProtected = pwProtected;
            string prevHash = storedPwHash;

            if (customProps.ContainsKey("pwProtected"))
            {
                try { pwProtected = Convert.ToBoolean(customProps["pwProtected"]); }
                catch { pwProtected = false; }
            }
            if (customProps.ContainsKey("pwHash"))
            {
                var hv = customProps["pwHash"];
                storedPwHash = hv != null ? hv.ToString() : null;
            }

            Debug.Log($"[RoomListEntry] '{name}' customProps -> pwProtected={pwProtected} hashPresent={(storedPwHash != null)} prevProtected={prevProtected}");
        }
        else
        {
            // Если customProps нет, оставляем pwProtected/hashed как есть (может быть локальная placeholder)
            Debug.Log($"[RoomListEntry] '{name}' customProps is null; current pwProtected={pwProtected} hashPresent={(storedPwHash != null)}");
        }
    }

    // Нажали Join: если комната не защищена — сразу вызываем callback, иначе показываем поле
    private void OnJoinPressed()
    {
        Debug.Log($"[RoomListEntry] OnJoinPressed '{roomName}' protected={pwProtected}");

        if (!pwProtected)
        {
            onJoinCallback?.Invoke(roomName);
            return;
        }

        // protected => показываем поле для ввода пароля (если оно привязано)
        if (passwordToJoinInput != null)
        {
            passwordToJoinInput.gameObject.SetActive(true);
            passwordToJoinInput.ActivateInputField();
            if (passwordErrorText != null) passwordErrorText.gameObject.SetActive(false);
        }
        else
        {
            Debug.LogWarning("[RoomListEntry] passwordToJoinInput is not assigned in prefab; cannot enter password.");
        }
    }

    // Нажата кнопка Submit или Enter — проверяем пароль и даём join в случае успеха.
    private void OnPasswordSubmit()
    {
        if (passwordToJoinInput == null)
        {
            ShowPasswordError("Поле пароля не привязано");
            return;
        }

        string attempt = passwordToJoinInput.text ?? string.Empty;
        if (string.IsNullOrEmpty(attempt))
        {
            ShowPasswordError("Введите пароль");
            return;
        }

        if (!pwProtected)
        {
            // На случай, если между показом поля и нажатием Submit protection была снята
            onJoinCallback?.Invoke(roomName);
            return;
        }

        if (storedPwHash == null)
        {
            ShowPasswordError("Хэш пароля ещё не получен. Подождите.");
            Debug.LogWarning($"[RoomListEntry] storedPwHash is null for room '{roomName}' — can't validate now.");
            return;
        }

        string attemptHash = ComputeSHA256Hash(attempt);
        Debug.Log($"[RoomListEntry] Password attempt for '{roomName}': hash={attemptHash} compareTo={storedPwHash}");

        if (string.Equals(attemptHash, storedPwHash, StringComparison.OrdinalIgnoreCase))
        {
            // success
            if (passwordErrorText != null) passwordErrorText.gameObject.SetActive(false);
            passwordToJoinInput.gameObject.SetActive(false);
            onJoinCallback?.Invoke(roomName);
        }
        else
        {
            ShowPasswordError("Неверный пароль");
        }
    }

    private void ShowPasswordError(string msg)
    {
        Debug.LogWarning($"[RoomListEntry] Password error for '{roomName}': {msg}");
        if (passwordErrorText != null)
        {
            passwordErrorText.text = msg;
            passwordErrorText.gameObject.SetActive(true);
        }
    }

    // helper
    private string ComputeSHA256Hash(string input)
    {
        if (string.IsNullOrEmpty(input)) return null;
        using (var sha = SHA256.Create())
        {
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) sb.AppendFormat("{0:x2}", b);
            return sb.ToString();
        }
    }
}
