// LobbyRoomManager_Cleaned.cs Ч duplicate-slot cleanup added
using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine.SceneManagement;
using Hashtable = ExitGames.Client.Photon.Hashtable;

public class LobbyRoomManager : MonoBehaviourPunCallbacks
{
    [Header("UI")]
    [SerializeField] private TextMeshProUGUI hostNameText;
    [SerializeField] private TextMeshProUGUI playersCountText;
    [SerializeField] private GameObject[] slotObjects;    // length = MaxSlots
    [SerializeField] private TextMeshProUGUI[] slotTexts;  // length = MaxSlots
    [SerializeField] private Button startGameButton;
    [SerializeField] private Button leaveRoomButton;
    [SerializeField] private string menuSceneName = "Menu";
    [SerializeField] private string roomSceneName = "Room";

    const int MaxSlots = 12;
    const float ClaimDelay = 0.12f;
    const float StaleCleanupDelay = 2.0f;
    const string PREF_LAST_LEFT = "Lobby_LastLeftTime";

    // state
    bool claimInProgress = false;
    Coroutine staleCleanupCoroutine = null;
    bool isForceClosingHandled = false;

    void Start()
    {
        PhotonNetwork.AutomaticallySyncScene = true;

        if (slotObjects == null || slotObjects.Length != MaxSlots ||
            slotTexts == null || slotTexts.Length != MaxSlots)
            Debug.LogWarning($"[LobbyRoomManager] Slot arrays must be length {MaxSlots}.");

        for (int i = 0; i < MaxSlots; i++)
        {
            if (slotObjects[i] != null) slotObjects[i].SetActive(false);
            if (slotTexts[i] != null) slotTexts[i].text = string.Empty;
        }

        if (startGameButton != null) startGameButton.onClick.AddListener(OnStartGame);
        if (leaveRoomButton != null) leaveRoomButton.onClick.AddListener(OnLeave);

        if (PhotonNetwork.InRoom)
        {
            InitFromRoom();
            ClearMyStaleSlotsAtJoin();
            if (!LocalHasSlot()) StartCoroutine(ClaimSlotRoutine());
            StartCoroutine(EnsureCreatorValidNextFrame());
        }
    }

    void OnDestroy()
    {
        if (startGameButton != null) startGameButton.onClick.RemoveListener(OnStartGame);
        if (leaveRoomButton != null) leaveRoomButton.onClick.RemoveListener(OnLeave);
    }

    IEnumerator EnsureCreatorValidNextFrame()
    {
        yield return null;
        EnsureCreatorValidityAndFixIfNeeded();
    }

    void InitFromRoom()
    {
        ReadCreator();
        RefreshUI();
        UpdateStartButton();
    }

    void ReadCreator()
    {
        if (!PhotonNetwork.InRoom) return;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        string creator = null;
        if (props != null && props.ContainsKey("creatorName")) creator = props["creatorName"]?.ToString();
        if (string.IsNullOrEmpty(creator) && PhotonNetwork.MasterClient != null) creator = PhotonNetwork.MasterClient.NickName;
        if (hostNameText != null) hostNameText.text = $"—оздатель: {creator}";
    }

    bool LocalHasSlot()
    {
        var p = PhotonNetwork.LocalPlayer;
        if (p == null) return false;
        if (p.CustomProperties != null && p.CustomProperties.ContainsKey("slot"))
        {
            try { var s = Convert.ToInt32(p.CustomProperties["slot"]); return s >= 1 && s <= MaxSlots; }
            catch { }
        }
        return false;
    }

