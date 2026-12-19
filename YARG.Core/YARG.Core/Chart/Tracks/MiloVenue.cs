using System;
using System.Collections.Generic;
using YARG.Core.Chart.Events;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Core.Song;
using MiloAnimationEvent = YARG.Core.IO.MiloAnimation.MiloAnimationEvent;
using MiloAnimationType = YARG.Core.IO.MiloAnimation.MiloAnimationType;
using LipsyncType = YARG.Core.Chart.LipsyncEvent.LipsyncType;
using Visemes = YARG.Core.IO.MiloLipsync.Visemes;

namespace YARG.Core.Chart
{
    /// <summary>
    /// Turns MiloAnimation data into a form more usable elsewhere in YARG
    /// </summary>
    public class MiloVenue
    {
        public List<CharacterState> CharacterStates { get; } = new();
        public List<CameraCutEvent> CameraCuts { get; } = new();
        public List<CrowdEvent> CrowdEvents { get; } = new();
        public List<PostProcessingEvent> PostProcessingEvents { get; } = new();
        public List<LightingEvent> LightingEvents { get; } = new();
        public List<StageEffectEvent> StageEvents { get; } = new();
        public List<PerformerEvent> PerformerEvents { get; } = new();
        public List<LipsyncEvent>?[] LipsyncEventsByPart { get; } = new List<LipsyncEvent>?[MiloLipsync.LIPSYNC_PART_COUNT];
        public Performer[] SingerPreference { get; private set; } = Array.Empty<Performer>(); // Set later if nothing from the milo, so it can be empty here.
        public MiloAnimation.MiloAnimationGenre AnimationGenre { get; private set; } = MiloAnimation.MiloAnimationGenre.None;

        private List<MiloAnimationEvent> _rawEvents = new();

        private readonly SongChart _chart;
        private readonly SongEntry _song;

        private int                          _rawEventIndex;
        private List<MiloLipsync.VisemeData>?[] _lipsyncData = new List<MiloLipsync.VisemeData>?[MiloLipsync.LIPSYNC_PART_COUNT];

        public MiloVenue(SongChart chart, SongEntry song)
        {
            _chart     = chart;
            _song      = song;
        }

        public void Load()
        {
            var miloData = _song.LoadMiloData();

            if (miloData is { Length: > 0 })
            {
                using (var miloReader = new MiloAnimation(miloData))
                {
                    _rawEvents = miloReader.GetMiloAnimation();
                    AnimationGenre = miloReader.GetAnimationGenre();
                }

                using(var lipsyncReader = new MiloLipsync(miloData))
                {
                    _lipsyncData = lipsyncReader.GetLipsyncData();
                    SingerPreference = lipsyncReader.GetSingerPreferenceFromMilo();
                }
            }
            else
            {
                // We couldn't load the milo data, so we'll just return
                // We don't know if miloData didn't load or if it's just zero length
                miloData?.Dispose();
                return;
            }

            miloData.Dispose();


            for (; _rawEventIndex < _rawEvents.Count; _rawEventIndex++)
            {
                // Dispatch to processing function based on type, we will regain control when all of that type are done
                var rawEvent = _rawEvents[_rawEventIndex];
                switch (rawEvent.Type)
                {
                    case MiloAnimationType.Lights:
                    case MiloAnimationType.Keyframe:
                        HandleLighting();
                        break;
                    case MiloAnimationType.ShotBassGuitar:
                        HandleCameraCuts();
                        break;
                    case MiloAnimationType.PostProcessing:
                        HandlePostProcessing();
                        break;
                    case MiloAnimationType.Fog:
                        HandleFog();
                        break;
                    case MiloAnimationType.Part2Sing:
                    case MiloAnimationType.Part3Sing:
                    case MiloAnimationType.Part4Sing:
                    case MiloAnimationType.SpotBass:
                    case MiloAnimationType.SpotGuitar:
                    case MiloAnimationType.SpotDrums:
                    case MiloAnimationType.SpotVocal:
                    case MiloAnimationType.SpotKeyboard:
                        HandlePerformer();
                        break;
                    case MiloAnimationType.WorldEvent:
                        HandleStage();
                        break;
                    default:
                        _rawEventIndex++;
                        continue;
                }
            }

            HandleSingalongsFromLipsync();

            // Sort all the lists
            CameraCuts.Sort((a, b) => a.Time.CompareTo(b.Time));
            CrowdEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            PostProcessingEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            LightingEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            StageEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            PerformerEvents.Sort((a, b) => a.Time.CompareTo(b.Time));

            // Deal with lipsync now
            HandleLipsync();
            foreach (var harmonyLipsync in LipsyncEventsByPart)
            {
                harmonyLipsync?.Sort((a, b) => a.Time.CompareTo(b.Time));
            }
        }

