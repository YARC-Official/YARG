using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Gameplay;
using YARG.Helpers.Extensions;
using YARG.Settings;
using YARG.Venue.Characters;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;
using Random = UnityEngine.Random;

namespace YARG.Venue.VenueCamera
{
    /// <summary>
    /// Films one band member at a time into the camera's target texture, for a screen in the venue. The member is
    /// the only one playing, else whoever has a solo, else whoever just activated Star Power, else a random member
    /// who is playing. The global shader float _YargScreenCameraLive is 1 while a member is being filmed.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class VenueScreenCamera : GameplayBehaviour
    {
        [Serializable]
        public struct Framing
        {
            public CharacterType  Subject;
            public HumanBodyBones Bone;
            public float          HeightAboveBone;
            [Tooltip("Measures yaw and pitch from where the bone points instead of where the character stands.")]
            public bool           TurnsWithBone;
            public bool           ForSolos;
            public float          YawDegrees;
            public float          PitchDegrees;
            public float          Distance;
            public float          FieldOfView;
        }

        private const float STAR_POWER_SHOT_SECONDS = 4f;
        private const float SECONDS_TO_FADE_BETWEEN_LIVE_AND_IDLE = 0.4f;
        // How fast the camera closes the gap to where the bone has moved or turned to, per second
        private const float POSITION_CATCH_UP_RATE = 12f;
        private const float DIRECTION_CATCH_UP_RATE = 15f;
        // The feed costs a second render of the venue, and a screen in the background does not need the game's frame rate
        private const int MOST_RENDERS_PER_SECOND = 30;

        private static readonly int _liveId = Shader.PropertyToID("_YargScreenCameraLive");

        [SerializeField]
        private Framing[] _framings = Array.Empty<Framing>();

        [Space]
        [Tooltip("Cameras of the venue that have the screen in view.")]
        [SerializeField]
        private Camera[] _camerasThatShowTheScreen = Array.Empty<Camera>();
        [Tooltip("How often a camera cut to a close-up of one member goes to one of those cameras instead, " +
            "with the close-up on the screen.")]
        [Range(0f, 1f)]
        [SerializeField]
        private float _chanceToTakeCloseUpCuts;

        private readonly Dictionary<CharacterType, List<(double Start, double End)>> _partsByMember = new();
        private readonly Dictionary<CharacterType, List<(double Start, double End)>> _solosByMember = new();
        private double[] _measureTimes;

        private Camera                _camera;
        private List<VenueScreenShot> _shots;
        private int                   _shotIndex;

        private readonly HashSet<int> _enginesInStarPower = new();
        private CharacterType _starPowerSubject;
        private double        _starPowerShotStart = double.MinValue;

        private CharacterType? _closeUpSubject;

        private CharacterType? _subject;
        private bool           _subjectIsSoloing;
        private Framing        _framing;
        private Transform      _subjectRoot;
        private Transform      _bone;
        private Vector3        _smoothedCenter;
        private Vector3        _smoothedDirectionToCamera;

        private float _live;
        private float _secondsSinceRender;

        protected override void GameplayAwake()
        {
            _camera = GetComponent<Camera>();
            RenderPipelineManager.beginCameraRendering += HideFeedFromItsOwnCamera;
            RenderPipelineManager.endCameraRendering += ShowFeedAgain;
        }

        protected override void GameplayDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= HideFeedFromItsOwnCamera;
            RenderPipelineManager.endCameraRendering -= ShowFeedAgain;
            Shader.SetGlobalFloat(_liveId, 0f);
        }

        protected override void OnChartLoaded(SongChart chart)
        {
            _measureTimes = chart.SyncTrack.Beatlines.Where(beatline => beatline.Type == BeatlineType.Measure)
                .Select(beatline => beatline.Time).ToArray();

            var guitar = FindExpertDifficulty(chart, Instrument.FiveFretGuitar, Instrument.SixFretGuitar);
            var bass = FindExpertDifficulty(chart, Instrument.FiveFretBass, Instrument.SixFretBass);
            AddPartsAndSolos(CharacterType.Guitar, guitar?.Notes, guitar?.Phrases);
            AddPartsAndSolos(CharacterType.Bass, bass?.Notes, bass?.Phrases);
            if (chart.ProDrums.TryGetDifficulty(Difficulty.Expert, out var drums))
            {
                AddPartsAndSolos(CharacterType.Drums, drums.Notes, drums.Phrases);
            }

            if (chart.Keys.TryGetDifficulty(Difficulty.Expert, out var keys))
            {
                AddPartsAndSolos(CharacterType.Keys, keys.Notes, keys.Phrases);
            }

            var vocalPhrases = chart.Vocals.Parts.Count > 0 && chart.Vocals.Parts[0].NotePhrases.Count > 0
                ? chart.Vocals.Parts[0].NotePhrases.Cast<ChartEvent>()
                : chart.Lyrics.Phrases;
            AddPartsAndSolos(CharacterType.Vocals, vocalPhrases, null);
        }

