//using Mirror;
//using System;
//using System.Collections;
//using System.Collections.Generic;
//using UnityEngine;
//using UnityEngine.Networking;

//[Serializable]
//public class RoomInfoDTO
//{
//    public string id;
//    public string name;
//    public string hostIp;
//    public int port;
//    public int players;
//    public int maxPlayers;
//    public bool pwProtected;
//    public string pwHash;
//    public double lastHeartbeat;
//}

//public struct JoinRoomMessage : NetworkMessage
//{
//    public string roomId;
//    public string playerName;
//}

//public class MatchmakerClient : MonoBehaviour
//{
//    [Tooltip("Public URL of your matchmaker API (GET/POST/DELETE)")]
//    public string baseUrl = "http://localhost:3000/api/rooms";
//    public float requestTimeout = 8f;

//    [Tooltip("If true — use in-memory mock (no external HTTP). Good for local testing)")]
//    public bool useLocalMock = true;

//    // ---- mock storage ----
//    Dictionary<string, RoomInfoDTO> mockRooms = new Dictionary<string, RoomInfoDTO>();

//    void Awake()
//    {
//        if (useLocalMock)
//        {
//            // optionally seed one room for quick testing
//            // mockRooms["r1"] = new RoomInfoDTO { id="r1", name="MockRoom", hostIp="127.0.0.1", port=7777, players=1, maxPlayers=12, pwProtected=false, pwHash="", lastHeartbeat = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
//            Debug.Log("[Matchmaker] Using LOCAL MOCK mode for matchmaker.");
//        }
//    }

//    void LogResponse(UnityWebRequest uwr)
//    {
//        string body = uwr.downloadHandler != null ? uwr.downloadHandler.text : "<null>";
//        Debug.Log($"[Matchmaker] Response code={(uwr != null ? uwr.responseCode.ToString() : "n/a")} url={(uwr != null ? uwr.url : "n/a")} body={Truncate(body, 1000)}");
//    }

//    string Truncate(string s, int max) { if (s == null) return ""; return s.Length <= max ? s : s.Substring(0, max) + "..."; }

//    // ---- GetRooms ----
//    public IEnumerator GetRooms(Action<List<RoomInfoDTO>, string> callback)
//    {
//        if (useLocalMock)
//        {
//            // return copy
//            var list = new List<RoomInfoDTO>(mockRooms.Values);
//            Debug.Log("[Matchmaker][Mock] GetRooms -> count=" + list.Count);
//            callback?.Invoke(list, null);
//            yield break;
//        }

//        Debug.Log("[Matchmaker] GetRooms -> " + baseUrl);
//        using (UnityWebRequest uwr = UnityWebRequest.Get(baseUrl))
//        {
//            uwr.timeout = Mathf.Max(1, (int)requestTimeout);
//            yield return uwr.SendWebRequest();

//#if UNITY_2020_1_OR_NEWER
//            if (uwr.result != UnityWebRequest.Result.Success)
//#else
//            if (uwr.isHttpError || uwr.isNetworkError)
//#endif
//            {
//                LogResponse(uwr);
//                callback?.Invoke(null, $"HTTP error: {uwr.responseCode} {uwr.error}");
//                yield break;
//            }

//            LogResponse(uwr);
//            try
//            {
//                var json = uwr.downloadHandler.text;
//                var wrapper = JsonUtility.FromJson<Wrapper>("{\"items\":" + json + "}");
//                callback?.Invoke(new List<RoomInfoDTO>(wrapper.items), null);
//            }
//            catch (Exception ex)
//            {
//                callback?.Invoke(null, ex.Message);
//            }
//        }
//    }

//    // ---- GetPublicIp ----
//    public IEnumerator GetPublicIp(Action<string, string> callback)
//    {
//        if (useLocalMock)
//        {
//            string ip = "127.0.0.1";
//            Debug.Log("[Matchmaker][Mock] GetPublicIp -> " + ip);
//            callback?.Invoke(ip, null);
//            yield break;
//        }

