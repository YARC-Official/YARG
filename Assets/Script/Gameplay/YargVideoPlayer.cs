#if (UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
#define VLC_SUPPORTED
#endif

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Video;
using YARG.Core.Logging;

/// <summary>
/// Video player wrapper that tries VLC (via vlc-unity) first,
/// falling back to Unity's built-in VideoPlayer if VLC native
/// binaries are not available. On platforms without a native plugin
/// (e.g. WSA), the VLC code path is compiled out entirely
/// (see VLC_SUPPORTED) and the class behaves as a thin Unity VideoPlayer wrapper.
/// </summary>
public class YargVideoPlayer : MonoBehaviour
{
    [SerializeField] private VideoPlayer _unityVideoPlayer;

#if VLC_SUPPORTED
    [SerializeField] private LibVLCSharp.VLCMediaPlayer _vlcPlayer;
    private bool _usingVLC = false;
    // The 180-degree flip happens in BlitContained rather than in VLCMediaPlayer; see TryInitializeVLC.
    private bool _flipInBlit;
    // Latches prepareCompleted to one fire per Prepare() -- see OnVLCTextureResized.
    private bool _vlcPreparedFired = false;
    private VlcTimeWatch _timeWatch;
    // Distinguishes our Stop() from libVLC stopping at the end of the media; see Update.
    private bool _vlcStopRequested;
    // Pictures presented when a loop restart was issued; -1 when none is pending. See BlitToTargetTexture.
    private long _loopRestartPictures = -1;
    // Realtime by which an opened video must reach prepareCompleted; -1 when not armed. See CheckVlcStarted.
    private float _vlcFirstPictureDeadline = -1f;
    private const float VLC_FIRST_PICTURE_TIMEOUT_SECONDS = 5f;

    // Per-media rather than on LibVLC, which is process-wide and built once.
    private static readonly string[] VLC_MEDIA_OPTIONS =
    {
        // Load-bearing for sync. libavcodec's frame threading delays decoder output by
        // thread_count - 1 frames, and at 24-30fps that delay is the whole offset the video would
        // otherwise sit behind the song at. No seek or resume timing can shift it.
        ":avcodec-threads=1",
        // The same for AV1. dav1d sizes its threads to the CPU count, and its frame delay with them:
        // up to 8 frames, past the 100ms of caching below, so on a many-core machine most pictures
        // arrive after their display time and are dropped. One thread decodes these sizes in real
        // time many times over.
        ":dav1d-thread-frames=1",
        // With direct rendering, libavcodec's VP9 decoder holds its reference frames in libVLC's
        // picture pool. After a seek it waits on that pool forever, so no picture is shown again and
        // releasing the player (leaving the song) deadlocks joining the decoder. Costs one copy per
        // software-decoded frame.
        ":avcodec-dr=0",
        ":low-delay",
        // libVLC maps its first picture after a seek to "now + input caching" in wall time while
        // the stream advances at the playback rate, so at rate r the video settles
        // caching x (r - 1) off (-0.21s at 120% with the default 1000ms). Local files need little.
        ":file-caching=100",
        // Insurance: background videos are silent, and a badly muxed one must not reach the
        // speakers. Not a sync lever: with no audio track, VLC's master clock is the video.
        ":no-audio",
        // Never ":start-time=". It decouples the player's reported time from the picture shown, so
        // the video runs seconds out while every time-based check still reads correct.
    };
#endif

    private string _url = "";
    private bool _isLooping = false;
    private bool _playerEnabled = true;
    private bool _pictureHidden;

    // Texture consumers read through targetTexture. Both backends decode at coded size;
    // LateUpdate blits that in fitted by display aspect. No external texture: Unity renders directly.
    private RenderTexture _targetTexture;

#if VLC_SUPPORTED
    // Display aspect of the current VLC media; 0 while it is not known yet. Reset per
    // Prepare() and refreshed whenever VLC reports a new output size.
    private float _vlcDisplayAspect;
#endif

    // ─── Properties matching VideoPlayer API ───

    public string url
    {
        get => _url;
        set => _url = value;
    }

    public RenderTexture targetTexture
    {
        get
        {
            if (_targetTexture != null)
            {
                return _targetTexture;
            }
#if VLC_SUPPORTED
            if (usingVlc)
            {
                return _vlcPlayer.OutputTexture;
            }
#endif
            // Blit mode: the coded texture being rendered into. Direct mode: targetTexture.
            var ownTexture = _unityVideoPlayer.texture as RenderTexture;
            return ownTexture ?? _unityVideoPlayer.targetTexture;
        }
        set
        {
            _targetTexture = value;
            ApplyUnityMode();
        }
    }

