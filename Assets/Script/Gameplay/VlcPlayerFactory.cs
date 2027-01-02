#if (UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)

using LibVLCSharp;
using UnityEngine;
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
using YARG.Gameplay.VlcLoading;
#endif

/// <summary>
/// Picks the <see cref="IVlcPlayer"/> for this machine from the scene's VLCMediaPlayer, which must not
/// have woken yet. Where vlc-unity has no working output, that component is destroyed before it can
/// create a player that would open its own window, and <c>VlcCpuMediaPlayer</c> takes its place on the
/// same GameObject, which <see cref="VlcPlayerTeardownHook"/>'s ordering relies on. Returns null when
/// there is no player to use.
/// </summary>
public static class VlcPlayerFactory
{
    public static IVlcPlayer Create(VLCMediaPlayer scenePlayer)
    {
        if (scenePlayer == null)
        {
            return null;
        }
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
        if (VlcLinuxPlatform.NeedsCpuOutput)
        {
            return ReplaceWithCpuPlayer(scenePlayer);
        }
#endif
        return new VlcUnityPlayer(scenePlayer);
    }

#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
    private static IVlcPlayer ReplaceWithCpuPlayer(VLCMediaPlayer scenePlayer)
    {
        var playerObject = scenePlayer.gameObject;
        Object.DestroyImmediate(scenePlayer);
        return VLCMediaPlayer.LibVLC != null ? playerObject.AddComponent<VlcCpuMediaPlayer>() : null;
    }
#endif
}

#endif
