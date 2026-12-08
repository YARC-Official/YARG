using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Chart.Events;
using YARG.Core.Logging;
using YARG.Gameplay;
using AnimationEvent = YARG.Core.Chart.AnimationEvent;
using CharacterStateType = YARG.Core.Chart.Events.CharacterState.CharacterStateType;
using HandMapType = YARG.Core.Chart.Events.HandMap.HandMapType;
using StrumMapType = YARG.Core.Chart.Events.StrumMap.StrumMapType;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;

namespace YARG.Venue.Characters
{
    public class CharacterManager : GameplayBehaviour
    {

        [SerializeField]
        private GameObject _venue;

        [SerializeField]
        private Vector3 _wind;
        private Vector3 _lastUpdatedWind     = Vector3.zero;
        private bool    _lastKnownPausedState = false;

        private readonly Dictionary<CharacterType, VenueCharacter> _characters = new();
        public           Dictionary<CharacterType, VenueCharacter> Characters => _characters;

        private Dictionary<CharacterType, List<PerformerEvent>> SingalongEventsByCharacter { get; } = new();
        private Dictionary<CharacterType, List<LipsyncEvent>>   LipsyncDataByCharacter     { get; } = new();
        private readonly CharacterType[] _lipsyncAssignmentPriority = {
            CharacterType.Vocals,
            CharacterType.Guitar,
            CharacterType.Bass,
            CharacterType.Drums,
            CharacterType.Keys // In RB, keys just replaces either guitar or bass, so we'll just assign it last if no other characters are available
        };

        private DrumCharacterHelper _drumCharacterHelper = new();

        // Ugh, the different note types ruin me again
        private List<ChartEvent>   _vocalEvents;
        private List<DrumNote>     _drumNotes;
        private List<GuitarNote>   _guitarNotes;
        private List<GuitarNote>   _bassNotes;
        private List<GuitarNote>   _keysNotes;
        private List<ProKeysNote>  _proKeysNotes;

        private List<LyricsPhrase> _lyricPhrases;

        private List<AnimationEvent> _guitarAnimationEvents;
        private List<AnimationEvent> _bassAnimationEvents;
        private List<AnimationEvent> _drumAnimationEvents;

        private List<List<LipsyncEvent>> LipsyncEventsByPart { get; } = new();

        private int _guitarNoteIndex;
        private int _bassNoteIndex;
        private int _keysNoteIndex;
        private int _proKeysNoteIndex;
        private int _drumNoteIndex;
        private int _vocalEventIndex;

        private int _guitarAnimationIndex;
        private int _bassAnimationIndex;
        private int _drumAnimationIndex;

        private int _guitarTriggerIndex;
        private int _bassTriggerIndex;
        private int _drumTriggerIndex;
        private int _keysTriggerIndex;
        private int _proKeysTriggerIndex;
        private int _vocalTriggerIndex;

        private List<TempoChange> _tempoList;
        private int               _tempoIndex;
        private int               _previousTempoIndex;
        private TempoChange       _currentTempo;

        private double                 _hatTimer;

        // Text event animation triggers from the individual instrumentdifficulty tracks
        private List<AnimationTrigger> _guitarMaps;
        private List<AnimationTrigger> _bassMaps;
        private List<AnimationTrigger> _drumMaps;
        private List<AnimationTrigger> _vocalMaps;
        private List<AnimationTrigger> _keysMaps;
        private List<AnimationTrigger> _proKeysMaps;

        private bool _songHasDrumAnimations;

        private double _chartEndTime;
        private bool   _endTriggered;

        public double SongTime => GameManager.SongTime;

        // 120 BPM until the first tempo change has been reached
        private const double DEFAULT_SECONDS_PER_BEAT = 0.5;

        private double CurrentSecondsPerBeat =>
            _currentTempo != null && _currentTempo.SecondsPerBeat > 0
                ? _currentTempo.SecondsPerBeat
                : DEFAULT_SECONDS_PER_BEAT;