    public bool pictureHidden
    {
        get => _pictureHidden;
        set
        {
            _pictureHidden = value;
            _unityVideoPlayer.renderMode = UnityRenderMode;
            if (value)
            {
                ClearTargetTexture();
            }
        }
    }

    private VideoRenderMode UnityRenderMode =>
        _pictureHidden ? VideoRenderMode.APIOnly : VideoRenderMode.RenderTexture;

    /// <summary>
    /// Controls whether the underlying player (VLC or VideoPlayer) is enabled.
    /// Does NOT control this MonoBehaviour's Update loop.
    /// </summary>
    public bool playerEnabled
    {
        get => _playerEnabled;
        set
        {
            _playerEnabled = value;
#if VLC_SUPPORTED
            if (_usingVLC)
            {
                if (_vlcPlayer != null)
                {
                    _vlcPlayer.enabled = value;
                }
            }
            else
#endif
            {
                if (_unityVideoPlayer != null)
                {
                    _unityVideoPlayer.enabled = value;
                }
            }
        }
    }

    public double time
    {
        get
        {
#if VLC_SUPPORTED
            // MediaPlayer.Time is in microseconds; VLCMediaPlayer.Time truncates it to milliseconds.
            if (usingVlc && _vlcPlayer.MediaPlayer != null)
            {
                return _vlcPlayer.MediaPlayer.Time / 1_000_000.0;
            }

            if (usingVlc)
            {
                return 0;
            }
#endif
            return _unityVideoPlayer.time;
        }
    }

    /// <summary>
    /// The default for <see cref="Seek"/>: a caller may be holding the song paused on the seek. A
    /// seek to the position the player already holds presents nothing new, so it ends here.
    /// </summary>
    public const float SEEK_TIMEOUT_SECONDS = 0.35f;

    /// <summary>
    /// Seeks, raising <see cref="seekCompleted"/> once it lands or once
    /// <paramref name="completionTimeoutSeconds"/> passes (on Unity, counted from its own
    /// seekCompleted). A caller holding the song on the seek needs the short default; one that
    /// only acts on the landing can wait longer.
    /// </summary>
    public void Seek(double target, float completionTimeoutSeconds = SEEK_TIMEOUT_SECONDS)
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            _timeWatch.BeginSeek(target, completionTimeoutSeconds);

            // fast: false seeks to the requested timestamp rather than the preceding keyframe,
            // which can be seconds out on a long-GOP video. SeekTo returns false when there's
            // no input to seek within (e.g. after Stop()); it returns true for a seek issued
            // while paused, which is dropped all the same.
            if (!_vlcPlayer.MediaPlayer.SeekTo(TimeSpan.FromSeconds(target), fast: false))
            {
                YargLogger.LogFormatWarning(
                    "[YargVideoPlayer] Seek to {0:F4} failed (state={1})",
                    target,
                    _vlcPlayer.MediaPlayer.State);
            }
            return;
        }
#endif
        EndUnitySeek();
        _unitySeekTarget = target;
        _unitySeekTimeout = completionTimeoutSeconds;
        _unitySeekPending = true;
        _unityVideoPlayer.time = target;
    }

    public double length
    {
#if VLC_SUPPORTED
        get => usingVlc ? _vlcPlayer.Duration / 1000.0 : _unityVideoPlayer.length;
#else
        get => _unityVideoPlayer.length;
#endif
    }

    public float playbackSpeed
    {
#if VLC_SUPPORTED
        get => usingVlc ? _vlcPlayer.MediaPlayer.Rate : _unityVideoPlayer.playbackSpeed;
#else
        get => _unityVideoPlayer.playbackSpeed;
#endif
        set
        {
#if VLC_SUPPORTED
            if (usingVlc)
            {
                _vlcPlayer.MediaPlayer.SetRate(value);
            }
            else if (_unityVideoPlayer != null)
            {
                _unityVideoPlayer.playbackSpeed = value;
            }
#else
            if (_unityVideoPlayer != null)
            {
                _unityVideoPlayer.playbackSpeed = value;
            }
#endif
        }
    }

    // Set on Unity's player whichever backend is active: it is idle under VLC, and a fallback then
    // keeps the loop.
    public bool isLooping
    {
        get => _isLooping;
        set
        {
            _isLooping = value;
            _unityVideoPlayer.isLooping = value;
        }
    }

    public bool isPaused
    {
#if VLC_SUPPORTED
        get => usingVlc ? !_vlcPlayer.MediaPlayer.IsPlaying : !_unityVideoPlayer.isPlaying;
#else
        get => !_unityVideoPlayer.isPlaying;
#endif
    }

    /// <summary>Which backend actually took the video. A VLC init failure falls back to Unity's
    /// player silently, and the two do not behave alike.</summary>
    public bool usingVlc =>