        private void HandleStage()
        {
            while (_rawEventIndex < _rawEvents.Count && _rawEvents[_rawEventIndex].Type == MiloAnimationType.WorldEvent)
            {
                if (_rawEvents[_rawEventIndex].Name == "bonusfx")
                {
                    StageEvents.Add(new StageEffectEvent(StageEffect.BonusFx, VenueEventFlags.None,
                        _rawEvents[_rawEventIndex].Time, _chart.SyncTrack.TimeToTick(_rawEvents[_rawEventIndex].Time)));
                }

                _rawEventIndex++;
            }
        }

        private void HandleFog()
        {
            while (_rawEventIndex < _rawEvents.Count && _rawEvents[_rawEventIndex].Type == MiloAnimationType.Fog)
            {
                if (_rawEvents[_rawEventIndex].Name == "on")
                {
                    StageEvents.Add(new StageEffectEvent(StageEffect.FogOn, VenueEventFlags.None,
                        _rawEvents[_rawEventIndex].Time, _chart.SyncTrack.TimeToTick(_rawEvents[_rawEventIndex].Time)));
                }
                else if (_rawEvents[_rawEventIndex].Name == "off")
                {
                    StageEvents.Add(new StageEffectEvent(StageEffect.FogOff, VenueEventFlags.None,
                        _rawEvents[_rawEventIndex].Time, _chart.SyncTrack.TimeToTick(_rawEvents[_rawEventIndex].Time)));
                }

                _rawEventIndex++;
            }
        }

        private void HandlePostProcessing()
        {
            while (_rawEventIndex < _rawEvents.Count &&
                _rawEvents[_rawEventIndex].Type == MiloAnimationType.PostProcessing)
            {
                var rawEvent = _rawEvents[_rawEventIndex];
                // Try to get the corresponding PP type from VenueLookup.PostProcessingLookup
                if (VenueLookup.VENUE_TEXT_CONVERSION_LOOKUP.TryGetValue(rawEvent.Name, out var ppLookup))
                {
                    if (!VenueLookup.PostProcessLookup.TryGetValue(ppLookup.text, out var ppType))
                    {
                        continue;
                    }

                    PostProcessingEvents.Add(new PostProcessingEvent(ppType, rawEvent.Time,
                        _chart.SyncTrack.TimeToTick(rawEvent.Time)));
                }

                _rawEventIndex++;
            }
        }

        private void HandleCameraCuts()
        {
            while (_rawEventIndex < _rawEvents.Count &&
                _rawEvents[_rawEventIndex].Type == MiloAnimationType.ShotBassGuitar)
            {
                var rawEvent = _rawEvents[_rawEventIndex];
                var name = rawEvent.Name;
                if (rawEvent.Name.StartsWith("coop_"))
                {
                    name = rawEvent.Name[5..];
                }
                if (VenueLookup.CameraCutSubjectLookup.TryGetValue(name, out var cameraCutSubject))
                {
                    uint tick = _chart.SyncTrack.TimeToTick(rawEvent.Time);
                    double length = 0;
                    uint tickLength = 0;
                    var priority = rawEvent.Name.StartsWith("directed") ? CameraCutEvent.CameraCutPriority.Directed : CameraCutEvent.CameraCutPriority.Normal;

                    // If there is another event after this one, it dictates our length
                    if (_rawEventIndex + 1 < _rawEvents.Count &&
                        _rawEvents[_rawEventIndex + 1].Type == MiloAnimationType.ShotBassGuitar)
                    {
                        var nextTime = _rawEvents[_rawEventIndex + 1].Time - double.Epsilon;
                        length = nextTime - rawEvent.Time;
                        tickLength = _chart.SyncTrack.TimeToTick(nextTime) - tick - 1;
                    }

                    CameraCuts.Add(new CameraCutEvent(priority, CameraCutEvent.CameraCutConstraint.None,
                        cameraCutSubject, rawEvent.Time, length, tick, tickLength));
                }

                _rawEventIndex++;
            }
        }

