using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reflects a card's own control and microphone activity on its header, player name, and border without changing
    /// the focus and ready states owned by <see cref="CardView"/>. A button press punches the header, a microphone
    /// scales it with its level, and both light the border to its full player color and tint the name toward it.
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

        [SerializeField]
        private Image _border;
        [SerializeField]
        private RectTransform _header;
        [SerializeField]
        private TextMeshProUGUI _name;

        private Color _litColor = Color.white;
        private Color _nameColor;
        private Color _restColor;
        private bool _controlLit;
        private bool _controlHeld;
        private bool _micLit;
        private float _punchAmount;
        private float _micAmount;
        private Tween _holdTween;
        private Tween _punchTween;
        private Tween _nameTween;
        private Tween _borderTween;

        public bool HasName => _name != null;

        private bool IsLit => _controlLit || _controlHeld || _micLit;

        private Color LitNameColor => Color.Lerp(_nameColor, _litColor, NAME_TINT).WithAlpha(_nameColor.a);

        private void Awake()
        {
            if (_name != null)
            {
                _nameColor = _name.color;
            }

            if (_border != null)
            {
                _restColor = _border.color;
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

            if (_header != null)
            {
                _header.localScale = Vector3.one;
            }

            if (_name != null)
            {
                _name.color = _nameColor;
            }

            if (_border != null)
            {
                _border.color = _restColor;
            }
        }

        private void OnDestroy() => KillTweens();

        public void SetBorderColors(Color litColor, Color restColor)
        {
            _litColor = litColor;
            _restColor = restColor;
            if (IsLit)
            {
                ShowLit();
                return;
            }

            if (_border != null)
            {
                KillBorderTween();
                _border.color = _restColor;
            }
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
            if (!isActiveAndEnabled || (_header == null && _name == null && _border == null))
            {
                return;
            }

            _controlLit = true;
            _holdTween?.Kill();
            _holdTween = DOVirtual.DelayedCall(HOLD_SECONDS, OnControlHoldElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
            PunchHeader();
            ShowLit();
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
                ShowLit();
                return;
            }

            if (_punchTween == null)
            {
                PunchBack();
            }

            if (!IsLit)
            {
                FadeLit();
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
                ShowLit();
            }
            else if (!IsLit)
            {
                FadeLit();
            }
        }

        private void OnControlHoldElapsed()
        {
            _holdTween = null;
            _controlLit = false;
            if (!IsLit)
            {
                FadeLit();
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

        private void ShowLit()
        {
            KillNameTween();
            KillBorderTween();
            if (_name != null)
            {
                _name.color = LitNameColor;
            }

            if (_border != null)
            {
                _border.color = _litColor;
            }
        }

        private void FadeLit()
        {
            KillNameTween();
            KillBorderTween();
            if (_name != null)
            {
                _nameTween = _name.DOColor(_nameColor, FADE_SECONDS)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(gameObject);
            }

            if (_border != null)
            {
                _borderTween = _border.DOColor(_restColor, FADE_SECONDS)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(gameObject);
            }
        }

        private void KillNameTween()
        {
            _nameTween?.Kill();
            _nameTween = null;
        }

        private void KillBorderTween()
        {
            _borderTween?.Kill();
            _borderTween = null;
        }

        private void KillTweens()
        {
            KillNameTween();
            KillBorderTween();
            _holdTween?.Kill();
            _holdTween = null;
            _punchTween?.Kill();
            _punchTween = null;
        }
    }
}