#if VLC_SUPPORTED
        // Unity's null check: the VLCMediaPlayer can already be destroyed.
        _usingVLC && _vlcPlayer != null;
#else
        false;
#endif

    /// <summary>
    /// Pictures presented so far: on VLC, counted from libVLC's own per-picture timing updates;
    /// on Unity, its frame index. The direct evidence that the decoder is producing pictures --
    /// <see cref="time"/> alone can report a position nothing has been decoded for.
    /// </summary>
    public long framesDelivered
    {
#if VLC_SUPPORTED
        get => usingVlc ? _timeWatch.PicturesPresented : (long) _unityVideoPlayer.frame;
#else
        get => (long) _unityVideoPlayer.frame;
#endif
    }

    /// <summary>
    /// Stream time, in seconds, of the last picture libVLC presented; NaN when there is none or
    /// not using VLC. While paused this is what playback resumes from -- the paused player's
    /// reported <see cref="time"/> runs ahead of it.
    /// </summary>
    public double presentedPictureTime =>
#if VLC_SUPPORTED
        usingVlc ? _timeWatch.PresentedPictureTime : double.NaN;
#else
        double.NaN;
#endif

    /// <summary>
    /// Where a paused player will resume from: <see cref="presentedPictureTime"/>, or
    /// <see cref="time"/> when there is no presented picture to go by.
    /// </summary>
    public double resumePictureTime
    {
        get
        {
            double picture = presentedPictureTime;
            return double.IsNaN(picture) ? time : picture;
        }
    }

    /// <summary>
    /// Wall-clock seconds to aim the video ahead of the song. A VLC picture reaches the screen a
    /// fixed interval after libVLC presents it, so a video aimed exactly at the song shows late;
    /// Unity's player has no such lag. About two 24fps frames, the same on every platform
    /// (verified by eye on macOS and Linux). Not derived from the frame rate: libVLC reports
    /// 0 fps for fragmented MP4s, which are common.
    /// </summary>
    public double pipelineLeadSeconds => usingVlc ? 0.08 : 0.0;

    public Camera targetCamera => _unityVideoPlayer?.targetCamera;

    // ─── Events ───

    public event Action<YargVideoPlayer> prepareCompleted;
    public event Action<YargVideoPlayer> seekCompleted;

    // ─── Methods ───

    // External target: decode at coded size, blit fitted by display aspect (FitInside ignores pixel aspect ratio).
    private void ApplyUnityMode()
    {
        if (_unityVideoPlayer == null)
        {
            return;
        }

        if (_targetTexture != null)
        {
            _unityVideoPlayer.targetTexture = null;
            _unityVideoPlayer.aspectRatio = VideoAspectRatio.NoScaling;
        }
        else
        {
            _unityVideoPlayer.aspectRatio = VideoAspectRatio.FitInside;
        }
    }

    public void Prepare()
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            _vlcPreparedFired = false;
            _vlcDisplayAspect = 0f;
            _vlcStopRequested = false;
            _vlcFirstPictureDeadline = -1f;
            PrepareVlc();
            return;
        }
#endif
        PrepareUnity();
    }

#if VLC_SUPPORTED
    // OpenAsync throws inside its task when libvlc lacks a function LibVLCSharp needs (a libvlc
    // from another API era), so observe it and fall back to Unity's player instead of never starting.
    private async void PrepareVlc()
    {
        try
        {
            _diagOpenedAt = -1f;
            _diagWatchdogLogged = false;
            Debug.Log($"[VlcDiag] OpenAsync start: '{_url}'");
            await _vlcPlayer.OpenAsync(_url, VLC_MEDIA_OPTIONS);
            _diagOpenedAt = Time.realtimeSinceStartup;
            DiagLogOpened();
        }
        catch (Exception ex)
        {
            // Destroyed while the open was in flight (leaving the song): nothing to fall back for.
            if (this == null)
            {
                return;
            }

            FallBackFromVlc(ex.ToString());
            return;
        }

        // The open can also succeed while libVLC never presents a picture (a libvlc from another
        // API era, or no demux/codec modules found). CheckVlcStarted watches for that.
        if (!_vlcStopRequested)
        {
            _vlcFirstPictureDeadline = Time.realtimeSinceStartup + VLC_FIRST_PICTURE_TIMEOUT_SECONDS;
        }
    }

    // Returns true when it fell back to Unity's player.
    private bool CheckVlcStarted()
    {
        if (_vlcFirstPictureDeadline < 0f || _vlcPreparedFired)
        {
            _vlcFirstPictureDeadline = -1f;
            return false;
        }

        var state = _vlcPlayer.MediaPlayer?.State;
        if (state != LibVLCSharp.VLCState.Error && Time.realtimeSinceStartup <= _vlcFirstPictureDeadline)
        {
            return false;
        }

        FallBackFromVlc($"libVLC presented no picture (state {state})");
        return true;
    }

    private void FallBackFromVlc(string reason)
    {
        YargLogger.LogFormatWarning("[YargVideoPlayer] VLC failed to open the video, falling back to Unity VideoPlayer: {0}", reason);
        // Stop() also disarms the watchdog. It must not throw past here, or the fallback never runs.
        try
        {
            Stop();
        }
        catch (Exception ex)
        {
            YargLogger.LogFormatWarning("[YargVideoPlayer] Stopping the failed VLC player threw: {0}", ex.Message);
        }

        FallBackToUnity("VLC failed to open the video");
        PrepareUnity();
    }