        protected override void OnChartLoaded(SongChart chart)
        {
            // Get the expert notes for each track, falling back from 5-fret to 6-fret if needed
            // TODO: This should get the highest available difficulty, in case Expert doesn't exist
            var guitarTrack = TryGetFretTrack(chart, Instrument.FiveFretGuitar, Instrument.SixFretGuitar, out var guitarId);
            var bassTrack   = TryGetFretTrack(chart, Instrument.FiveFretBass,   Instrument.SixFretBass,   out var bassId);
            var keysId      = chart.Keys.GetDifficulty(Difficulty.Expert);
            var proKeysId   = chart.ProKeys.GetDifficulty(Difficulty.Expert);
            var vocalsId    = chart.Vocals.Parts[0].CloneAsInstrumentDifficulty();
            var drumsId     = chart.ProDrums.GetDifficulty(Difficulty.Expert);

            var drumsTrack  = chart.GetDrumsTrack(Instrument.ProDrums);
            var vocalsTrack = chart.GetVocalsTrack(Instrument.Vocals);
            var keysTrack   = chart.GetFiveFretTrack(Instrument.Keys);
            var proKeysTrack = chart.ProKeys;

            _guitarNotes = guitarId.Notes;
            _bassNotes = bassId.Notes;
            _keysNotes = keysId.Notes;
            _proKeysNotes = proKeysId.Notes;
            _drumNotes = drumsId.Notes;

            _vocalEvents = new List<ChartEvent>();
            if (vocalsId.Notes.Count > 0)
            {
                foreach (var note in vocalsId.Notes)
                {
                    var phraseClone = note.Clone();
                    phraseClone.RemovePercussionChildNotes();

                    foreach (var phraseNote in phraseClone.ChildNotes)
                    {
                        _vocalEvents.Add(phraseNote);
                    }
                }
            }
            else
            {
                foreach (var lyric in chart.Lyrics.Phrases)
                {
                    var phraseClone = lyric.Clone();

                    foreach (var phraseNote in phraseClone.Lyrics)
                    {
                        _vocalEvents.Add(phraseNote);
                    }
                }
            }

            _lyricPhrases = chart.Lyrics.Phrases;

            _vocalMaps = GenerateMap(_vocalEvents);

            _guitarAnimationEvents = guitarTrack.Animations.AnimationEvents;
            _bassAnimationEvents = bassTrack.Animations.AnimationEvents;
            _drumAnimationEvents = drumsTrack.Animations.AnimationEvents;

            // We can generate passable drum animations, so do that if necessary
            if (_drumAnimationEvents.Count < 1)
            {
                GenerateDrumsAnimations();
            }

            LipsyncEventsByPart.AddRange(chart.LipsyncEventsByPart);

            // This will eventually be combined into the animation events stuff, but for now the text events from the
            // individual instrument difficulties are separate
            _guitarMaps = ProcessAnimationEvents(guitarTrack);
            _bassMaps = ProcessAnimationEvents(bassTrack);
            _drumMaps = ProcessAnimationEvents(drumsTrack);
            _vocalMaps = ProcessAnimationEvents(vocalsTrack);
            _keysMaps = ProcessAnimationEvents(keysTrack);
            _proKeysMaps = ProcessAnimationEvents(proKeysTrack);

            _tempoList = chart.SyncTrack.Tempos;

            // If we have at least [idle] and [playing] set ChartHasAnimations for the character
            if (_guitarMaps.Count < 1)
            {
                _guitarMaps = GenerateMap(_guitarNotes);
            }

            if (_bassMaps.Count < 1)
            {
                _bassMaps = GenerateMap(_bassNotes);
            }

            if (_drumMaps.Count < 1)
            {
                _drumMaps = GenerateMap(_drumNotes);
            }

            if (_vocalMaps.Count < 1)
            {
                _vocalMaps = GenerateMap(_vocalEvents);
            }

            var (_, endEvent) = chart.GetMusicEvents();
            if (endEvent != null)
            {
                _chartEndTime = endEvent.Time;
            }
            else
            {
                _chartEndTime = GameManager.LastNoteTime;
            }

            // Register self with GameManager
            GameManager.SetVenueCharacterManager(this);
        }

        public void Initialize(bool usingCustomChar)
        {
            Initialize(usingCustomChar ? new HashSet<CharacterType> { CharacterType.Vocals } : null);
        }