//        string url = "https://api.ipify.org?format=text";
//        Debug.Log("[Matchmaker] GetPublicIp -> " + url);
//        using (UnityWebRequest uwr = UnityWebRequest.Get(url))
//        {
//            uwr.timeout = Mathf.Max(1, (int)requestTimeout);
//            yield return uwr.SendWebRequest();

//            LogResponse(uwr);

//#if UNITY_2020_1_OR_NEWER
//            if (uwr.result != UnityWebRequest.Result.Success)
//#else
//            if (uwr.isHttpError || uwr.isNetworkError)
//#endif
//            {
//                callback?.Invoke(null, $"HTTP error: {(int)uwr.responseCode} {uwr.error}");
//                yield break;
//            }
//            callback?.Invoke(uwr.downloadHandler.text.Trim(), null);
//        }
//    }

//    // ---- RegisterRoom ----
//    public IEnumerator RegisterRoom(RoomInfoDTO room, Action<RoomInfoDTO, string> callback)
//    {
//        if (useLocalMock)
//        {
//            // store in mock
//            room.id = string.IsNullOrEmpty(room.id) ? Guid.NewGuid().ToString() : room.id;
//            room.lastHeartbeat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
//            mockRooms[room.id] = room;
//            Debug.Log("[Matchmaker][Mock] RegisterRoom -> id=" + room.id);
//            callback?.Invoke(room, null);
//            yield break;
//        }

//        string url = baseUrl;
//        string json = JsonUtility.ToJson(room);
//        Debug.Log("[Matchmaker] RegisterRoom -> " + url + " payload: " + Truncate(json, 1000));

//        using (UnityWebRequest uwr = new UnityWebRequest(url, "POST"))
//        {
//            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);
//            uwr.uploadHandler = new UploadHandlerRaw(bodyRaw);
//            uwr.downloadHandler = new DownloadHandlerBuffer();
//            uwr.SetRequestHeader("Content-Type", "application/json");
//            uwr.timeout = Mathf.Max(1, (int)requestTimeout);

//            yield return uwr.SendWebRequest();

//#if UNITY_2020_1_OR_NEWER
//            if (uwr.result != UnityWebRequest.Result.Success)
//#else
//            if (uwr.isHttpError || uwr.isNetworkError)
//#endif
//            {
//                LogResponse(uwr);
//                callback?.Invoke(null, $"HTTP error: {uwr.responseCode} {uwr.error}");
//                yield break;
//            }

//            LogResponse(uwr);
//            try
//            {
//                var res = JsonUtility.FromJson<RoomInfoDTO>(uwr.downloadHandler.text);
//                callback?.Invoke(res, null);
//            }
//            catch (Exception ex)
//            {
//                callback?.Invoke(null, ex.Message);
//            }
//        }
//    }

//    public IEnumerator UnregisterRoom(string id, Action<bool, string> callback)
//    {
//        if (useLocalMock)
//        {
//            bool ok = mockRooms.Remove(id);
//            Debug.Log("[Matchmaker][Mock] UnregisterRoom -> id=" + id + " ok=" + ok);
//            callback?.Invoke(ok, ok ? null : "not found");
//            yield break;
//        }

//        string url = baseUrl + "/" + UnityWebRequest.EscapeURL(id);
//        Debug.Log("[Matchmaker] UnregisterRoom -> " + url);
//        using (UnityWebRequest uwr = UnityWebRequest.Delete(url))
//        {
//            uwr.timeout = Mathf.Max(1, (int)requestTimeout);
//            yield return uwr.SendWebRequest();

//#if UNITY_2020_1_OR_NEWER
//            if (uwr.result != UnityWebRequest.Result.Success)
//#else
//            if (uwr.isHttpError || uwr.isNetworkError)
//#endif
//            {
//                LogResponse(uwr);
//                callback?.Invoke(false, $"HTTP error: {uwr.responseCode} {uwr.error}");
//                yield break;
//            }

//            LogResponse(uwr);
//            callback?.Invoke(true, null);
//        }
//    }

//    [Serializable] class Wrapper { public RoomInfoDTO[] items; }
//}