#endif

    private void PrepareUnity()
    {
        // Unity VideoPlayer path. Works identically on Windows (VLC compiled out) and
        // on the VLC fallback path, so it must fully configure the player itself.
        _unityVideoPlayer.url = _url;
        _unityVideoPlayer.renderMode = UnityRenderMode;
        ApplyUnityMode();
        // (Re)wire native events idempotently so per-song Prepare() calls on a persisted
        // player don't stack seekCompleted handlers. OnUnityVideoPrepared self-unregisters
        // after the first fire; seekCompleted stays attached for every seek.
        _unityVideoPlayer.prepareCompleted -= OnUnityVideoPrepared;
        _unityVideoPlayer.seekCompleted -= OnUnitySeekCompleted;
        _unityVideoPlayer.errorReceived -= OnUnityVideoError;
        _unityVideoPlayer.prepareCompleted += OnUnityVideoPrepared;
        _unityVideoPlayer.seekCompleted += OnUnitySeekCompleted;
        _unityVideoPlayer.errorReceived += OnUnityVideoError;
        _unityVideoPlayer.Prepare();
    }

    public void Play()
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            _vlcStopRequested = false;
            _vlcPlayer.Play();
            return;
        }
#endif
        if (_unityVideoPlayer != null)
        {
            _unityVideoPlayer.Play();
        }
    }

    public void Pause()
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            // SetPause, never Pause(): VLCMediaPlayer.Pause() is libvlc_media_player_pause, which
            // toggles -- on a player that hasn't reached Playing yet it starts playback instead.
            _vlcPlayer.MediaPlayer.SetPause(true);
            return;
        }
#endif
        if (_unityVideoPlayer != null)
        {
            _unityVideoPlayer.Pause();
        }
    }

    public void Stop()
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            _vlcStopRequested = true;
            _vlcFirstPictureDeadline = -1f;
            _vlcPlayer.Stop();
            return;
        }
#endif
        if (_unityVideoPlayer != null)
        {
            _unityVideoPlayer.Stop();
        }
    }

    // ─── Unity lifecycle ───

    private void Start()
    {
#if VLC_SUPPORTED
        TryInitializeVLC();
#endif
    }