        private void HandleLighting()
        {
            while (_rawEventIndex < _rawEvents.Count &&
                _rawEvents[_rawEventIndex].Type is MiloAnimationType.Keyframe or MiloAnimationType.Lights)
            {
                var rawEvent = _rawEvents[_rawEventIndex];
                // Internal names for some lighting cues are different from what is in the file
                var name = rawEvent.Name;
                if (VenueLookup.VENUE_LIGHTING_CONVERSION_LOOKUP.TryGetValue(name, out var lightingLookup))
                {
                    name = lightingLookup;
                }

                if (VenueLookup.LightingLookup.TryGetValue(name, out var lighting))
                {
                    LightingEvents.Add(new LightingEvent(lighting, rawEvent.Time, _chart.SyncTrack.TimeToTick(rawEvent.Time)));
                }

                _rawEventIndex++;
            }
        }

        private void HandlePerformer()
        {
            // There has got to be a better way to do this...it works because these parts all happen to be consecutive
            while (_rawEventIndex < _rawEvents.Count && _rawEvents[_rawEventIndex].Type is MiloAnimationType.Part2Sing
                or MiloAnimationType.Part3Sing or MiloAnimationType.Part4Sing or MiloAnimationType.SpotGuitar
                or MiloAnimationType.SpotBass or MiloAnimationType.SpotDrums or MiloAnimationType.SpotVocal
                or MiloAnimationType.SpotKeyboard)
            {
                // Given the file format, we should never be the last event, but we'll check. If we do happen to be
                // the last event, we'll skip since it logically has to be an off which we already saw and even if
                // it isn't, we don't want to set a hanging on.
                if (_rawEventIndex + 1 >= _rawEvents.Count)
                {
                    _rawEventIndex++;
                    break;
                }

                var rawEvent = _rawEvents[_rawEventIndex];
                var nextEvent = _rawEvents[_rawEventIndex + 1];

                // If the event is on, check that the next is off and if so calculate the length and add to the list
                if ((rawEvent.Name == "on" && nextEvent.Type == rawEvent.Type && nextEvent.Name == "off") ||
                    (rawEvent.Name == "singalong_on" && nextEvent.Type == rawEvent.Type && nextEvent.Name == "singalong_off"))
                {
                    var time = rawEvent.Time;
                    var tick = _chart.SyncTrack.TimeToTick(time);
                    var length = nextEvent.Time - time;
                    var tickLength = _chart.SyncTrack.TimeToTick(nextEvent.Time) - tick - 1;

                    PerformerEvents.Add(new PerformerEvent(PerformerEventLookup[rawEvent.Type],
                        PerformerLookup[rawEvent.Type], time, length, tick, tickLength));
                }

                _rawEventIndex++;
            }

            // Now we need to sort the list and coalesce any that fall on the same tick
            PerformerEvents.Sort((a, b) => a.Tick.CompareTo(b.Tick));

            // Reverse search since we will likely be removing elements
            for (var i = PerformerEvents.Count - 1; i > 0; i--)
            {
                var a = PerformerEvents[i];
                var b = PerformerEvents[i - 1];

                if (a.Tick == b.Tick && a.Type == b.Type)
                {
                    // Create a combined event, replace i - 1, and remove i
                    var performers = a.Performers | b.Performers;
                    PerformerEvents[i - 1] = new PerformerEvent(b.Type, performers, b.Time, a.TimeLength, b.Tick, a.TickLength);
                    PerformerEvents.RemoveAt(i);
                }
            }
        }

