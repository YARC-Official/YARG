#if (UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)

using System;
using LibVLCSharp;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>
/// Picks the <see cref="IVlcPlayer"/> for this machine from the scene's VLCMediaPlayer, which must be
/// awake, since its Awake creates <c>LibVLC</c>, but must not have opened a video. Where vlc-unity has no
/// working output (Linux + NVIDIA + Vulkan), that component is destroyed before it can open a video in
/// libVLC's own window, and <c>VlcCpuMediaPlayer</c> takes its place on the same GameObject, which
/// <see cref="VlcPlayerTeardownHook"/>'s ordering relies on. Returns null when there is no player to use.
/// </summary>
public static class VlcPlayerFactory
{
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
    private const int NVIDIA_VENDOR_ID = 0x10DE;
    private const string NVIDIA_VENDOR_NAME = "NVIDIA";

    public static bool IsNvidia =>
        SystemInfo.graphicsDeviceVendorID == NVIDIA_VENDOR_ID ||
        SystemInfo.graphicsDeviceVendor.IndexOf(NVIDIA_VENDOR_NAME, StringComparison.OrdinalIgnoreCase) >= 0;

    public static bool NeedsCpuOutput =>
        IsNvidia && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan;
#endif

    public static IVlcPlayer Create(VLCMediaPlayer scenePlayer)
    {
        if (scenePlayer == null)
        {
            return null;
        }
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
        if (NeedsCpuOutput)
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