#if VLC_SUPPORTED
    private void Update()
    {
        if (!usingVlc)
        {
            return;
        }

        DiagWatchdog();

        if (CheckVlcStarted())
        {
            return;
        }

        var status = _timeWatch.PollSeek();
        if (status == VlcTimeWatch.SeekStatus.TimedOut)
        {
            YargLogger.LogFormatWarning(
                "[YargVideoPlayer] Seek to {0:F4} unconfirmed after {1:F2}s (at {2:F4}, accepted={3}, frames={4}, watchActive={5})",
                _timeWatch.SeekTarget,
                _timeWatch.SeekTimeout,
                time,
                _timeWatch.SeekAccepted,
                _timeWatch.PicturesSinceSeek,
                _timeWatch.Active);
        }

        if (status is VlcTimeWatch.SeekStatus.Landed or VlcTimeWatch.SeekStatus.TimedOut)
        {
            seekCompleted?.Invoke(this);
        }

        // libVLC 4 stops at the end of the media, and Play on a stopped player restarts it from
        // the start. Only a stop we didn't request loops.
        if (LoopsOnStop && _vlcPlayer.MediaPlayer?.State == LibVLCSharp.VLCState.Stopped)
        {
            _loopRestartPictures = _timeWatch.PicturesPresented;
            _vlcPlayer.Play();
        }
    }

    // ─── [VlcDiag] temporary diagnostics ───

    private float _diagOpenedAt = -1f;
    private bool _diagWatchdogLogged;

    private void DiagHookPlayer()
    {
        try
        {
            var lib = LibVLCSharp.VLCMediaPlayer.LibVLC;
            Debug.Log($"[VlcDiag] libVLC {lib.Version} ({lib.Changeset}), " +
                $"VLC_PLUGIN_PATH='{Environment.GetEnvironmentVariable("VLC_PLUGIN_PATH")}'");

            var mp = _vlcPlayer.MediaPlayer;
            mp.Opening += (_, _) => Debug.Log("[VlcDiag] event Opening");
            mp.Playing += (_, _) => Debug.Log("[VlcDiag] event Playing");
            mp.Stopped += (_, _) => Debug.Log("[VlcDiag] event Stopped");
            mp.EncounteredError += (_, _) => Debug.LogWarning("[VlcDiag] event EncounteredError");
            mp.ESAdded += (_, e) => Debug.Log($"[VlcDiag] event ESAdded type={e.Type} id={e.Id}");
            mp.Vout += (_, e) => Debug.Log($"[VlcDiag] event Vout count={e.Count}");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcDiag] hook failed: {ex}");
        }
    }

    private void DiagLogOpened()
    {
        try
        {
            var mp = _vlcPlayer.MediaPlayer;
            var media = mp.Media;
            string track = "none";
            if (media != null)
            {
                using var tracks = media.TrackList(LibVLCSharp.TrackType.Video);
                if (tracks != null && tracks.Count > 0)
                {
                    var t = tracks[0];
                    track = $"codec={FourCC(t.Codec)} orig={FourCC(t.OriginalFourcc)} " +
                        $"{t.Data.Video.Width}x{t.Data.Video.Height}";
                }
                else
                {
                    track = $"no video tracks (count={tracks?.Count.ToString() ?? "null"})";
                }
            }
            Debug.Log($"[VlcDiag] OpenAsync done: state={mp.State} media={(media != null)} " +
                $"parsed={media?.IsParsed} video={track}");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcDiag] OpenAsync-done logging failed: {ex}");
        }
    }

    private void DiagWatchdog()
    {
        if (_diagWatchdogLogged || _vlcPreparedFired || _diagOpenedAt < 0f ||
            Time.realtimeSinceStartup - _diagOpenedAt < 5f)
            return;

        _diagWatchdogLogged = true;
        try
        {
            var mp = _vlcPlayer.MediaPlayer;
            var s = mp.Media?.Statistics;
            Debug.LogWarning($"[VlcDiag] No prepared picture 5s after open: state={mp.State} time={mp.Time} " +
                (s is { } st
                    ? $"demuxRead={st.DemuxReadBytes} decodedVideo={st.DecodedVideo} " +
                      $"displayed={st.DisplayedPictures} lost={st.LostPictures}"
                    : "no stats"));
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcDiag] watchdog logging failed: {ex}");
        }
    }

    private static string FourCC(uint v) =>
        new string(new[] { (char) (v & 0xFF), (char) ((v >> 8) & 0xFF), (char) ((v >> 16) & 0xFF), (char) (v >> 24) });
#endif

    // LateUpdate, not Update: VLCMediaPlayer fetches libVLC's newest picture in its own Update,
    // and the two have no defined order, so blitting in Update shows the previous frame's picture.
    private void LateUpdate()
    {
        BlitToTargetTexture();
    }

#if VLC_SUPPORTED
    // A stop now would be libVLC reaching the end of a looping video, not our Stop().
    private bool LoopsOnStop => _isLooping && !_vlcStopRequested;
#endif

    private void BlitToTargetTexture()
    {
        if (_targetTexture == null || _pictureHidden)
        {
            return;
        }

#if VLC_SUPPORTED
        if (usingVlc)
        {
            BlitVlcToTarget();
            return;
        }
#endif

        BlitUnityToTarget();
    }

#if VLC_SUPPORTED
    private void BlitVlcToTarget()
    {
        // Across a loop restart VLC's output goes black until the reopened media presents its first
        // picture, so hold the last frame blitted until then.
        var playerState = _vlcPlayer.MediaPlayer?.State;
        bool playerStopping = playerState == LibVLCSharp.VLCState.Stopping ||
                               playerState == LibVLCSharp.VLCState.Stopped;
        if (LoopsOnStop && playerStopping)
        {
            return;
        }

        bool loopRestartPending = _loopRestartPictures >= 0;
        bool holdingLoopRestartFrame = loopRestartPending &&
                                       _timeWatch.PicturesPresented <= _loopRestartPictures;
        if (holdingLoopRestartFrame)
        {
            return;
        }

        if (loopRestartPending)
        {
            _loopRestartPictures = -1;
        }

        // Re-read each frame: VLC replaces the instance on a resize and drops it on Stop().
        var source = _vlcPlayer.OutputTexture;
        if (!HasSource(source))
        {
            return;
        }

        float displayAspect = RefreshVlcDisplayAspect(source);
        BlitContained(source, _targetTexture, displayAspect, _flipInBlit);
    }
