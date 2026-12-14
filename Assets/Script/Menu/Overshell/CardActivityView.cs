using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reflects a card's own control and microphone activity on its header, player name, and border without changing
    /// the focus and ready states owned by <see cref="CardPresenter"/>. A button press punches the header, a microphone
    /// scales it with its level, and both light the border to its full player color and tint the name toward it.
    /// </summary>
    internal sealed class CardActivityView : MonoBehaviour
    {
        private const float PUNCH_SCALE = 1.05f;
        private const float PUNCH_OUT_SECONDS = 0.08f;
        private const float PUNCH_BACK_SECONDS = 0.14f;
        private const float HOLD_SECONDS = 0.1f;
        private const float FADE_SECONDS = 0.08f;
        private const float MIC_GLOW_LEVEL = 0.25f;
        private const float MIC_FULL_SCALE_LEVEL = 0.9f;
        private const float MIC_MAX_PUNCH_SHARE = 0.5f;
        private const float NAME_TINT = 0.6f;

        [SerializeField]
        private Image _border;
        [SerializeField]
        private RectTransform _header;
        [SerializeField]
        private TextMeshProUGUI _name;

        private BorderColors _borderColors = new(Color.white, default);
        private Color _nameColor;
        private bool _controlHeld;
        private float _punchAmount;
        private float _micLevel;
        private Tween _holdTween;
        private Tween _punchTween;

        private bool IsMicLit => _micLevel >= MIC_GLOW_LEVEL;

        private float MicAmount =>
            Mathf.InverseLerp(MIC_GLOW_LEVEL, MIC_FULL_SCALE_LEVEL, _micLevel) * MIC_MAX_PUNCH_SHARE;

        private bool IsHoldLit => _holdTween != null;

        private bool IsLit => IsHoldLit || _controlHeld || IsMicLit;

        private Color LitNameColor => Color.Lerp(_nameColor, _borderColors.Lit, NAME_TINT).WithAlpha(_nameColor.a);

        private void Awake()
        {
            _nameColor = _name.color;
            _borderColors = new BorderColors(_borderColors.Lit, _border.color);
        }

        private void OnDisable()
        {
            _controlHeld = false;
            _micLevel = 0f;
            KillTweens();
            _punchAmount = 0f;

            if (_header == null)
            {
                return;
            }

            _header.localScale = Vector3.one;
            _name.color = _nameColor;
            _border.color = _borderColors.Rest;
        }

        private void OnDestroy() => KillTweens();

        public void SetBorderColors(Color litColor, Color restColor)
        {
            _borderColors = new BorderColors(litColor, restColor);
            if (IsLit)
            {
                ShowLit();
                return;
            }

            KillBorderTween();
            _border.color = _borderColors.Rest;
        }

        public void SetNameColor(Color color)
        {
            _nameColor = color;
            KillNameTween();
            _name.color = IsLit ? LitNameColor : _nameColor;
        }

        public void Pulse()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            _holdTween?.Kill();
            _holdTween = DOVirtual.DelayedCall(HOLD_SECONDS, OnControlHoldElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
            PunchHeader();
            RefreshLit();
        }

        public void SetControlHeld(bool isHeld)
        {
            if (!isActiveAndEnabled || _controlHeld == isHeld)
            {
                return;
            }

            _controlHeld = isHeld;
            if (isHeld)
            {
                RefreshLit();
                return;
            }

            if (_punchTween == null)
            {
                PunchBack();
            }

            RefreshLit();
        }

        public void SetMicLevel(float level)
        {
            if (!isActiveAndEnabled)
            {
                _micLevel = 0f;
                return;
            }

            bool wasMicLit = IsMicLit;
            _micLevel = level;
            ApplyHeaderScale();
            if (IsMicLit == wasMicLit)
            {
                return;
            }

            RefreshLit();
        }

        private void OnControlHoldElapsed()
        {
            _holdTween = null;
            RefreshLit();
        }

        private void OnPunchOutComplete()
        {
            _punchTween = null;
            if (!_controlHeld)
            {
                PunchBack();
            }
        }

        private float GetPunchAmount() => _punchAmount;

        private void SetPunchAmount(float amount)
        {
            _punchAmount = amount;
            ApplyHeaderScale();
        }

        private void ApplyHeaderScale()
        {
            float amount = Mathf.Max(_punchAmount, MicAmount);
            float scale = Mathf.LerpUnclamped(1f, PUNCH_SCALE, amount);
            _header.localScale = Vector3.one * scale;
        }

        private void PunchHeader()
        {
            _punchTween?.Kill();
            _punchTween = DOTween.To(
                    GetPunchAmount,
                    SetPunchAmount,
                    1f,
                    PUNCH_OUT_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(OnPunchOutComplete);
        }

        private void PunchBack()
        {
            _punchTween = DOTween.To(
                    GetPunchAmount,
                    SetPunchAmount,
                    0f,
                    PUNCH_BACK_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() => _punchTween = null);
        }

        private void RefreshLit()
        {
            if (IsLit)
            {
                ShowLit();
                return;
            }

            FadeLit();
        }

        private void ShowLit()
        {
            KillNameTween();
            KillBorderTween();
            _name.color = LitNameColor;
            _border.color = _borderColors.Lit;
        }

        private void FadeLit()
        {
            KillNameTween();
            KillBorderTween();
            _name.DOColor(_nameColor, FADE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
            _border.DOColor(_borderColors.Rest, FADE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void KillNameTween() => _name.DOKill();

        private void KillBorderTween() => _border.DOKill();

        private void KillTweens()
        {
            KillNameTween();
            KillBorderTween();
            _holdTween?.Kill();
            _holdTween = null;
            _punchTween?.Kill();
            _punchTween = null;
        }

        /// <summary>The border's full player color while lit and its dimmed color at rest.</summary>
        private readonly struct BorderColors
        {
            public readonly Color Lit;
            public readonly Color Rest;

            public BorderColors(Color lit, Color rest)
            {
                Lit = lit;
                Rest = rest;
            }
        }
    }
}
