using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Slides and resizes band cards from where they were to where the layout puts them after players join,
    /// leave, or move. Call <see cref="ClearSnapshots"/> and <see cref="Capture"/> before the layout changes,
    /// then <see cref="Shift"/> or <see cref="ShiftOrRise"/> after it.
    /// </summary>
    internal sealed class StripAnimator
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;
        private const float SETTLE_TOLERANCE = 0.5f;

        /// <summary>
        /// Where a card sat and how wide it was before the layout changed.
        /// </summary>
        private readonly struct CardSnapshot
        {
            public readonly float Position;
            public readonly float Width;

            public CardSnapshot(float position, float width)
            {
                Position = position;
                Width = width;
            }
        }

        private readonly Dictionary<RectTransform, CardSnapshot> _snapshots = new();
        private readonly Dictionary<RectTransform, Tween> _shifts = new();
        private readonly Dictionary<RectTransform, Tween> _resizes = new();

        public void ClearSnapshots()
        {
            _snapshots.Clear();
        }

        public void Capture(RectTransform card)
        {
            float position = SlotPositionX(card) + card.anchoredPosition.x;
            _snapshots[card] = new CardSnapshot(position, card.sizeDelta.x);
        }

        public void RemapSnapshot(RectTransform oldCard, RectTransform newCard)
        {
            if (_snapshots.Remove(oldCard, out var snapshot))
            {
                _snapshots[newCard] = snapshot;
            }
        }

        public void ShiftOrRise(RectTransform card, float shiftDelaySeconds, float? riseDelaySeconds)
        {
            if (_snapshots.ContainsKey(card))
            {
                Shift(card, shiftDelaySeconds);
                return;
            }

            if (riseDelaySeconds is not { } riseDelay)
            {
                return;
            }

            card.DOKill();
            card.anchoredPosition = new Vector2(0f, -SLIDE_DISTANCE);
            card.DOAnchorPosY(0f, SLIDE_SECONDS)
                .SetDelay(riseDelay)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public void Shift(RectTransform card, float delaySeconds)
        {
            if (_shifts.Remove(card, out var running))
            {
                running.Kill();
            }

            float offset = 0f;
            if (_snapshots.TryGetValue(card, out var snapshot))
            {
                Resize(card, snapshot.Width, delaySeconds);
                offset = snapshot.Position - SlotPositionX(card);
            }

            float y = card.anchoredPosition.y;
            if (Mathf.Abs(offset) < SETTLE_TOLERANCE)
            {
                card.anchoredPosition = new Vector2(0f, y);
                return;
            }

            card.anchoredPosition = new Vector2(offset, y);
            _shifts[card] = card.DOAnchorPosX(0f, SLIDE_SECONDS)
                .SetDelay(delaySeconds)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public void Kill(RectTransform card)
        {
            _shifts.Remove(card);
            if (_resizes.Remove(card, out var resize))
            {
                resize.Kill();
            }

            card.DOKill();
        }

        public void KillAll()
        {
            foreach (var shift in _shifts.Values)
            {
                shift.Kill();
            }

            foreach (var resize in _resizes.Values)
            {
                resize.Kill();
            }

            _shifts.Clear();
            _resizes.Clear();
        }

        public void CompleteAll()
        {
            foreach (var shift in _shifts.Values)
            {
                CompleteIfActive(shift);
            }

            foreach (var resize in _resizes.Values)
            {
                CompleteIfActive(resize);
            }

            _shifts.Clear();
            _resizes.Clear();
        }

        private static void CompleteIfActive(Tween tween)
        {
            if (tween.IsActive())
            {
                tween.Complete();
            }
        }

        private static float SlotPositionX(RectTransform card)
        {
            return card.parent.localPosition.x;
        }

        private void Resize(RectTransform card, float fromWidth, float delaySeconds)
        {
            if (_resizes.Remove(card, out var running))
            {
                running.Kill();
            }

            float toWidth = card.sizeDelta.x;
            if (Mathf.Abs(toWidth - fromWidth) < SETTLE_TOLERANCE)
            {
                return;
            }

            card.sizeDelta = new Vector2(fromWidth, card.sizeDelta.y);
            _resizes[card] = DOTween.To(
                    () => card.sizeDelta.x,
                    width => card.sizeDelta = new Vector2(width, card.sizeDelta.y),
                    toWidth,
                    SLIDE_SECONDS)
                .SetDelay(delaySeconds)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }
    }
}