    IEnumerator ClaimSlotRoutine()
    {
        if (claimInProgress) yield break;
        claimInProgress = true;

        if (!PhotonNetwork.InRoom) { claimInProgress = false; yield break; }
        int me = PhotonNetwork.LocalPlayer.ActorNumber;
        bool ok = false;
        int attempts = 0;

        while (!ok && PhotonNetwork.InRoom && attempts < 40)
        {
            attempts++;
            var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;

            for (int i = 1; i <= MaxSlots; i++)
            {
                string key = $"slot_{i}";
                int cur = 0;
                if (roomProps.ContainsKey(key))
                {
                    try { cur = Convert.ToInt32(roomProps[key]); } catch { cur = 0; }
                }

                if (cur == 0)
                {
                    // try claim atomically: set key -> me, expected key == 0
                    var expected = new Hashtable { { key, 0 } };
                    var set = new Hashtable { { key, me } };
                    PhotonNetwork.CurrentRoom.SetCustomProperties(set, expected);

                    yield return new WaitForSeconds(ClaimDelay);

                    var after = PhotonNetwork.CurrentRoom.CustomProperties;
                    int now = 0;
                    if (after.ContainsKey(key)) { try { now = Convert.ToInt32(after[key]); } catch { now = 0; } }

                    if (now == me)
                    {
                        PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "slot", i } });

                        var toClear = new Hashtable();
                        foreach (var j in Enumerable.Range(1, MaxSlots))
                        {
                            if (j == i) continue;
                            string kk = $"slot_{j}";
                            if (after.ContainsKey(kk))
                            {
                                try
                                {
                                    int vv = Convert.ToInt32(after[kk]);
                                    if (vv == me) toClear[kk] = 0;
                                }
                                catch { }
                            }
                        }
                        if (toClear.Count > 0) PhotonNetwork.CurrentRoom.SetCustomProperties(toClear);

                        ok = true;
                        break;
                    }
                }
            }

            if (!ok) yield return new WaitForSeconds(ClaimDelay);
        }

        RefreshUI();
        claimInProgress = false;
    }

    void RefreshUI()
    {
        if (!PhotonNetwork.InRoom)
        {
            for (int i = 0; i < MaxSlots; i++)
            {
                if (slotObjects[i] != null) slotObjects[i].SetActive(false);
                if (slotTexts[i] != null) slotTexts[i].text = string.Empty;
            }
            if (playersCountText != null) playersCountText.text = $"0/{MaxSlots}";
            return;
        }

        // --------------------
        // 1) Read current room props
        // --------------------
        var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;

        // --------------------
        // 2) DUPLICATES CLEANUP (new)
        //    Ч если один actor встречаетс€ в нескольких slot_N, то оставл€ем
        //      первый (наименьший номер) и сбрасываем остальные.
        //    ¬ыполн€ем атомарный SetCustomProperties(set, expected) чтобы избежать race.
        // --------------------
        if (roomProps != null)
        {
            // build mapping actor -> list of slot indices (1-based)
            var actorToSlots = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<int>>();
            for (int s = 1; s <= MaxSlots; s++)
            {
                string key = $"slot_{s}";
                if (!roomProps.ContainsKey(key)) continue;
                try
                {
                    int actor = Convert.ToInt32(roomProps[key]);
                    if (actor <= 0) continue;
                    if (!actorToSlots.ContainsKey(actor)) actorToSlots[actor] = new System.Collections.Generic.List<int>();
                    actorToSlots[actor].Add(s);
                }
                catch { }
            }

            // find duplicates and clear extras
            var toClear = new Hashtable();
            var expected = new Hashtable();
            foreach (var kv in actorToSlots)
            {
                var actor = kv.Key;
                var list = kv.Value;
                if (list.Count <= 1) continue;
                // keep the smallest slot index, clear others
                var ordered = list.OrderBy(x => x).ToList();
                for (int i = 1; i < ordered.Count; i++)
                {
                    int slotIdx = ordered[i];
                    string key = $"slot_{slotIdx}";
                    // set expected only if the current prop still points to this actor (best-effort)
                    expected[key] = actor;
                    toClear[key] = 0;
                    Debug.Log($"[Lobby] Detected duplicate actor {actor} in slot_{ordered[0]} and slot_{slotIdx}. Scheduling clear of {key}.");
                }
            }

            // perform atomic clear if needed
            if (toClear.Count > 0)
            {
                try
                {
                    PhotonNetwork.CurrentRoom.SetCustomProperties(toClear, expected);
                    // re-read roomProps after change
                    roomProps = PhotonNetwork.CurrentRoom.CustomProperties;
                    Debug.Log("[Lobby] Duplicate slot cleanup executed.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Lobby] Exception while clearing duplicate slots: " + ex.Message);
                }
            }
        }

        // --------------------
        // 3) stale-slot detection (existing logic)
        // --------------------
        if (roomProps != null)
        {
            var stale = new System.Collections.Generic.List<int>();
            for (int i = 1; i <= MaxSlots; i++)
            {
                string key = $"slot_{i}";
                if (!roomProps.ContainsKey(key)) continue;
                try
                {
                    int actorId = Convert.ToInt32(roomProps[key]);
                    if (actorId > 0 && !PhotonNetwork.PlayerList.Any(p => p.ActorNumber == actorId))
                    {
                        if (!stale.Contains(actorId)) stale.Add(actorId);
                    }
                }
                catch { }
            }
            if (stale.Count > 0 && staleCleanupCoroutine == null)
                staleCleanupCoroutine = StartCoroutine(CleanStaleSlotsAfterDelay(stale, StaleCleanupDelay));
        }

        // --------------------
        // 4) Draw UI according to (possibly updated) roomProps
        // --------------------
        for (int i = 1; i <= MaxSlots; i++)
        {
            string key = $"slot_{i}";
            int actor = 0;
            if (roomProps != null && roomProps.ContainsKey(key)) { try { actor = Convert.ToInt32(roomProps[key]); } catch { actor = 0; } }
            int idx = i - 1;

            if (actor > 0)
            {
                var player = PhotonNetwork.PlayerList.FirstOrDefault(p => p.ActorNumber == actor);
                string name = player != null ? (string.IsNullOrEmpty(player.NickName) ? $"Player_{actor}" : player.NickName) : $"Player_{actor}";
                if (slotObjects[idx] != null) slotObjects[idx].SetActive(true);
                if (slotTexts[idx] != null) slotTexts[idx].text = name;
            }
            else
            {
                if (slotObjects[idx] != null) slotObjects[idx].SetActive(false);
                if (slotTexts[idx] != null) slotTexts[idx].text = string.Empty;
            }
        }

        if (playersCountText != null)
        {
            int cnt = PhotonNetwork.CurrentRoom.PlayerCount;
            int max = PhotonNetwork.CurrentRoom.MaxPlayers;
            playersCountText.text = $"{cnt}/{max}";
        }
    }

    IEnumerator CleanStaleSlotsAfterDelay(System.Collections.Generic.List<int> staleActors, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (!PhotonNetwork.InRoom) { staleCleanupCoroutine = null; yield break; }

        var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;
        var toClear = new Hashtable();
        bool any = false;

        foreach (int actorId in staleActors)
        {
            bool present = PhotonNetwork.PlayerList.Any(p => p.ActorNumber == actorId);
            if (!present)
            {
                for (int i = 1; i <= MaxSlots; i++)
                {
                    string key = $"slot_{i}";
                    if (!roomProps.ContainsKey(key)) continue;
                    try
                    {
                        int val = Convert.ToInt32(roomProps[key]);
                        if (val == actorId) { toClear[key] = 0; any = true; }
                    }
                    catch { }
                }
            }
        }

        if (any) PhotonNetwork.CurrentRoom.SetCustomProperties(toClear);

        RefreshUI();
        staleCleanupCoroutine = null;
    }

    private void ClearMyStaleSlotsAtJoin()
    {
        if (!PhotonNetwork.InRoom) return;
        int me = PhotonNetwork.LocalPlayer?.ActorNumber ?? 0;
        if (me == 0) return;

        // ensure local player custom property "slot" is reset (prevents LocalHasSlot() from returning true accidentally)
        PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "slot", 0 } });

        var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;
        Hashtable toClear = new Hashtable();
        bool any = false;

        for (int i = 1; i <= MaxSlots; i++)
        {
            string key = $"slot_{i}";
            if (roomProps.ContainsKey(key))
            {
                try
                {
                    int val = Convert.ToInt32(roomProps[key]);
                    if (val == me)
                    {
                        toClear[key] = 0;
                        any = true;
                    }
                }
                catch { }
            }
        }

        if (any)
        {
            Debug.Log("[Lobby] Clearing my stale slots on join (actor=" + me + ")");
            PhotonNetwork.CurrentRoom.SetCustomProperties(toClear);
        }
    }

    // --- Creator selection / validation ---
    void AssignNewCreator()
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient) return;
        var players = PhotonNetwork.PlayerList;
        if (players == null || players.Length == 0) return;

        Player candidate = players.OrderBy(p => p.ActorNumber).FirstOrDefault();
        if (candidate == null) return;

        int newCreatorActor = candidate.ActorNumber;
        string newCreatorName = string.IsNullOrEmpty(candidate.NickName) ? $"Player_{newCreatorActor}" : candidate.NickName;

        var set = new Hashtable { { "creatorActor", newCreatorActor }, { "creatorName", newCreatorName } };
        PhotonNetwork.CurrentRoom.SetCustomProperties(set);
        Debug.Log($"[Lobby] Assigned new creator: {newCreatorName} ({newCreatorActor})");
    }

    void EnsureCreatorValidityAndFixIfNeeded()
    {
        if (!PhotonNetwork.InRoom) return;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        int creatorActor = -1;
        if (props != null && props.ContainsKey("creatorActor")) { try { creatorActor = Convert.ToInt32(props["creatorActor"]); } catch { } }

        bool present = PhotonNetwork.PlayerList.Any(p => p.ActorNumber == creatorActor);
        if (!present)
        {
            if (PhotonNetwork.IsMasterClient) AssignNewCreator();
        }
        else
        {
            ReadCreator();
            UpdateStartButton();
        }
    }

    void UpdateStartButton()
    {
        if (startGameButton == null || !PhotonNetwork.InRoom) return;
        int creatorActor = -1;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        if (props != null && props.ContainsKey("creatorActor")) { try { creatorActor = Convert.ToInt32(props["creatorActor"]); } catch { } }
        startGameButton.interactable = PhotonNetwork.LocalPlayer.ActorNumber == creatorActor;
    }

    void OnStartGame()
    {
        if (!PhotonNetwork.InRoom) return;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        int creatorActor = -1;
        if (props != null && props.ContainsKey("creatorActor")) { try { creatorActor = Convert.ToInt32(props["creatorActor"]); } catch { } }
        if (PhotonNetwork.LocalPlayer.ActorNumber != creatorActor) { Debug.LogWarning("Only creator can start."); return; }

        if (SceneLoadGuard.IsSceneLoading)
        {
            Debug.Log("[LobbyRoomManager] StartGame skipped Ч scene load in progress.");
            PhotonNetwork.CurrentRoom.IsOpen = false;
            PhotonNetwork.CurrentRoom.IsVisible = false;
            if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey("gameStarted"))
                PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { "gameStarted", true } });
            return;
        }

        PhotonNetwork.CurrentRoom.IsOpen = false;
        PhotonNetwork.CurrentRoom.IsVisible = false;
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { "gameStarted", true } });

        SceneLoadGuard.SetLoading("LobbyRoomManager OnStartGame");
        PhotonNetwork.LoadLevel(roomSceneName);
    }

    // UI: leave button
    void OnLeave()
    {
        if (!PhotonNetwork.InRoom)
        {
            SceneManager.LoadScene(menuSceneName);
            return;
        }

        // persist for lobby cooldown
        PlayerPrefs.SetFloat(PREF_LAST_LEFT, Time.time);
        PlayerPrefs.Save();

        SceneLoadGuard.ClearLoading();

        // determine creatorActor from room props
        int creatorActor = -1;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        if (props != null && props.ContainsKey("creatorActor")) { try { creatorActor = Convert.ToInt32(props["creatorActor"]); } catch { } }

        // If local is creator -> mark forceClose and try to disconnect others, then leave
        if (PhotonNetwork.LocalPlayer.ActorNumber == creatorActor)
        {
            Debug.Log("[Lobby] Creator initiating force-close of room.");

            PhotonNetwork.CurrentRoom.IsOpen = false;
            PhotonNetwork.CurrentRoom.IsVisible = false;

            var clearAllSlots = new Hashtable();
            for (int i = 1; i <= MaxSlots; i++) clearAllSlots[$"slot_{i}"] = 0;
            PhotonNetwork.CurrentRoom.SetCustomProperties(clearAllSlots);


            var set = new Hashtable { { "forceClose", true }, { "closedBy", PhotonNetwork.LocalPlayer.ActorNumber } };
            PhotonNetwork.CurrentRoom.SetCustomProperties(set);

            PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "slot", 0 } });

            PlayerPrefs.SetFloat(PREF_LAST_LEFT, Time.time);
            PlayerPrefs.Save();

            PhotonNetwork.LeaveRoom();
            return;
        }
    }

    // --- Photon callbacks ---

    public override void OnJoinedRoom()
    {
        Debug.Log($"[LobbyRoomManager] OnJoinedRoom {PhotonNetwork.NickName}");
        InitFromRoom();
        ClearMyStaleSlotsAtJoin();
        if (!LocalHasSlot()) StartCoroutine(ClaimSlotRoutine());
        StartCoroutine(EnsureCreatorValidNextFrame());
    }

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        Debug.Log("[LobbyRoomManager] PlayerEntered " + newPlayer.NickName);
        RefreshUI();
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        Debug.Log($"[LobbyRoomManager] PlayerLeft {otherPlayer.NickName} ({otherPlayer.ActorNumber})");

        // react if creator left: master sets forceClose so everyone leaves
        int creatorActor = -1;
        var props = PhotonNetwork.CurrentRoom?.CustomProperties;
        if (props != null && props.ContainsKey("creatorActor")) { try { creatorActor = Convert.ToInt32(props["creatorActor"]); } catch { } }

        if (otherPlayer.ActorNumber == creatorActor)
        {
            Debug.Log("[LobbyRoomManager] Creator left; master will set forceClose if appropriate.");
            if (PhotonNetwork.IsMasterClient && !PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey("forceClose"))
            {
                PhotonNetwork.CurrentRoom.IsOpen = false;
                PhotonNetwork.CurrentRoom.IsVisible = false;
                PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { "forceClose", true }, { "closedBy", otherPlayer.ActorNumber } });
            }
            return;
        }

        // otherwise clear slots that referenced the left player
        var toClear = new Hashtable();
        bool any = false;
        for (int i = 1; i <= MaxSlots; i++)
        {
            string key = $"slot_{i}";
            if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key)) continue;
            try
            {
                int val = Convert.ToInt32(PhotonNetwork.CurrentRoom.CustomProperties[key]);
                if (val == otherPlayer.ActorNumber) { toClear[key] = 0; any = true; }
            }
            catch { }
        }
        if (any) PhotonNetwork.CurrentRoom.SetCustomProperties(toClear);

        RefreshUI();
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
        if (propertiesThatChanged != null && propertiesThatChanged.ContainsKey("forceClose"))
        {
            bool shouldClose = false;
            try { shouldClose = Convert.ToBoolean(propertiesThatChanged["forceClose"]); } catch { shouldClose = false; }

            if (shouldClose && !isForceClosingHandled)
            {
                isForceClosingHandled = true;
                Debug.Log("[Lobby] Room forceClose detected -> leaving room and returning to menu.");

                PlayerPrefs.SetFloat(PREF_LAST_LEFT, Time.time);
                PlayerPrefs.Save();

                PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "slot", 0 } });

                SceneLoadGuard.ClearLoading();

                PhotonNetwork.LeaveRoom();
                return;
            }
        }

        bool need = propertiesThatChanged.Keys.Cast<object>()
            .Any(k => k.ToString().StartsWith("slot_") || k.Equals("creatorActor") || k.Equals("creatorName") || k.Equals("pwHash"));

        if (need) RefreshUI();
        UpdateStartButton();
    }

    public override void OnLeftRoom()
    {
        Debug.Log("[LobbyRoomManager] OnLeftRoom -> loading menu.");
        SceneManager.LoadScene(menuSceneName);
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        Debug.Log("[LobbyRoomManager] OnMasterClientSwitched -> " + newMasterClient.NickName);
        EnsureCreatorValidityAndFixIfNeeded();
        RefreshUI();
        UpdateStartButton();
    }
}