#endif

    private void BlitUnityToTarget()
    {
        if (_unityVideoPlayer == null)
        {
            return;
        }

        var source = _unityVideoPlayer.texture;
        if (!HasSource(source))
        {
            return;
        }

        float sarNumerator = _unityVideoPlayer.pixelAspectRatioNumerator;
        float sarDenominator = _unityVideoPlayer.pixelAspectRatioDenominator;
        float sar = SampleAspectRatio(sarNumerator, sarDenominator);
        float displayAspect = DisplayAspect(source, _unityVideoPlayer.width, _unityVideoPlayer.height, sar);
        BlitContained(source, _targetTexture, displayAspect, false);
    }

    private static bool HasSource(Texture source) =>
        source != null && source.width > 0 && source.height > 0;

#if VLC_SUPPORTED
    private float RefreshVlcDisplayAspect(Texture source)
    {
        float textureAspect = (float) source.width / source.height;

        if (_vlcDisplayAspect > 0f)
        {
            return _vlcDisplayAspect;
        }

        bool canReadTrack = usingVlc && _vlcPlayer.MediaPlayer != null;
        if (!canReadTrack)
        {
            return textureAspect;
        }

        float displayAspect = ReadVlcDisplayAspect(source);
        if (displayAspect <= 0f)
        {
            return textureAspect;
        }

        _vlcDisplayAspect = displayAspect;
        return _vlcDisplayAspect;
    }

    // 0 while no track is readable yet (caller retries next frame, uncached).
    // On exception returns the texture aspect, which the caller latches so a
    // persistently unreadable track is not retried and re-logged every frame.
    private float ReadVlcDisplayAspect(Texture source)
    {
        LibVLCSharp.MediaTrackList tracks = null;
        LibVLCSharp.MediaTrack track = null;
        try
        {
            track = _vlcPlayer.MediaPlayer.SelectedTrack(LibVLCSharp.TrackType.Video);
            if (track == null)
            {
                tracks = _vlcPlayer.MediaPlayer.Tracks(LibVLCSharp.TrackType.Video);
                bool hasTracks = tracks != null && tracks.Count > 0;
                if (!hasTracks)
                {
                    return 0f;
                }

                track = tracks[0];
            }

            var video = track.Data.Video;
            bool hasCodedSize = video.Width > 0 && video.Height > 0;
            if (!hasCodedSize)
            {
                return 0f;
            }

            float sar = SampleAspectRatio(video.SarNum, video.SarDen);
            return DisplayAspect(source, video.Width, video.Height, sar);
        }
        catch (Exception ex)
        {
            YargLogger.LogWarning("[YargVideoPlayer] Failed to read VLC video track: " + ex.Message);
            return (float) source.width / source.height;
        }
        finally
        {
            track?.Dispose();
            tracks?.Dispose();
        }
    }
