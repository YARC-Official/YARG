using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Gameplay;

namespace YARG.Venue.Stage
{
    public class StageManager : GameplayBehaviour
    {
        [SerializeField]
        private GameObject _venue;

        private StageElement[] _stageElements;
        private bool           _hasStageEvents;

        private List<StageEffectEvent> _stageEvents;
        private int                    _stageEventIndex = 0;

        private List<StageElement> _pyroElements = new();
        private List<StageElement> _fogElements = new();

        protected override void OnChartLoaded(SongChart chart)
        {
            if (_venue == null)
            {
                return;
            }

            _stageElements = _venue.GetComponentsInChildren<StageElement>();

            if (_stageElements.Length == 0)
            {
                return;
            }

            foreach (var stageElement in _stageElements)
            {
                if (stageElement.ElementType == StageElementType.Pyro)
                {
                    _pyroElements.Add(stageElement);
                }
                else if (stageElement.ElementType == StageElementType.Fog)
                {
                    _fogElements.Add(stageElement);
                }
            }

            _stageEvents = chart.VenueTrack.Stage;
            if (_stageEvents.Count > 0)
            {
                _hasStageEvents = true;
                GameManager.SongTimeSet += ResetTime;
            }
        }

        protected override void GameplayDestroy()
        {
            GameManager.SongTimeSet -= ResetTime;
        }

        private void ResetTime(double time)
        {
            _stageEventIndex = FindFirstEventAt(time);

            if (IsFogOnBefore(time))
            {
                StartFog();
            }
            else
            {
                StopFog();
            }
        }

        private int FindFirstEventAt(double time)
        {
            int firstIndex = _stageEvents.FindIndex(stageEvent => stageEvent.Time >= time);
            bool isPastEveryEvent = firstIndex == -1;
            return isPastEveryEvent ? _stageEvents.Count : firstIndex;
        }

        private bool IsFogOnBefore(double time)
        {
            var lastFogEvent = _stageEvents.FindLast(stageEvent =>
                stageEvent.Time < time && stageEvent.Effect is StageEffect.FogOn or StageEffect.FogOff);
            return lastFogEvent?.Effect == StageEffect.FogOn;
        }

        private void Update()
        {
            if (!_hasStageEvents)
            {
                return;
            }

            // Check for stage events and dispatch them as required
            while (_stageEventIndex < _stageEvents.Count &&
                _stageEvents[_stageEventIndex].Time <= GameManager.VisualTime)
            {
                var stageEvent = _stageEvents[_stageEventIndex];
                _stageEventIndex++;

                // TODO: Handle optional once the fail meter exists
                switch (stageEvent.Effect)
                {
                    case StageEffect.BonusFx:
                        TriggerBonusFx(stageEvent);
                        break;
                    case StageEffect.FogOn:
                        StartFog();
                        break;
                    case StageEffect.FogOff:
                        StopFog();
                        break;
                }
            }
        }

        private void TriggerBonusFx(StageEffectEvent stageEvent)
        {
            foreach (var stageElement in _pyroElements)
            {
                stageElement.StartEffect();
            }
        }

        private void StartFog()
        {
            foreach (var stageElement in _fogElements)
            {
                stageElement.StartEffect();
            }
        }

        private void StopFog()
        {
            foreach (var stageElement in _fogElements)
            {
                stageElement.StopEffect();
            }
        }
    }


}