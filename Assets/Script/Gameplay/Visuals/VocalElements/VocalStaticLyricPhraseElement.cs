using System;
using Cysharp.Text;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Core.Chart;
using static YARG.Gameplay.Visuals.StaticPhraseHelpers;

namespace YARG.Gameplay.Visuals
{
    public class VocalStaticLyricPhraseElement : BaseElement // not a VocalElement because it doesn't scroll along the highway
    {
        private const double EARLY_HIGHLIGHT_DURATION = 0.5d;

        public sealed class PreparedPhrase
        {
            public readonly VocalsPhrase                                  Phrase;
            public readonly List<StaticLyricSyllable> Syllables;
            public readonly string                                        FutureText;
            public readonly float                                         Width;
            public readonly float                                         FontScale;
            public readonly double                                        Duration;

            public PreparedPhrase(VocalsPhrase phrase, List<VocalsPhrase> scoringPhrases,
                bool allowHiding, float width, float fontScale = 1f)
            {
                Phrase = phrase;
                Duration = phrase.Lyrics.Count > 0
                    ? Math.Max(0, phrase.Lyrics[^1].TimeEnd - phrase.Lyrics[0].Time)
                    : 0;
                Syllables = BuildSyllables(phrase, scoringPhrases, allowHiding);
                FutureText = BuildFutureText(Syllables);
                Width = width;
                FontScale = fontScale;
            }

            private PreparedPhrase(VocalsPhrase phrase, double duration,
                List<StaticLyricSyllable> syllables, string futureText, float width, float fontScale)
            {
                Phrase = phrase;
                Duration = duration;
                Syllables = syllables;
                FutureText = futureText;
                Width = width;
                FontScale = fontScale;
            }

            public PreparedPhrase WithLayout(float width, float fontScale)
            {
                return new PreparedPhrase(Phrase, Duration, Syllables, FutureText, width, fontScale);
            }
        }

        private PreparedPhrase _preparedPhrase;
        private float _x;
        private int _lastRenderState = int.MinValue;

        private Utf16ValueStringBuilder _builder;

        public override double ElementTime => _preparedPhrase.Phrase.Lyrics[0].Time;

        [SerializeField]
        private TextMeshPro _phraseText;

        private Vector3 _defaultTextScale;

        public float Width => _preparedPhrase.Width;

        public double Duration => _preparedPhrase.Duration;

        protected override void GameplayAwake()
        {
            base.GameplayAwake();
            _defaultTextScale = _phraseText.transform.localScale;
        }

        public void Initialize(PreparedPhrase preparedPhrase, float x)
        {
            _preparedPhrase = preparedPhrase;
            _x = x;
            _builder = ZString.CreateStringBuilder(false);
            _lastRenderState = int.MinValue;
        }

        protected override void InitializeElement()
        {
            transform.localPosition = transform.localPosition.WithX(_x);
            _phraseText.text = _preparedPhrase.FutureText;
            _phraseText.transform.localScale = _defaultTextScale * _preparedPhrase.FontScale;
            _lastRenderState = int.MinValue;
        }

        public List<StaticLyricSyllable> Dismiss()
        {
            _lastRenderState = int.MinValue;
            _builder.Clear();
            DisableIntoPool();
            ParentPool.Return(this);
            return _preparedPhrase.Syllables;
        }

        protected override void UpdateElement()
        {
            if (GameManager.VisualTime < ElementTime - EARLY_HIGHLIGHT_DURATION)
            {
                return;
            }
            var renderState = GetRenderState();
            if (renderState == _lastRenderState)
            {
                return;
            }

            _lastRenderState = renderState;
            _builder.Clear();

            AddSyllablesToBuilder(_preparedPhrase.Syllables, GameManager.VisualTime, ref _builder);

            _phraseText.SetText(_builder);
        }

        protected override bool UpdateElementPosition()
        {
            return true;
        }

        protected override void HideElement()
        {
        }

        private int GetRenderState()
        {
            var hash = new HashCode();
            AddToRenderState(_preparedPhrase.Syllables, GameManager.VisualTime, ref hash);
            return hash.ToHashCode();
        }

        private static List<StaticLyricSyllable> BuildSyllables(VocalsPhrase phrase,
            List<VocalsPhrase> scoringPhrases, bool allowHiding)
        {
            var syllables = new List<StaticLyricSyllable>();
            var mergedLyricIdx = 0;

            // Handle HARM3-only phrases
            while (mergedLyricIdx < phrase.Lyrics.Count)
            {
                var isLastLyricOfMergedPhrase = mergedLyricIdx == phrase.Lyrics.Count - 1;

                var mergedLyric = phrase.Lyrics[mergedLyricIdx++];

                MakeStaticLyricSyllable(syllables, scoringPhrases, allowHiding, mergedLyric.Text,
                    mergedLyric.Time, mergedLyric.TimeEnd, mergedLyric.Flags, isLastLyricOfMergedPhrase);
            }

            return syllables;
        }

        private static void MakeStaticLyricSyllable(List<StaticLyricSyllable> syllables,
            List<VocalsPhrase> scoringPhrases, bool allowHiding, string text, double time, double timeEnd,
            LyricSymbolFlags flags, bool isLastLyricOfPhrase)
        {
            if (allowHiding && ((flags & LyricSymbolFlags.HarmonyHidden) != 0))
            {
                return;
            }

            // Determine whether the lyric falls within a star power scoring phrase
            var isStarpower = false;
            foreach (var scoringPhrase in scoringPhrases)
            {
                if (scoringPhrase.Time > time)
                {
                    // We've reached the scoring phrase past this lyric, so we can stop
                    // Arguably belt-and-suspenders, because the lyric should definitely be in *some* phrase, and we break once we find it
                    break;
                }

                if (scoringPhrase.TimeEnd <= time)
                {
                    // This phrase ends before the lyric, so is irrelevant to whether the lyric is star power
                    continue;
                }

                // At this point, we've found the scoring phrase that this lyric is a part of (going off of the beginning of the lyric)
                isStarpower = scoringPhrase.IsStarPower;
            }

            syllables.Add(new(text, time, timeEnd, isStarpower, flags, isLastLyricOfPhrase));
        }

        private static string BuildFutureText(List<StaticLyricSyllable> syllables)
        {
            var builder = ZString.CreateStringBuilder(false);
            foreach (var syllable in syllables)
            {
                builder.Append(syllable.IsStarpower ? FUTURE_STAR_POWER_PHRASE_COLOR_TAG : FUTURE_PHRASE_COLOR_TAG);
                builder.Append(syllable.Text);
                builder.Append(CLOSE_COLOR_TAG);
            }

            return builder.ToString();
        }
    }
}