        public void Initialize(HashSet<CharacterType> customCharacterSlots = null)
        {
            // Find all the characters in the venue, done here because OnChartLoaded can get called before any
            // replacement characters are loaded.
            _characters.Clear();
            var venueCharacters = _venue.GetComponentsInChildren<VenueCharacter>(false);

            foreach (var character in venueCharacters)
            {
                if (!character.isActiveAndEnabled)
                {
                    continue;
                }
                bool isCustom = customCharacterSlots != null && customCharacterSlots.Contains(character.Type);
                character.Initialize(this, isCustom);
                _characters.Add(character.Type, character);
            }
            InitializeLipsync();
            GameManager.SetVenueCharacterManager(this);
        }

        private void InitializeLipsync()
        {
            YargLogger.LogFormatDebug("Initializing lipsync for {0} characters and {1} parts", _characters.Count, LipsyncEventsByPart.Count);
            YargLogger.LogFormatDebug("Singer Preference: {0}", string.Join(", ", GameManager.Chart.SingerPreference.Select(x => x.ToString())));
            var unassignedLipsyncEventIndices = new List<int>();
            for (int i = 0; i < LipsyncEventsByPart.Count; i++)
            {
                if (i > GameManager.Chart.SingerPreference.Length - 1)
                {
                    unassignedLipsyncEventIndices.Add(i);
                    continue;
                }

                var singerPreference = GameManager.Chart.SingerPreference[i];
                if (singerPreference is Performer.None)
                {
                    unassignedLipsyncEventIndices.Add(i);
                    continue;
                }

                var characterType = VenueCharacter.CharacterTypeFromPerformer(singerPreference)!.Value;
                var lipsyncEvents = LipsyncEventsByPart[i];
                YargLogger.LogFormatDebug("Assigning lipsync events for part {0} to preferred character {1}", i,
                    characterType);
                LipsyncDataByCharacter[characterType] = lipsyncEvents;
            }

            foreach (var lipsyncEventIndex in unassignedLipsyncEventIndices)
            {
                YargLogger.LogFormatDebug("Assigning unassigned lipsync events for part {0}", lipsyncEventIndex);
                var lipsyncEvents = LipsyncEventsByPart[lipsyncEventIndex];
                var characterType = GetFirstCharacterTypeWithoutLipsync();
                if (characterType is null)
                {
                    YargLogger.LogWarning("No available character to assign unassigned lipsync events to");
                    return;
                }

                YargLogger.LogFormatDebug("Assigning unassigned lipsync events for part {0} to character {1}",
                    lipsyncEventIndex, characterType);
                LipsyncDataByCharacter[characterType.Value] = lipsyncEvents;
            }

            foreach (var (characterType, character) in _characters)
            {
                SingalongEventsByCharacter[characterType] = GetSingalongEventsForCharacterType(characterType);
                if (SingalongEventsByCharacter[characterType].Count > 0)
                {
                    YargLogger.LogFormatDebug("Assigning {1} singalong events to character {0}",
                        characterType, SingalongEventsByCharacter[characterType].Count);
                }
                AssignLipsyncToCharacter(character);
            }
        }

