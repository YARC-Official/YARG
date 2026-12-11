using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reflects a card's own control and microphone activity on its border, header, and player name without changing
    /// the focus and ready states owned by <see cref="CardView"/>. A button press punches the header; a microphone
    /// scales it with its level.
    /// </summary>
    internal sealed class CardActivity : MonoBehaviour
    {
        private const float PUNCH_SCALE = 1.05f;
        private const float PUNCH_OUT_SECONDS = 0.08f;
        private const float PUNCH_BACK_SECONDS = 0.14f;
        private const float HOLD_SECONDS = 0.1f;
        private const float FADE_SECONDS = 0.08f;
        private const float MIC_GLOW_LEVEL = 0.25f;
        private const float MIC_FULL_SCALE_LEVEL = 0.6f;
        private const float NAME_TINT = 0.6f;

        [Header("Border")]
        [SerializeField]
        private Image _border;
        [SerializeField]
        private RectTransform _header;
        [SerializeField]
        private TextMeshProUGUI _name;

        private Color _brightColor;
        private Color _focusColor;
        private Color _nameColor;
        private bool _controlLit;
        private bool _controlHeld;
        private bool _micLit;
        private bool _borderFading;
        private float _punchAmount;
        private float _micAmount;
        private Tween _borderTween;
        private Tween _holdTween;
        private Tween _punchTween;
        private Tween _nameTween;

        public bool HasBorder => _border != null;

        public bool HasName => _name != null;

        private bool IsLit => _controlLit || _controlHeld || _micLit;

        private Color LitNameColor => Color.Lerp(_nameColor, _brightColor, NAME_TINT).WithAlpha(_nameColor.a);

        private void Awake()
        {
            if (_border != null)
            {
                _brightColor = _border.color;
                _focusColor = _border.color;
            }

            if (_name != null)
            {
                _nameColor = _name.color;
            }
        }

        private void OnEnable()
        {
            if (_border != null)
            {
                _border.color = IsLit ? _brightColor : _focusColor;
            }
        }

        private void OnDisable()
        {
            _controlLit = false;
            _controlHeld = false;
            _micLit = false;
            KillTweens();
            _punchAmount = 0f;
            _micAmount = 0f;
            if (_border != null)
            {
                _border.color = _focusColor;
            }

            if (_header != null)
            {
                _header.localScale = Vector3.one;
            }

            if (_name != null)
            {
                _name.color = _nameColor;
            }
        }

        private void OnDestroy() => KillTweens();

        public void SetBorderColors(Color brightColor, Color focusColor)
        {
            _brightColor = brightColor;
            _focusColor = focusColor;
            if (_border == null)
            {
                return;
            }

            if (IsLit)
            {
                KillBorderTween();
                _border.color = _brightColor;
                return;
            }

            if (_borderFading)
            {
                StartBorderFade();
                return;
            }

            _border.color = _focusColor;
        }

        public void SetNameColor(Color color)
        {
            _nameColor = color;
            if (_name == null)
            {
                return;
            }

            KillNameTween();
            _name.color = IsLit ? LitNameColor : _nameColor;
        }

        public void Pulse()
        {
            if (!isActiveAndEnabled || (_border == null && _header == null && _name == null))
            {
                return;
            }

            _controlLit = true;
            _holdTween?.Kill();
            _holdTween = DOVirtual.DelayedCall(HOLD_SECONDS, OnControlHoldElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
            ShowLitBorder();
            PunchHeader();
            TintName();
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
                ShowLitBorder();
                TintName();
                return;
            }

            if (_punchTween == null)
            {
                PunchBack();
            }

            if (!IsLit)
            {
                StartBorderFade();
                FadeName();
            }
        }

        public void SetMicLevel(float level)
        {
            if (!isActiveAndEnabled)
            {
                _micLit = false;
                return;
            }

            _micAmount = Mathf.Clamp01(level / MIC_FULL_SCALE_LEVEL);
            ApplyHeaderScale();

            bool micLit = level >= MIC_GLOW_LEVEL;
            if (micLit == _micLit)
            {
                return;
            }

            _micLit = micLit;
            if (_micLit)
            {
                ShowLitBorder();
                TintName();
            }
            else if (!IsLit)
            {
                StartBorderFade();
                FadeName();
            }
        }

        private void OnControlHoldElapsed()
        {
            _holdTween = null;
            _controlLit = false;
            if (!IsLit)
            {
                StartBorderFade();
                FadeName();
            }
        }

        private void OnBorderFadeComplete()
        {
            _borderTween = null;
            _borderFading = false;
            if (_border != null && !IsLit)
            {
                _border.color = _focusColor;
            }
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
            if (_header == null)
            {
                return;
            }

            float amount = Mathf.Max(_punchAmount, _micAmount);
            _header.localScale = Vector3.one * Mathf.LerpUnclamped(1f, PUNCH_SCALE, amount);
        }

        private void ShowLitBorder()
        {
            if (_border == null)
            {
                return;
            }

            KillBorderTween();
            _border.color = _brightColor;
        }

        private void PunchHeader()
        {
            if (_header == null)
            {
                return;
            }

            _punchTween?.Kill();
            _punchTween = DOTween.To(GetPunchAmount, SetPunchAmount, 1f, PUNCH_OUT_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(OnPunchOutComplete);
        }

        private void PunchBack()
        {
            if (_header == null)
            {
                return;
            }

            _punchTween = DOTween.To(GetPunchAmount, SetPunchAmount, 0f, PUNCH_BACK_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void TintName()
        {
            if (_name == null)
            {
                return;
            }

            KillNameTween();
            _name.color = LitNameColor;
        }

        private void FadeName()
        {
            if (_name == null)
            {
                return;
            }

            KillNameTween();
            _nameTween = _name.DOColor(_nameColor, FADE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void StartBorderFade()
        {
            if (_border == null)
            {
                return;
            }

            KillBorderTween();
            if (_border.color == _focusColor)
            {
                return;
            }

            _borderFading = true;
            _borderTween = _border.DOColor(_focusColor, FADE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(OnBorderFadeComplete);
        }

        private void KillBorderTween()
        {
            _borderTween?.Kill();
            _borderTween = null;
            _borderFading = false;
        }

        private void KillNameTween()
        {
            _nameTween?.Kill();
            _nameTween = null;
        }

        private void KillTweens()
        {
            KillBorderTween();
            KillNameTween();
            _holdTween?.Kill();
            _holdTween = null;
            _punchTween?.Kill();
            _punchTween = null;
        }
    }
}