#endif

    private static float SampleAspectRatio(float numerator, float denominator)
    {
        bool known = numerator != 0f && denominator != 0f;
        if (!known)
        {
            return 1f;
        }

        return numerator / denominator;
    }

    // At coded size the picture still needs stretching by the sample aspect ratio;
    // quarter-turned, its pixels turned with it, so the ratio inverts. Already
    // display-sized (or square pixels): the texture aspect is the display aspect.
    private static float DisplayAspect(Texture texture, uint codedWidth, uint codedHeight, float sar)
    {
        float textureAspect = (float) texture.width / texture.height;

        bool known = codedWidth > 0 && codedHeight > 0 && sar > 0f;
        if (!known)
        {
            return textureAspect;
        }

        if (Mathf.Approximately(sar, 1f))
        {
            return textureAspect;
        }

        bool atCodedSize = texture.width == codedWidth && texture.height == codedHeight;
        if (atCodedSize)
        {
            return textureAspect * sar;
        }

        bool quarterTurned = texture.width == codedHeight && texture.height == codedWidth;
        if (quarterTurned)
        {
            return textureAspect / sar;
        }

        return textureAspect;
    }

    // Centers source inside dest at its display aspect, black bars in the remainder.
    // Consumers map the whole texture onto a fixed rect, so unstretched fitting is required here.
    // flip rotates the picture 180 degrees, the flipTextureX/Y the VLC player would otherwise apply.
    private static void BlitContained(Texture source, RenderTexture dest, float displayAspect, bool flip)
    {
        float destWidth = dest.width;
        float destHeight = dest.height;
        float destAspect = destWidth / destHeight;

        float width = destWidth;
        float height = destHeight;
        if (displayAspect > destAspect)
        {
            height = Mathf.Round(destWidth / displayAspect);
        }
        else
        {
            width = Mathf.Round(destHeight * displayAspect);
        }

        // Whole pixels, or the edges shimmer on half-pixels.
        float fittedX = Mathf.Round((destWidth - width) / 2f);
        float fittedY = Mathf.Round((destHeight - height) / 2f);
        var fitted = new Rect(fittedX, fittedY, width, height);

        var previous = RenderTexture.active;
        Graphics.SetRenderTarget(dest);
        GL.Clear(false, true, Color.black);
        GL.PushMatrix();
        // y-down: DrawTexture maps v=0 to the rect top, so y-up would flip the image.
        GL.LoadPixelMatrix(0, destWidth, destHeight, 0);
        if (flip)
            Graphics.DrawTexture(fitted, source, new Rect(1f, 1f, -1f, -1f), 0, 0, 0, 0);
        else
            Graphics.DrawTexture(fitted, source);
        GL.PopMatrix();
        RenderTexture.active = previous;
    }

    private void OnEnable()
    {
#if VLC_SUPPORTED
        if (usingVlc)
        {
            _timeWatch.Start();
        }
#endif
    }

    private void OnDisable()
    {
#if VLC_SUPPORTED
        _timeWatch?.Stop();
#endif
    }

    private void OnDestroy()
    {
#if VLC_SUPPORTED
        if (_vlcPlayer != null)
        {
            try
            {
                _vlcPlayer.Stop();
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning("[YargVideoPlayer] Error stopping VLC player: " + ex.Message);
            }
            Destroy(_vlcPlayer.gameObject);
        }
#endif
    }

    // ─── VLC initialization ───

#if VLC_SUPPORTED
    private void TryInitializeVLC()
    {
        try
        {
            _vlcPlayer.enabled = true;
            _vlcPlayer.playOnAwake = false;
            // On Linux Vulkan, any flip makes vlc-unity copy each frame into a Texture2D and
            // Graphics.Blit it into a second texture. Without one, the plugin writes straight into
            // OutputTexture, and the flip rides along in our own blit.
            _flipInBlit = (Application.platform is RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor) &&
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
            _vlcPlayer.flipTextureX = !_flipInBlit;
            _vlcPlayer.flipTextureY = !_flipInBlit;
            YargLogger.LogInfo(_flipInBlit
                ? "[YargVideoPlayer] VLC output: direct Vulkan, flip in blit"
                : "[YargVideoPlayer] VLC output: vlc-unity flip");
            _vlcPlayer.logPlayerActivity = false;
            _vlcPlayer.OnTextureResized += OnVLCTextureResized;

            bool playerNotReady = !_vlcPlayer.enabled ||
                                  !_vlcPlayer.didAwake ||
                                  _vlcPlayer.MediaPlayer == null;
            if (playerNotReady)
            {
                throw new InvalidOperationException("VLC player failed initialization");
            }

            _usingVLC = true;
            _timeWatch = new VlcTimeWatch(_vlcPlayer);
            _timeWatch.Start();
            YargLogger.LogInfo("[YargVideoPlayer] VLC initialized successfully");
            DiagHookPlayer();
        }
        catch (Exception ex)
        {
            if (_vlcPlayer != null)
            {
                // It was already enabled above, so it would otherwise keep updating.
                Destroy(_vlcPlayer);
                _vlcPlayer = null;
            }
            FallBackToUnity("VLC initialization failed: " + ex.Message);
        }
    }

    private void OnVLCTextureResized(RenderTexture texture)
    {
        // VLCMediaPlayer raises this with null when it tears its textures down. Throwing here
        // aborts its OnDestroy before it releases the native player, which then keeps its
        // renderer and video-output thread alive for the rest of the process.
        // A late texture from a player already given up on must not raise prepareCompleted again.
        if (texture == null || texture.height == 0 || !_usingVLC)
        {
            return;
        }

        _vlcDisplayAspect = 0f;
        RefreshVlcDisplayAspect(texture);

        // Fire once per Prepare(), matching the Unity path's self-unregistering
        // OnUnityVideoPrepared. OnTextureResized is raised on every decoded-size change, not
        // just the first, so a mid-song resolution change re-enters the caller's prepare
        // handler and re-runs the whole initial setup under the player.
        if (_vlcPreparedFired)
        {
            return;
        }

        _vlcPreparedFired = true;

        // Deliberately left playing. OpenAsync() starts playback, and the caller's prepare
        // handler seeks to the video's start position -- a seek issued while stopped or paused
        // is silently dropped, and Stop() releases libVLC's input entirely with nothing here
        // to reopen it. The handler pauses once its seek is away.
        prepareCompleted?.Invoke(this);
    }

    private void FallBackToUnity(string reason)
    {
        YargLogger.LogInfo($"[YargVideoPlayer] {reason}; using Unity VideoPlayer");
        _usingVLC = false;
        _unityVideoPlayer.enabled = true;
        // Prepare() configures the player, so the Unity path stays identical whether we got
        // here via fallback or via a VLC-less build.
    }
