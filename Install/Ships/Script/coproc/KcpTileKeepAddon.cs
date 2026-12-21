// T1404: re-dates the shipped KCP tiles (KcpTileKeep) at KSP's start, on every scene load (before KCP reads its cache in the
// flight scene) and at quit (KCP re-dates a tile to now whenever it builds it). No KCP folder / tiles = does nothing.
using System;
using System.IO;
using UnityEngine;

namespace KalsCoproc
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class KcpTileKeepAddon : MonoBehaviour
    {
        string dir;
        void Start()
        {
            DontDestroyOnLoad(gameObject);
            try
            {
                dir = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KCP/PluginData/Cache");
                if (!Directory.Exists(dir)) { Debug.Log("[KalsCoproc] KcpTileKeep: no KCP cache folder, off"); return; }
                Tick("start");
                GameEvents.onLevelWasLoaded.Add(OnLevel);
            }
            catch (Exception e) { Debug.Log("[KalsCoproc] KcpTileKeep: " + e.Message); }
        }
        void OnLevel(GameScenes s) { Tick("scene " + s); }
        void OnApplicationQuit() { Tick("quit"); }
        void OnDestroy() { try { GameEvents.onLevelWasLoaded.Remove(OnLevel); } catch (Exception) { } }
        void Tick(string why)
        {
            if (dir == null) return;
            Debug.Log("[KalsCoproc] KcpTileKeep (" + why + "): " + KcpTileKeep.Run(dir, KcpTileKeep.KeepUtc));
        }
    }
}