        private static InstrumentDifficulty<GuitarNote> FindExpertDifficulty(SongChart chart,
            Instrument fiveFretInstrument, Instrument sixFretInstrument)
        {
            if (chart.TryGetFiveFretDifficulty(fiveFretInstrument, Difficulty.Expert, out var fiveFret) &&
                fiveFret.Notes.Count > 0)
            {
                return fiveFret;
            }

            return chart.TryGetSixFretDifficulty(sixFretInstrument, Difficulty.Expert, out var sixFret)
                ? sixFret
                : null;
        }

        private void AddPartsAndSolos(CharacterType member, IEnumerable<ChartEvent> notes, List<Phrase> phrases)
        {
            _partsByMember[member] = VenueScreenShotList.FindParts(
                (notes ?? Enumerable.Empty<ChartEvent>()).Select(note => (note.Time, note.TimeEnd)), _measureTimes);
            _solosByMember[member] = (phrases ?? new List<Phrase>()).Where(phrase => phrase.Type == PhraseType.Solo)
                .Select(phrase => (phrase.Time, phrase.TimeEnd)).ToList();
        }

        /// <summary>
        /// Called by the <see cref="CameraManager"/> for every camera cut. Returns true when the screen takes the
        /// cut's close-up, with the camera the venue should show instead.
        /// </summary>
        public bool TryTakeCloseUp(CameraCutEvent cut, out Camera cameraThatShowsTheScreen)
        {
            cameraThatShowsTheScreen = null;
            _closeUpSubject = null;
            if (_camerasThatShowTheScreen.Length == 0 || Random.value >= _chanceToTakeCloseUpCuts ||
                !TryGetCloseUpSubject(cut.Subject, out var subject) || !CanFilm(subject, false))
            {
                return false;
            }

            _closeUpSubject = subject;
            cameraThatShowsTheScreen = _camerasThatShowTheScreen.Pick();
            return true;
        }

        public void EndCloseUp()
        {
            _closeUpSubject = null;
        }

        private static bool TryGetCloseUpSubject(CameraCutEvent.CameraCutSubject cutSubject, out CharacterType subject)
        {
            CharacterType? found = cutSubject switch
            {
                CameraCutEvent.CameraCutSubject.Guitar or CameraCutEvent.CameraCutSubject.GuitarCloseup
                    or CameraCutEvent.CameraCutSubject.GuitarCloseupHead => CharacterType.Guitar,
                CameraCutEvent.CameraCutSubject.Bass or CameraCutEvent.CameraCutSubject.BassCloseup
                    or CameraCutEvent.CameraCutSubject.BassCloseupHead => CharacterType.Bass,
                CameraCutEvent.CameraCutSubject.Drums or CameraCutEvent.CameraCutSubject.DrumsKick
                    or CameraCutEvent.CameraCutSubject.DrumsCloseupHand
                    or CameraCutEvent.CameraCutSubject.DrumsCloseupHead => CharacterType.Drums,
                CameraCutEvent.CameraCutSubject.Vocals or CameraCutEvent.CameraCutSubject.VocalsCloseup
                    => CharacterType.Vocals,
                CameraCutEvent.CameraCutSubject.Keys or CameraCutEvent.CameraCutSubject.KeysCloseupHand
                    or CameraCutEvent.CameraCutSubject.KeysCloseupHead => CharacterType.Keys,
                _ => null
            };

            subject = found ?? default;
            return found.HasValue;
        }

        private void LateUpdate()
        {
            if (GameManager.Paused)
            {
                return;
            }

            FindWhoActivatedStarPower();
            var subject = ChooseSubject(out bool isSoloing);
            if (subject != _subject || (subject.HasValue && isSoloing != _subjectIsSoloing))
            {
                CutTo(subject, isSoloing);
            }

            bool isLive = _subject.HasValue && _bone != null;
            _live = Mathf.MoveTowards(_live, isLive ? 1f : 0f, Time.deltaTime / SECONDS_TO_FADE_BETWEEN_LIVE_AND_IDLE);
            Shader.SetGlobalFloat(_liveId, _live);
            if (isLive)
            {
                MoveCameraWithBone();
                RenderAtScreenFrameRate();
            }
        }

        private void FindWhoActivatedStarPower()
        {
            var engines = GameManager.EngineManager?.Engines;
            if (engines == null)
            {
                return;
            }

            foreach (var engine in engines)
            {
                if (!engine.BaseEngine.BaseStats.IsStarPowerActive)
                {
                    _enginesInStarPower.Remove(engine.EngineId);
                }
                else if (_enginesInStarPower.Add(engine.EngineId))
                {
                    _starPowerSubject = FindMemberPlaying(engine.Instrument);
                    _starPowerShotStart = GameManager.VisualTime;
                }
            }
        }

        private static CharacterType FindMemberPlaying(Instrument instrument)
        {
            return instrument switch
            {
                Instrument.FiveFretBass or Instrument.SixFretBass or Instrument.ProBass_17Fret
                    or Instrument.ProBass_22Fret => CharacterType.Bass,
                Instrument.FourLaneDrums or Instrument.ProDrums or Instrument.FiveLaneDrums or Instrument.EliteDrums
                    => CharacterType.Drums,
                Instrument.Keys or Instrument.SixLaneKeys or Instrument.ProKeys => CharacterType.Keys,
                Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals => CharacterType.Vocals,
                _ => CharacterType.Guitar
            };
        }