        private void HandleLipsync()
        {
            for (int i = 0; i < _lipsyncData.Length; i++)
            {
                var lipsyncData = _lipsyncData[i];
                if (lipsyncData is null)
                {
                    continue;
                }
                var events = new List<LipsyncEvent>();
                foreach (var viseme in lipsyncData)
                {
                    // Scale 0-255 int to 0.0-1.0 float
                    var value = viseme.Value / 255.0f;
                    var time = viseme.StartTime;

                    if (VisemeLookup.TryGetValue(viseme.Viseme, out var lipsyncType))
                    {
                        events.Add(new LipsyncEvent(lipsyncType, value, time,
                            _chart.SyncTrack.TimeToTick(time)));
                    }
                }
                LipsyncEventsByPart[i] = events;
            }
        }

        private void HandleSingalongsFromLipsync()
        {
            var singalongEvents = new List<PerformerEvent>();
            Dictionary<Visemes, double?> visemeGroupStartTime = new()
            {
                { Visemes.bass_singalong, null },
                { Visemes.drum_singalong, null },
                { Visemes.guitar_singalong, null },
                { Visemes.singalong, null }
            };
            foreach (var partData in _lipsyncData)
            {
                if (partData is null)
                {
                    continue;
                }

                foreach (var frame in partData)
                {
                    if (frame.Viseme is not (Visemes.bass_singalong or Visemes.drum_singalong
                        or Visemes.guitar_singalong or Visemes.singalong))
                    {
                        continue;
                    }

                    if (frame.Value > 0 && !visemeGroupStartTime[frame.Viseme].HasValue)
                    {
                        visemeGroupStartTime[frame.Viseme] = frame.StartTime;
                    }
                    else if (frame.Value == 0)
                    {
                        // Group has ended, add a singalong event if we have a start time
                        if (visemeGroupStartTime.TryGetValue(frame.Viseme, out var startTime) && startTime.HasValue)
                        {
                            // ReSharper disable once SwitchExpressionHandlesSomeKnownEnumValuesWithExceptionInDefault
                            var performers = frame.Viseme switch
                            {
                                Visemes.bass_singalong   => Performer.Bass,
                                Visemes.drum_singalong   => Performer.Drums,
                                Visemes.guitar_singalong => Performer.Guitar,
                                // Keys excluded since in RB it replaces one of these instruments, and vocals does not do singalongs.
                                Visemes.singalong        => Performer.Bass | Performer.Drums | Performer.Guitar,
                                _                        => throw new Exception("Unreachable.")
                            };
                            var startTick = _chart.SyncTrack.TimeToTick(startTime.Value);
                            var tickLength = _chart.SyncTrack.TimeToTick(frame.StartTime - startTime.Value);
                            if (singalongEvents.Count > 0 && singalongEvents[^1].Tick == startTick && singalongEvents[^1].TickLength == tickLength)
                            {
                                // Merge with previous event
                                var lastEvent = singalongEvents[^1];
                                singalongEvents[^1] = new PerformerEvent(PerformerEventType.Singalong,
                                    lastEvent.Performers | performers, lastEvent.Time, lastEvent.TimeLength,
                                    lastEvent.Tick, lastEvent.TickLength);
                            }
                            else
                            {
                                singalongEvents.Add(new PerformerEvent(PerformerEventType.Singalong, performers,
                                    startTime.Value, frame.StartTime - startTime.Value,
                                    _chart.SyncTrack.TimeToTick(startTime.Value),
                                    _chart.SyncTrack.TimeToTick(frame.StartTime - startTime.Value)));
                            }
                        }
                        visemeGroupStartTime[frame.Viseme] = null;
                    }
                }
            }
            singalongEvents.Sort((a, b) => a.Tick.CompareTo(b.Tick));
            // Merge same-tick events
            for (var i = singalongEvents.Count - 1; i > 0; i--)
            {
                var a = singalongEvents[i];
                var b = singalongEvents[i - 1];
                if (a.Tick == b.Tick && a.TickLength == b.TickLength)
                {
                    singalongEvents[i - 1] = new PerformerEvent(PerformerEventType.Singalong, a.Performers | b.Performers,
                        b.Time, b.TimeLength, b.Tick, b.TickLength);
                    singalongEvents.RemoveAt(i);
                }
            }

            PerformerEvents.AddRange(singalongEvents);
        }