#endif

    private void ClearTargetTexture()
    {
        if (_targetTexture == null)
        {
            return;
        }

        var previous = RenderTexture.active;
        Graphics.SetRenderTarget(_targetTexture);
        GL.Clear(false, true, Color.black);
        RenderTexture.active = previous;
    }

    private void OnUnityVideoPrepared(VideoPlayer vp)
    {
        _unityVideoPlayer.prepareCompleted -= OnUnityVideoPrepared;
        prepareCompleted?.Invoke(this);
    }

    // Unity's seekCompleted can arrive before time reflects the seek (seen in the same frame the
    // seek was issued, with time still at the pre-seek position). A park would then record that
    // stale position as its frame, so a seek only completes once time is near the target.
    // Loose because Unity can land a little off a mid-GOP target; a stale position is a whole
    // rewind away.
    private const double UNITY_SEEK_LANDED_WINDOW = 0.25;

    private bool _unitySeekPending;
    private double _unitySeekTarget;
    private float _unitySeekTimeout;
    private Coroutine _unitySeekDeadline;

    private bool UnitySeekLanded(VideoPlayer player) =>
        Math.Abs(player.time - _unitySeekTarget) < UNITY_SEEK_LANDED_WINDOW;

    private void OnUnitySeekCompleted(VideoPlayer vp)
    {
        // Not one of ours (e.g. a loop): pass it straight on.
        if (!_unitySeekPending || UnitySeekLanded(vp))
        {
            FinishUnitySeek();
            return;
        }

        // Confirm on the first frame from the new position. frameReady costs a little per frame,
        // so it is on only until then. Every caller plays across the seek, so frames do arrive;
        // the deadline covers one that doesn't. Realtime: the song's pause sets timeScale to 0.
        if (_unitySeekDeadline != null)
            return;

        vp.sendFrameReadyEvents = true;
        vp.frameReady += OnUnityFrameReady;
        _unitySeekDeadline = StartCoroutine(UnitySeekDeadline(_unitySeekTimeout));
    }

    private void OnUnityFrameReady(VideoPlayer vp, long frameIdx)
    {
        if (UnitySeekLanded(vp))
            FinishUnitySeek();
    }

    private IEnumerator UnitySeekDeadline(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        _unitySeekDeadline = null;
        YargLogger.LogFormatWarning("[YargVideoPlayer] Seek to {0:F4} unconfirmed {1:F2}s after seekCompleted (at {2:F4})",
            _unitySeekTarget, seconds, _unityVideoPlayer.time);
        FinishUnitySeek();
    }

    // Stops watching a pending Unity seek without completing it.
    private void EndUnitySeek()
    {
        _unitySeekPending = false;
        if (_unitySeekDeadline != null)
        {
            StopCoroutine(_unitySeekDeadline);
            _unitySeekDeadline = null;
        }

        if (_unityVideoPlayer != null)
        {
            _unityVideoPlayer.frameReady -= OnUnityFrameReady;
            _unityVideoPlayer.sendFrameReadyEvents = false;
        }
    }

    private void FinishUnitySeek()
    {
        EndUnitySeek();
        seekCompleted?.Invoke(this);
    }

    private void OnUnityVideoError(VideoPlayer vp, string message)
    {
        YargLogger.LogError(message);
#if VLC_SUPPORTED
        // Once per session: every later video that fails would repeat the same advice.
        if (!_vlcHintLogged)
        {
            _vlcHintLogged = true;
            YargLogger.LogWarning(
                $"[YargVideoPlayer] Unity's video player can't play '{_url}'. {VlcLibraryLoader.MissingVlcHint()}");
        }
#endif
    }

#if VLC_SUPPORTED
    private static bool _vlcHintLogged;

    // Statics survive Editor Play sessions when domain reload is disabled.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetVlcHint() => _vlcHintLogged = false;
#endif
}
