using UnityEngine;
using UnityEngine.SceneManagement;
using Photon.Pun;

public class LoadingGame : MonoBehaviourPunCallbacks
{
    public string menuSceneName = "Menu";

    void Start()
    {
        if (!PhotonNetwork.IsConnected)
        {
            Debug.Log("[LoadingGame] Connecting to Photon...");
            PhotonNetwork.ConnectUsingSettings();
        }
        else
        {
            Debug.Log("[LoadingGame] Already connected.");
        }
        PhotonNetwork.AutomaticallySyncScene = true;
    }

    public override void OnConnectedToMaster()
    {
        if (SceneManager.GetActiveScene().name == "Loading" && !SceneLoadGuard.IsSceneLoading)
        {
            SceneManager.LoadScene(menuSceneName);
        }
        else
        {
            Debug.Log("[LoadingGame] Skipping Menu load (not in Loading scene or guard active).");
        }
    }
}