        /// <summary>
        /// Gets the singalong events for a given character type, taking into account the singer preference and the performer events in the chart.
        /// </summary>
        /// <param name="characterType"> The type of the character for which to get singalong events. </param>
        /// <returns> A list of singalong events (PerformerEvent) for the specified character type. </returns>
        private List<PerformerEvent> GetSingalongEventsForCharacterType(CharacterType characterType)
        {
            if (characterType is CharacterType.Vocals || GameManager.Chart.VenueTrack.Performer.Count == 0)
            {
                return new List<PerformerEvent>();
            }
            // Performer is not in BandSongPref, just give them their events
            if (!GameManager.Chart.SingerPreference.Contains(VenueCharacter.PerformerFromCharacterType(characterType)))
            {
                return GameManager.Chart.VenueTrack.Performer.Where(x =>
                    x.Type is PerformerEventType.Singalong &&
                    x.Performers.HasFlag(VenueCharacter.PerformerFromCharacterType(characterType))).ToList();
            }
            int prefIndex = GameManager.Chart.SingerPreference.ToList().IndexOf(VenueCharacter.PerformerFromCharacterType(characterType));
            var performerToFetch = prefIndex switch
            {
                1 => Performer.Guitar,
                2 => Performer.Bass,
                3 => Performer.Drums,
                _ => Performer.None
            };
            if (performerToFetch is Performer.None)
            {
                return new List<PerformerEvent>();
            }
            return GameManager.Chart.VenueTrack.Performer.Where(x =>
                x.Type is PerformerEventType.Singalong &&
                x.Performers.HasFlag(performerToFetch)).ToList();
        }
        /// <summary>
        /// <p> Assigns lipsync and singalong events to a given character based on their type and the available lipsync data. </p>
        /// <p> If the character is not a <see cref="VRMCharacter"/>, nothing happens. </p>
        /// <p> If lipsync events are found for the character's type, they are assigned to the character along with any singalong events. </p>
        /// <p> If no specific lipsync events are found for the character's type, but there are lipsync events available from the Vocals part, those events are assigned instead. </p>
        /// </summary>
        /// <param name="character"> The character to which to assign lipsync events. </param>
        public void AssignLipsyncToCharacter(VenueCharacter character)
        {
            if (character is not VRMCharacter vrmCharacter)
            {
                return;
            }

            if (LipsyncDataByCharacter.TryGetValue(character.Type, out var lipsyncEvents))
            {
                YargLogger.LogFormatDebug("Assigning {1} lipsync events to character {0}",
                    character.Type, lipsyncEvents.Count);
                vrmCharacter.InitializeLipsync(lipsyncEvents, SingalongEventsByCharacter[character.Type]);
            }
            else if (LipsyncEventsByPart.Count >= 1 && SingalongEventsByCharacter.TryGetValue(character.Type, out var singalongEvents) && singalongEvents.Count > 0)
            {
                YargLogger.LogFormatDebug(
                    "Assigning {1} singalong lipsync events from Vocals to character {0}",
                    character.Type, LipsyncEventsByPart[0].Count);
                vrmCharacter.InitializeLipsync(LipsyncEventsByPart[0],
                    SingalongEventsByCharacter[character.Type]);
            }
        }

        private CharacterType? GetFirstCharacterTypeWithoutLipsync()
        {
            foreach (var characterType in _lipsyncAssignmentPriority)
            {
                if (!LipsyncDataByCharacter.ContainsKey(characterType))
                {
                    return characterType;
                }
            }
            return null;
        }

        private void Update()
        {
            bool tempoChanged = false;

            while (_tempoList.Count > 0 && _tempoIndex < _tempoList.Count &&
                _tempoList[_tempoIndex].Time <= GameManager.SongTime)
            {
                _currentTempo = _tempoList[_tempoIndex];
                tempoChanged = true;
                _tempoIndex++;
            }

            // For each character, use its type to determine which track it is on, then trigger an animation if the note type is correct for that
            foreach (var key in _characters.Keys)
            {
                var character = _characters[key];

                if (tempoChanged && _currentTempo != null && _currentTempo.SecondsPerBeat > 0)
                {
                    character.UpdateTempo(_currentTempo.SecondsPerBeat);
                }
                switch (key)
                {
                    case CharacterType.Guitar:
                        ProcessGuitar(character);
                        break;
                    case CharacterType.Bass:
                        ProcessBass(character);
                        break;
                    case CharacterType.Vocals:
                        ProcessVocals(character);
                        break;
                    case CharacterType.Drums:
                        ProcessDrums(character);
                        break;
                }

                if (_lastKnownPausedState != GameManager.Paused && character is VRMCharacter)
                {
                    ((VRMCharacter) character).SetSpringPause(GameManager.Paused);
                }

                if (_wind != _lastUpdatedWind && character is VRMCharacter)
                {
                    ((VRMCharacter) character).SetWind(_wind);
                }

                if (_chartEndTime > 0 && GameManager.VisualTime >= _chartEndTime && !_endTriggered)
                {
                    _endTriggered = true;
                    character.TriggerEnd();
                }
            }

            _lastKnownPausedState = GameManager.Paused;
            _lastUpdatedWind = _wind;
        }