        private static readonly Dictionary<MiloAnimationType, Performer> PerformerLookup = new()
        {
            { MiloAnimationType.Part2Sing, Performer.Guitar },
            { MiloAnimationType.Part3Sing, Performer.Bass },
            { MiloAnimationType.Part4Sing, Performer.Drums },
            { MiloAnimationType.SpotGuitar, Performer.Guitar },
            { MiloAnimationType.SpotBass, Performer.Bass },
            { MiloAnimationType.SpotDrums, Performer.Drums },
            { MiloAnimationType.SpotVocal, Performer.Vocals },
            { MiloAnimationType.SpotKeyboard, Performer.Keyboard }
        };

        private static readonly Dictionary<MiloAnimationType, PerformerEventType> PerformerEventLookup = new()
        {
            { MiloAnimationType.Part2Sing, PerformerEventType.Singalong },
            { MiloAnimationType.Part3Sing, PerformerEventType.Singalong },
            { MiloAnimationType.Part4Sing, PerformerEventType.Singalong },
            { MiloAnimationType.SpotGuitar, PerformerEventType.Spotlight },
            { MiloAnimationType.SpotBass, PerformerEventType.Spotlight },
            { MiloAnimationType.SpotDrums, PerformerEventType.Spotlight },
            { MiloAnimationType.SpotVocal, PerformerEventType.Spotlight },
            { MiloAnimationType.SpotKeyboard, PerformerEventType.Spotlight }
        };

