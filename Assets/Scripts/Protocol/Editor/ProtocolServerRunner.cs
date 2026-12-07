using UnityEditor;
using UnityEditor.SceneManagement;

namespace SailSim.Protocol.EditorTools
{
    /// <summary>
    /// Runs the game in the editor with the simulator protocol server on: from the menu (SailSim / Play
    /// with protocol server), or headless:
    ///
    ///   Unity -batchmode -nographics -projectPath . -executeMethod SailSim.Protocol.EditorTools.ProtocolServerRunner.Run \
    ///         [-sailsim-server 8765] -logFile server.log
    ///
    /// The editor keeps running (and serving) until it is killed. The flag only lasts for that play
    /// session: pressing Play normally afterwards starts the game without the server.
    /// </summary>
    [InitializeOnLoad]
    public static class ProtocolServerRunner
    {
        static ProtocolServerRunner()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredEditMode) SessionState.SetBool(ProtocolServer.EditorSessionKey, false);
            };
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(SailSim.EditorTools.SceneBuilder.ScenePath);
            SessionState.SetBool(ProtocolServer.EditorSessionKey, true);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem("SailSim/Play with protocol server")]
        static void PlayWithServer()
        {
            if (EditorApplication.isPlaying)
            {
                UnityEngine.Debug.LogWarning("SAILSIM: stop Play first, then choose SailSim / Play with protocol server " +
                                             "(the server only starts when entering Play mode)");
                return;
            }
            SessionState.SetBool(ProtocolServer.EditorSessionKey, true);
            EditorApplication.EnterPlaymode();
        }
    }
}