        public void ResetTime(double time)
        {
            _guitarNoteIndex = 0;
            _bassNoteIndex = 0;
            _drumNoteIndex = 0;
            _keysNoteIndex = 0;
            _proKeysNoteIndex = 0;
            _vocalEventIndex = 0;

            _guitarAnimationIndex = 0;
            _bassAnimationIndex = 0;
            _drumAnimationIndex = 0;

            _guitarTriggerIndex = 0;
            _bassTriggerIndex = 0;
            _drumTriggerIndex = 0;
            _keysTriggerIndex = 0;
            _proKeysTriggerIndex = 0;
            _vocalTriggerIndex = 0;

            _endTriggered = false;

            while (_guitarNoteIndex < _guitarNotes.Count && _guitarNotes[_guitarNoteIndex].Time < time)
            {
                _guitarNoteIndex++;
            }

            while (_bassNoteIndex < _bassNotes.Count && _bassNotes[_bassNoteIndex].Time < time)
            {
                _bassNoteIndex++;
            }

            while (_drumNoteIndex < _drumNotes.Count && _drumNotes[_drumNoteIndex].Time < time)
            {
                _drumNoteIndex++;
            }

            while (_keysNoteIndex < _keysNotes.Count && _keysNotes[_keysNoteIndex].Time < time)
            {
                _keysNoteIndex++;
            }

            while (_proKeysNoteIndex < _proKeysNotes.Count && _proKeysNotes[_proKeysNoteIndex].Time < time)
            {
                _proKeysNoteIndex++;
            }

            while (_vocalEventIndex < _vocalEvents.Count && _vocalEvents[_vocalEventIndex].Time < time)
            {
                _vocalEventIndex++;
            }

            while (_guitarAnimationIndex < _guitarAnimationEvents.Count &&
                _guitarAnimationEvents[_guitarAnimationIndex].Time < time)
            {
                _guitarAnimationIndex++;
            }

            while (_bassAnimationIndex < _bassAnimationEvents.Count &&
                _bassAnimationEvents[_bassAnimationIndex].Time < time)
            {
                _bassAnimationIndex++;
            }

            while (_drumAnimationIndex < _drumAnimationEvents.Count &&
                _drumAnimationEvents[_drumAnimationIndex].Time < time)
            {
                _drumAnimationIndex++;
            }

            while (_guitarTriggerIndex < _guitarMaps.Count && _guitarMaps[_guitarTriggerIndex].Time < time)
            {
                _guitarTriggerIndex++;
            }

            while (_bassTriggerIndex < _bassMaps.Count && _bassMaps[_bassTriggerIndex].Time < time)
            {
                _bassTriggerIndex++;
            }

            while (_drumTriggerIndex < _drumMaps.Count && _drumMaps[_drumTriggerIndex].Time < time)
            {
                _drumTriggerIndex++;
            }

            while (_keysTriggerIndex < _keysMaps.Count && _keysMaps[_keysTriggerIndex].Time < time)
            {
                _keysTriggerIndex++;
            }

            while (_proKeysTriggerIndex < _proKeysMaps.Count && _proKeysMaps[_proKeysTriggerIndex].Time < time)
            {
                _proKeysTriggerIndex++;
            }

            while (_vocalTriggerIndex < _vocalMaps.Count && _vocalMaps[_vocalTriggerIndex].Time < time)
            {
                _vocalTriggerIndex++;
            }

            // Roll back trigger indexes by 1 so states get set correctly next frame
            _guitarTriggerIndex = Math.Max(0, _guitarTriggerIndex - 1);
            _bassTriggerIndex = Math.Max(0, _bassTriggerIndex - 1);
            _drumTriggerIndex = Math.Max(0, _drumTriggerIndex - 1);
            _keysTriggerIndex = Math.Max(0, _keysTriggerIndex - 1);
            _proKeysTriggerIndex = Math.Max(0, _proKeysTriggerIndex - 1);
            _vocalTriggerIndex = Math.Max(0, _vocalTriggerIndex - 1);

            _tempoIndex = 0;

            while (_tempoIndex < _tempoList.Count && _tempoList[_tempoIndex].Time > time)
            {
                _tempoIndex++;
            }

            _previousTempoIndex = Math.Max(0, _tempoIndex - 1);

            // Let characters (and their IK drivers) clear any in-flight state
            foreach (var character in _characters.Values)
            {
                character.OnTimeReset();
            }
        }

        // TODO: Fix it so the lookahead for moving to the playing animation doesn't also cause us to switch
        // into the idle animation early

