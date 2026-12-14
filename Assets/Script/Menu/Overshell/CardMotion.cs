using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the card slide tweens. The caller decides when to start one and what happens when it ends.
    /// </summary>
    internal static class CardMotion
    {
        public static Tween Rise(RectTransform card, float offset)
        {
            card.DOKill();
            card.anchoredPosition = new Vector2(card.anchoredPosition.x, offset);
            return card.DOAnchorPosY(0f, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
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
                .SetUpdate(true);
        }

        public static Tween Collapse(RectTransform card, float collapsedHeight)
        {
            card.DOKill();
            return card.DOAnchorPosY(collapsedHeight - card.rect.height, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
        }

        public static Tween SlideOffScreen(RectTransform card)
        {
            return card.DOAnchorPosY(-OvershellStrip.SLIDE_DISTANCE, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        public static void SlideOffAndDestroy(RectTransform card, Action onComplete)
        {
            SlideOffScreen(card).OnComplete(() =>
            {
                Object.Destroy(card.gameObject);
                onComplete?.Invoke();
            });
        }
    }
}