        private CharacterType? ChooseSubject(out bool isSoloing)
        {
            isSoloing = false;
            if (_closeUpSubject.HasValue)
            {
                return _closeUpSubject;
            }

            var characters = GameManager.VenueCharacterManager?.Characters;
            if (characters == null || characters.Count == 0)
            {
                return null;
            }

            _shots ??= VenueScreenShotList.Build(
                _partsByMember.Where(parts => CanFilm(parts.Key, false))
                    .ToDictionary(parts => parts.Key, parts => parts.Value),
                _solosByMember, _measureTimes, new System.Random());
            if (_shots.Count == 0 || GameManager.VisualTime < _shots[0].Time)
            {
                return null;
            }

            if (GameManager.VisualTime < _shots[_shotIndex].Time)
            {
                _shotIndex = 0;
            }

            while (_shotIndex + 1 < _shots.Count && _shots[_shotIndex + 1].Time <= GameManager.VisualTime)
            {
                _shotIndex++;
            }

            var shot = _shots[_shotIndex];
            double secondsSinceStarPower = GameManager.VisualTime - _starPowerShotStart;
            if (shot.Reason == VenueScreenShotReason.RandomMemberPlaying && secondsSinceStarPower >= 0 &&
                secondsSinceStarPower < STAR_POWER_SHOT_SECONDS && CanFilm(_starPowerSubject, false))
            {
                return _starPowerSubject;
            }

            isSoloing = shot.Reason == VenueScreenShotReason.Solo;
            return shot.Reason == VenueScreenShotReason.NobodyIsPlaying ? null : shot.Subject;
        }

        private bool CanFilm(CharacterType member, bool isSoloing)
        {
            var characters = GameManager.VenueCharacterManager?.Characters;
            return characters != null && characters.ContainsKey(member) &&
                _framings.Any(framing => framing.Subject == member && (isSoloing || !framing.ForSolos));
        }

        private void CutTo(CharacterType? subject, bool isSoloing)
        {
            _subject = subject;
            _subjectIsSoloing = isSoloing;
            _bone = null;
            if (!subject.HasValue)
            {
                return;
            }

            var framings = _framings.Where(framing => framing.Subject == subject.Value).ToArray();
            var framingsForTheMoment = framings.Where(framing => framing.ForSolos == isSoloing).ToArray();
            _framing = (framingsForTheMoment.Length > 0 ? framingsForTheMoment : framings).Pick();

            var character = GameManager.VenueCharacterManager.Characters[subject.Value];
            var animator = character.GetComponent<Animator>();
            _subjectRoot = character.transform;
            _bone = animator.isHuman ? animator.GetBoneTransform(_framing.Bone) : null;
            if (_bone == null)
            {
                return;
            }

            _camera.fieldOfView = _framing.FieldOfView;
            _smoothedCenter = FindCenter();
            _smoothedDirectionToCamera = FindDirectionToCamera();
            _secondsSinceRender = float.MaxValue;
        }

        private void MoveCameraWithBone()
        {
            _smoothedCenter = Vector3.Lerp(_smoothedCenter, FindCenter(),
                1f - Mathf.Exp(-POSITION_CATCH_UP_RATE * Time.deltaTime));
            _smoothedDirectionToCamera = Vector3.Slerp(_smoothedDirectionToCamera, FindDirectionToCamera(),
                1f - Mathf.Exp(-DIRECTION_CATCH_UP_RATE * Time.deltaTime));

            transform.SetPositionAndRotation(_smoothedCenter + _smoothedDirectionToCamera * _framing.Distance,
                Quaternion.LookRotation(-_smoothedDirectionToCamera, Vector3.up));
        }

        private Vector3 FindCenter()
        {
            return _bone.position + Vector3.up * _framing.HeightAboveBone;
        }

        private Vector3 FindDirectionToCamera()
        {
            var facing = _framing.TurnsWithBone ? _bone : _subjectRoot;
            var raisedByPitch = Quaternion.AngleAxis(-_framing.PitchDegrees, facing.right) * facing.forward;
            return Quaternion.AngleAxis(_framing.YawDegrees, facing.up) * raisedByPitch;
        }

        private void RenderAtScreenFrameRate()
        {
            int venueFramesPerSecond = SettingsManager.Settings.VenueFpsCap.Value;
            int framesPerSecond = venueFramesPerSecond > 0
                ? Mathf.Min(venueFramesPerSecond, MOST_RENDERS_PER_SECOND)
                : MOST_RENDERS_PER_SECOND;
            _secondsSinceRender += Time.deltaTime;
            if (_secondsSinceRender < 1f / framesPerSecond)
            {
                return;
            }

            _secondsSinceRender = 0f;
            _camera.Render();
        }

        private void HideFeedFromItsOwnCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera == _camera)
            {
                Shader.SetGlobalFloat(_liveId, 0f);
            }
        }

        private void ShowFeedAgain(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera == _camera)
            {
                Shader.SetGlobalFloat(_liveId, _live);
            }
        }
    }
}