        public static readonly Dictionary<Visemes, LipsyncType> VisemeLookup = new()
        {
                // Actual visemes
                { Visemes.Bump_hi, LipsyncType.Bump_hi },
                { Visemes.Bump_lo, LipsyncType.Bump_lo },
                { Visemes.Cage_hi, LipsyncType.Cage_hi },
                { Visemes.Cage_lo, LipsyncType.Cage_lo },
                { Visemes.Church_hi, LipsyncType.Church_hi },
                { Visemes.Church_lo, LipsyncType.Church_lo },
                { Visemes.Earth_hi, LipsyncType.Earth_hi },
                { Visemes.Earth_lo, LipsyncType.Earth_lo },
                { Visemes.Eat_hi, LipsyncType.Eat_hi },
                { Visemes.Eat_lo, LipsyncType.Eat_lo },
                { Visemes.Fave_hi, LipsyncType.Fave_hi },
                { Visemes.Fave_lo, LipsyncType.Fave_lo },
                { Visemes.If_hi, LipsyncType.If_hi },
                { Visemes.If_lo, LipsyncType.If_lo },
                { Visemes.Neutral_hi, LipsyncType.Neutral_hi },
                { Visemes.Neutral_lo, LipsyncType.Neutral_lo },
                { Visemes.New_hi, LipsyncType.New_hi },
                { Visemes.New_lo, LipsyncType.New_lo },
                { Visemes.Oat_hi, LipsyncType.Oat_hi },
                { Visemes.Oat_lo, LipsyncType.Oat_lo },
                { Visemes.Ox_hi, LipsyncType.Ox_hi },
                { Visemes.Ox_lo, LipsyncType.Ox_lo },
                { Visemes.Roar_hi, LipsyncType.Roar_hi },
                { Visemes.Roar_lo, LipsyncType.Roar_lo },
                { Visemes.Size_hi, LipsyncType.Size_hi },
                { Visemes.Size_lo, LipsyncType.Size_lo },
                { Visemes.Though_hi, LipsyncType.Though_hi },
                { Visemes.Though_lo, LipsyncType.Though_lo },
                { Visemes.Told_hi, LipsyncType.Told_hi },
                { Visemes.Told_lo, LipsyncType.Told_lo },
                { Visemes.Wet_hi, LipsyncType.Wet_hi },
                { Visemes.Wet_lo, LipsyncType.Wet_lo },

                // Other facial animation stuff
                { Visemes.Blink, LipsyncType.Blink },
                { Visemes.Brow_aggressive, LipsyncType.Brow_aggressive },
                { Visemes.Brow_down, LipsyncType.Brow_down },
                { Visemes.Brow_dramatic, LipsyncType.Brow_dramatic },
                { Visemes.Brow_openmouthed, LipsyncType.Brow_openmouthed },
                { Visemes.Brow_pouty, LipsyncType.Brow_pouty },
                { Visemes.Brow_up, LipsyncType.Brow_up },
                { Visemes.Squint, LipsyncType.Squint },
                { Visemes.Wide_eyed, LipsyncType.Wide_eyed },

                { Visemes.exp_spazz_tongueout_side_01, LipsyncType.exp_spazz_tongueout_side_01 },
                { Visemes.exp_spazz_tongueout_front_01, LipsyncType.exp_spazz_tongueout_front_01 },
                { Visemes.exp_spazz_snear_mellow_01, LipsyncType.exp_spazz_snear_mellow_01 },
                { Visemes.exp_spazz_snear_intense_01, LipsyncType.exp_spazz_snear_intense_01 },
                { Visemes.exp_spazz_eyesclosed_01, LipsyncType.exp_spazz_eyesclosed_01 },
                { Visemes.exp_rocker_teethgrit_pained_01, LipsyncType.exp_rocker_teethgrit_pained_01 },
                { Visemes.exp_rocker_teethgrit_happy_01, LipsyncType.exp_rocker_teethgrit_happy_01 },
                { Visemes.exp_rocker_soloface_01, LipsyncType.exp_rocker_soloface_01 },
                { Visemes.exp_rocker_smile_mellow_01, LipsyncType.exp_rocker_smile_mellow_01 },
                { Visemes.exp_rocker_smile_intense_01, LipsyncType.exp_rocker_smile_intense_01 },
                { Visemes.exp_rocker_slackjawed_01, LipsyncType.exp_rocker_slackjawed_01 },
                { Visemes.exp_rocker_shout_quick_01, LipsyncType.exp_rocker_shout_quick_01 },
                { Visemes.exp_rocker_shout_eyesopen_01, LipsyncType.exp_rocker_shout_eyesopen_01 },
                { Visemes.exp_rocker_shout_eyesclosed_01, LipsyncType.exp_rocker_shout_eyesclosed_01 },
                { Visemes.exp_rocker_bassface_cool_01, LipsyncType.exp_rocker_bassface_cool_01 },
                { Visemes.exp_rocker_bassface_aggressive_01, LipsyncType.exp_rocker_bassface_aggressive_01 },
                { Visemes.exp_dramatic_pouty_01, LipsyncType.exp_dramatic_pouty_01 },
                { Visemes.exp_dramatic_mouthopen_01, LipsyncType.exp_dramatic_mouthopen_01 },
                { Visemes.exp_dramatic_happy_eyesopen_01, LipsyncType.exp_dramatic_happy_eyesopen_01 },
                { Visemes.exp_dramatic_happy_eyesclosed_01, LipsyncType.exp_dramatic_happy_eyesclosed_01 },
                { Visemes.exp_banger_teethgrit_01, LipsyncType.exp_banger_teethgrit_01 },
                { Visemes.exp_banger_slackjawed_01, LipsyncType.exp_banger_slackjawed_01 },
                { Visemes.exp_banger_roar_01, LipsyncType.exp_banger_roar_01 },
                { Visemes.exp_banger_oohface_01, LipsyncType.exp_banger_oohface_01 },

        };
    }
}