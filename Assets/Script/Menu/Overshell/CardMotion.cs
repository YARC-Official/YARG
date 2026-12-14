using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the card slide tweens and decides how long seat shifts and join-slot rises wait. Each tween first
    /// kills the card's running tween and dies with the card, except <see cref="SlideOffScreen"/>, which the strip
    /// nests in its song-start sequence. The caller decides what happens when one ends.
    /// </summary>
    internal static class CardMotion
    {
        public static Tween Rise(RectTransform card, float offset)
        {
            card.DOKill();
            card.anchoredPosition = new Vector2(card.anchoredPosition.x, offset);
            return card.DOAnchorPosY(0f, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public static Tween Fall(RectTransform card, LayoutElement viewportLayout, float offset)
        {
            card.DOKill();
            card.anchoredPosition = new Vector2(card.anchoredPosition.x, 0f);
            float targetHeight = viewportLayout.preferredHeight;
            viewportLayout.preferredHeight = targetHeight + offset;
            LayoutRebuilder.ForceRebuildLayoutImmediate(card);
            return DOTween.To(() => viewportLayout.preferredHeight, height =>
                {
                    viewportLayout.preferredHeight = height;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(card);
                }, targetHeight, OvershellStrip.SLIDE_SECONDS)
                .SetTarget(card)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public static Tween Collapse(RectTransform card, float collapsedHeight)
        {
            card.DOKill();
            return card.DOAnchorPosY(collapsedHeight - card.rect.height, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public static Tween SlideOffScreen(RectTransform card)
        {
            card.DOKill();
            return card.DOAnchorPosY(-OvershellStrip.SLIDE_DISTANCE, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true);
        }

        public static SeatShiftTiming GetSeatShiftTiming(SeatingChange change, bool removedAnyCard)
        {
            float shiftDelay =
                removedAnyCard || change == SeatingChange.Left ? OvershellStrip.SLIDE_SECONDS : 0f;
            float? joinSlotRiseDelay = removedAnyCard
                ? OvershellStrip.SLIDE_SECONDS
                : change switch
                {
                    SeatingChange.Joined         => OvershellStrip.SLIDE_SECONDS * 2f,
                    SeatingChange.Left           => OvershellStrip.SLIDE_SECONDS,
                    SeatingChange.ProfileChanged => OvershellStrip.SLIDE_SECONDS,
                    _                            => null,
                };
            return new SeatShiftTiming(shiftDelay: shiftDelay, joinSlotRiseDelay: joinSlotRiseDelay);
        }

        public readonly struct SeatShiftTiming
        {
            public readonly float ShiftDelay;
            public readonly float? JoinSlotRiseDelay;

            public SeatShiftTiming(float shiftDelay, float? joinSlotRiseDelay)
            {
                ShiftDelay = shiftDelay;
                JoinSlotRiseDelay = joinSlotRiseDelay;
            }
        }

        public static void SlideOffAndDestroy(RectTransform card, Action onComplete)
        {
            SlideOffScreen(card).SetLink(card.gameObject).OnComplete(() =>
            {
                Object.Destroy(card.gameObject);
                onComplete?.Invoke();
            });
        }
    }
}