        private void ProcessGuitar(VenueCharacter character)
        {
            while (_guitarMaps.Count > 0 && _guitarTriggerIndex < _guitarMaps.Count &&
                _guitarMaps[_guitarTriggerIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                var mapEvent = _guitarMaps[_guitarTriggerIndex];
                _guitarTriggerIndex++;

                character.OnAnimationEvent(mapEvent);
            }

            // Process animation events separately so they still fire during sparse passages
            while (_guitarAnimationEvents.Count > 0 && _guitarAnimationIndex < _guitarAnimationEvents.Count &&
                _guitarAnimationEvents[_guitarAnimationIndex].Time - 0.1f <= GameManager.SongTime)
            {
                var animEvent = _guitarAnimationEvents[_guitarAnimationIndex];
                _guitarAnimationIndex++;

                character.OnAnimationEvent(animEvent.Type);
            }

            while (_guitarNotes.Count > 0 && _guitarNoteIndex < _guitarNotes.Count && _guitarNotes[_guitarNoteIndex].Time - character.TimeToFirstHit <= GameManager.SongTime + character.TimeToFirstHit)
            {
                if (_guitarNoteIndex >= _guitarNotes.Count)
                {
                    break;
                }

                var note = _guitarNotes[_guitarNoteIndex];
                _guitarNoteIndex++;

                // The note that starts the animation still needs its chart event, so no early exit here
                if (!character.IsAnimating())
                {
                    character.StartAnimation(CurrentSecondsPerBeat);
                }

                // If next note is more than secondsPerBeat away, stop animating
                if (note.NextNote == null || note.NextNote.Time - character.TimeToFirstHit > GameManager.SongTime + (CurrentSecondsPerBeat * 2))
                {
                    // TODO: This actually needs to happen character.TimeToFirstHit after this point
                    character.StopAnimation();
                }

                character.OnChartEvent(note);
            }
        }

        private void ProcessBass(VenueCharacter character)
        {
            while (_bassMaps.Count > 0 && _bassTriggerIndex < _bassMaps.Count &&
                _bassMaps[_bassTriggerIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                var mapEvent = _bassMaps[_bassTriggerIndex];
                _bassTriggerIndex++;

                character.OnAnimationEvent(mapEvent);
            }

            while (_bassAnimationEvents.Count > 0 && _bassAnimationIndex < _bassAnimationEvents.Count &&
                _bassAnimationEvents[_bassAnimationIndex].Time - 0.1f <= GameManager.SongTime) // The -0.1f is on the assumption that the action is supposed to complete at the note on time
            {
                var animEvent = _bassAnimationEvents[_bassAnimationIndex];
                _bassAnimationIndex++;

                character.OnAnimationEvent(animEvent.Type);
            }

            while (_bassNotes.Count > 0 && _bassNoteIndex < _bassNotes.Count && _bassNotes[_bassNoteIndex].Time - character.TimeToFirstHit <= GameManager.SongTime + character.TimeToFirstHit)
            {
                if (_bassNoteIndex >= _bassNotes.Count)
                {
                    break;
                }

                var note = _bassNotes[_bassNoteIndex];
                _bassNoteIndex++;

                // The note that starts the animation still needs its chart event, so no early exit here
                if (!character.IsAnimating())
                {
                    character.StartAnimation(CurrentSecondsPerBeat);
                }

                // If next note is more than secondsPerBeat away, stop animating
                if (note.NextNote == null || note.NextNote.Time - character.TimeToFirstHit > GameManager.SongTime + CurrentSecondsPerBeat * 2)
                {
                    character.StopAnimation();
                }

                // Notify the character
                character.OnChartEvent(note);
            }
        }

        private void ProcessVocals(VenueCharacter character)
        {
            while (_vocalMaps.Count > 0 && _vocalTriggerIndex < _vocalMaps.Count &&
                _vocalMaps[_vocalTriggerIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                var mapEvent = _vocalMaps[_vocalTriggerIndex];
                _vocalTriggerIndex++;

                character.OnAnimationEvent(mapEvent);
            }

            while (_vocalEvents.Count > 0 && _vocalEventIndex < _vocalEvents.Count &&
                _vocalEvents[_vocalEventIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                if (_vocalEventIndex >= _vocalEvents.Count)
                {
                    break;
                }

                var note = _vocalEvents[_vocalEventIndex];
                _vocalEventIndex++;

                character.OnChartEvent(note);
            }
        }

        private void ProcessDrums(VenueCharacter character)
        {
            // Deal with the fact that we have to close the hat when the open hat note ends
            if (_hatTimer > 0)
            {
                _hatTimer -= Time.deltaTime;
                if (_hatTimer <= 0)
                {
                    _hatTimer = 0;
                    character.OnDrumAnimation(AnimationEvent.AnimationType.CloseHiHat);
                }
            }

            while (_drumMaps.Count > 0 && _drumTriggerIndex < _drumMaps.Count &&
                _drumMaps[_drumTriggerIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                var mapEvent = _drumMaps[_drumTriggerIndex];
                _drumTriggerIndex++;

                character.OnAnimationEvent(mapEvent);
            }

            while (_drumNotes.Count > 0 && _drumNoteIndex < _drumNotes.Count &&
                _drumNotes[_drumNoteIndex].Time - character.TimeToFirstHit <= GameManager.SongTime)
            {
                if (_drumNoteIndex >= _drumNotes.Count)
                {
                    break;
                }
                var note = _drumNotes[_drumNoteIndex];
                _drumNoteIndex++;

                if (!character.IsAnimating())
                {
                    character.StartAnimation(CurrentSecondsPerBeat);
                    break;
                }

                // If next note is more than secondsPerBeat away, stop animating
                if (note.NextNote == null || note.NextNote.Time > GameManager.SongTime + CurrentSecondsPerBeat * 2)
                {
                    character.StopAnimation();
                }
            }

            // Process animation events separately so they don't get skipped when StartAnimation exits early
            var hasAnimationEvents = _drumAnimationIndex < _drumAnimationEvents.Count;
            while (hasAnimationEvents)
            {
                var animEvent = _drumAnimationEvents[_drumAnimationIndex];
                var animationIsReady = animEvent.Time - character.TimeToFirstHit <= GameManager.SongTime;
                if (!animationIsReady)
                {
                    break;
                }

                _drumAnimationIndex++;

                character.OnDrumAnimation(animEvent);

                if (animEvent.Type == AnimationEvent.AnimationType.OpenHiHat)
                {
                    _hatTimer = animEvent.TimeLength;
                }

                hasAnimationEvents = _drumAnimationIndex < _drumAnimationEvents.Count;
            }
        }

        /// <summary>
        /// Tries to get a guitar/bass track with expert difficulty, falling back from 5-fret to 6-fret if the
        /// 5-fret track is empty. Returns the track and its Expert difficulty.
        /// </summary>
        private static InstrumentTrack<GuitarNote> TryGetFretTrack(
            SongChart chart,
            Instrument fiveFretInstrument,
            Instrument sixFretInstrument,
            out InstrumentDifficulty<GuitarNote> difficulty)
        {
            // Try 5-fret first
            if (chart.TryGetFiveFretDifficulty(fiveFretInstrument, Difficulty.Expert, out var fiveFretDiff)
                && fiveFretDiff.Notes.Count > 0)
            {
                difficulty = fiveFretDiff;
                return chart.GetFiveFretTrack(fiveFretInstrument);
            }

            // Fallback to 6-fret
            if (chart.TryGetSixFretDifficulty(sixFretInstrument, Difficulty.Expert, out var sixFretDiff)
                && sixFretDiff.Notes.Count > 0)
            {
                difficulty = sixFretDiff;
                return chart.GetSixFretTrack(sixFretInstrument);
            }

            // No data at all — return the 5-fret track and whatever difficulty exists (possibly empty)
            difficulty = chart.TryGetFiveFretDifficulty(fiveFretInstrument, Difficulty.Expert, out var fallbackDiff)
                ? fallbackDiff
                : new InstrumentDifficulty<GuitarNote>(fiveFretInstrument, Difficulty.Expert);
            return chart.GetFiveFretTrack(fiveFretInstrument);
        }

        private void GenerateDrumsAnimations()
        {
            YargLogger.LogDebug("Auto-generating missing drum animations");
            _drumAnimationEvents.Clear();
            var animationEvents = _drumCharacterHelper.GetDrumAnimations(_drumNotes);
            _drumAnimationEvents.AddRange(animationEvents);
        }

        private static List<AnimationTrigger> GenerateMap<T>(List<T> notes) where T : Note<T>
        {
            var events = new List<ChartEvent>();
            events.AddRange(notes);

            return GenerateMap(events);
        }

        private static List<AnimationTrigger> GenerateMap(List<VocalsPhrase> phrases)
        {
            var events = new List<ChartEvent>();
            events.AddRange(phrases);

            return GenerateMap(events);
        }

        private static List<AnimationTrigger> GenerateMap(List<LyricsPhrase> phrases)
        {
            var events = new List<ChartEvent>();
            events.AddRange(phrases);

            return GenerateMap(events);
        }

        private static List<AnimationTrigger> GenerateMap(List<ChartEvent> events)
        {
            var triggers = new List<AnimationTrigger>();

            // Scan through the events and create animation triggers. Character should enter Play state half a second
            // before the phrase begins and enter idle one second after the phrase ends if there is no phrase before
            // that time.

            // Start in idle state
            double endTime = 0;
            bool idle = true;
            triggers.Add(new AnimationTrigger(TriggerType.AnimationState, CharacterStateType.Idle, default, default, 0));

            foreach (var chartEvent in events)
            {
                if (idle)
                {
                    triggers.Add(new AnimationTrigger(TriggerType.AnimationState, CharacterStateType.Play, default,
                        default, chartEvent.Time - 0.5f));
                    endTime = chartEvent.TimeEnd;
                    idle = false;
                    continue;
                }

                // We need an idle period here unless the idle would be less than half a second
                if (chartEvent.Time - 0.5 > endTime + 1)
                {
                    triggers.Add(new AnimationTrigger(TriggerType.AnimationState, CharacterStateType.Idle, default,
                        default, endTime + 1));
                    // Now start playing for the new phrase
                    triggers.Add(new AnimationTrigger(TriggerType.AnimationState, CharacterStateType.Play, default,
                        default, chartEvent.Time - 0.5f));
                }

                endTime = chartEvent.TimeEnd;
            }

            // Add the last idle state
            triggers.Add(new AnimationTrigger(TriggerType.AnimationState, CharacterStateType.Idle, default, default, endTime));

            return triggers;
        }

        // Translate chart events into animation triggers
        private static List<AnimationTrigger> ProcessAnimationEvents<T>(InstrumentTrack<T> track) where T : Note<T>
        {
            var handMaps = track.Animations.HandMaps;
            var strumMaps = track.Animations.StrumMaps;
            var states = track.Animations.CharacterStates;

            return ProcessAnimationEvents(handMaps, strumMaps, states);
        }

        // Vocals has to be different, of course
        private static List<AnimationTrigger> ProcessAnimationEvents(VocalsTrack track)
        {
            // Yes, only states is actually valid here, but we may as well use the existing empty lists rather than
            // making new ones
            var handMaps = track.Animations.HandMaps;
            var strumMaps = track.Animations.StrumMaps;
            var states = track.Animations.CharacterStates;

            return ProcessAnimationEvents(handMaps, strumMaps, states);
        }

        private static List<AnimationTrigger> ProcessAnimationEvents(List<HandMap> handMaps, List<StrumMap> strumMaps,
            List<CharacterState> states)
        {
            var triggers = new List<AnimationTrigger>();

            // Deal with the hand maps
            foreach (var handMap in handMaps)
            {
                triggers.Add(new AnimationTrigger(TriggerType.HandMap, default, handMap.Type, default, handMap.Time));
            }

            foreach (var strumMap in strumMaps)
            {
                triggers.Add(new AnimationTrigger(TriggerType.StrumMap, default, default, strumMap.Type, strumMap.Time));
            }

            foreach (var state in states)
            {
                triggers.Add(new AnimationTrigger(TriggerType.AnimationState, state.Type, default, default, state.Time));
            }

            // Make sure they are in the correct time order since we just jammed together a bunch of different lists
            triggers.Sort((a, b) => a.Time.CompareTo(b.Time));

            return triggers;
        }

        public enum TriggerType
        {
            AnimationState,
            HandMap,
            StrumMap
        }

        public struct AnimationTrigger
        {
            public TriggerType Type;
            public CharacterStateType State;
            public HandMapType HandMap;
            public StrumMapType StrumMap;
            public double Time;

            public AnimationTrigger(TriggerType type, CharacterStateType state, HandMapType handMap, StrumMapType strumMap, double time)
            {
                Type = type;
                State = state;
                HandMap = handMap;
                StrumMap = strumMap;
                Time = time;
            }
        }
    }
}
