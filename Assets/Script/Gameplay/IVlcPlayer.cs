#if (UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)

using System;
using System.Threading.Tasks;
using LibVLCSharp;
using UnityEngine;

/// <summary>
/// The libVLC player <see cref="YargVideoPlayer"/> drives: vlc-unity's VLCMediaPlayer (through
/// <see cref="VlcUnityPlayer"/>), or <c>VlcCpuMediaPlayer</c> on Linux + NVIDIA + Vulkan.
/// </summary>
public interface IVlcPlayer
{
    MediaPlayer MediaPlayer { get; }
    RenderTexture OutputTexture { get; }
    event Action<RenderTexture> OnTextureResized;
    /// <summary>In milliseconds.</summary>
    long Duration { get; }
    Task OpenAsync(string path, params string[] options);
    void Play();
    void Stop();

    bool enabled { get; set; }
    bool didAwake { get; }
    /// <summary>The player's component; null, by Unity's check, once destroyed.</summary>
    MonoBehaviour component { get; }
}

/// <summary>Forwards <see cref="IVlcPlayer"/> to vlc-unity's own player.</summary>
public sealed class VlcUnityPlayer : IVlcPlayer
{
    private readonly VLCMediaPlayer _player;

    public VlcUnityPlayer(VLCMediaPlayer player)
    {
        _player = player;
    }

    public MediaPlayer MediaPlayer => _player.MediaPlayer;
    public RenderTexture OutputTexture => _player.OutputTexture;

    public event Action<RenderTexture> OnTextureResized
    {
        add => _player.OnTextureResized += value;
        remove => _player.OnTextureResized -= value;
    }

    public long Duration => _player.Duration;
    public Task OpenAsync(string path, params string[] options) => _player.OpenAsync(path, options);
    public void Play() => _player.Play();
    public void Stop() => _player.Stop();

    public bool enabled
    {
        get => _player.enabled;
        set => _player.enabled = value;
    }

    public bool didAwake => _player.didAwake;
    public MonoBehaviour component => _player;
}

#endif
