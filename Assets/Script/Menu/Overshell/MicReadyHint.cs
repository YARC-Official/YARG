using DG.Tweening;
using TMPro;
using UnityEngine;

namespace YARG.Menu.Overshell
{
    public class MicReadyHint : MonoBehaviour
    {
        private const float READY_HOLD_SECONDS = 4f;
        private const float FADE_SECONDS = 0.25f;
        private const float PULSE_INTERVAL_SECONDS = 2f;
        private const float PULSE_FADE_SECONDS = 0.15f;
        private const float PULSE_ALPHA = 0.4f;

        [SerializeField]
        private CanvasGroup _label;
        [SerializeField]
        private TextMeshProUGUI _text;

        private string _readyText;
        private string _hintText;
        private bool? _showsOnlyHint;

        public void Initialize(string readyText, string hintText)
        {
            _readyText = readyText;
            _hintText = hintText;
        }

        public void Show(bool onlyHint)
        {
            if (_showsOnlyHint == onlyHint)
            {
                return;
            }

            _showsOnlyHint = onlyHint;
            this.DOKill();
            _label.alpha = 1f;
            if (onlyHint)
            {
                ShowOnlyHint();
            }
            else
            {
                ShowHintNowAndThen();
            }
        }

        private void ShowOnlyHint()
        {
            var switchToHint = FadeTo(_hintText);
            switchToHint.OnComplete(() => Play(PulseHint().SetLoops(-1)));
            Play(switchToHint);
        }

        private void ShowHintNowAndThen()
        {
            _text.text = _readyText;
            var cycle = DOTween.Sequence()
                .AppendInterval(READY_HOLD_SECONDS)
                .Append(FadeTo(_hintText))
                .Append(PulseHint())
                .AppendInterval(PULSE_INTERVAL_SECONDS)
                .Append(FadeTo(_readyText))
                .SetLoops(-1);
            Play(cycle);
        }

        private void Play(Sequence sequence)
        {
            sequence
                .SetTarget(this)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private Sequence FadeTo(string text) =>
            DOTween.Sequence()
                .Append(_label.DOFade(0f, FADE_SECONDS))
                .AppendCallback(() => _text.text = text)
                .Append(_label.DOFade(1f, FADE_SECONDS));

        private Sequence PulseHint() =>
            DOTween.Sequence()
                .AppendInterval(PULSE_INTERVAL_SECONDS)
                .Append(_label.DOFade(PULSE_ALPHA, PULSE_FADE_SECONDS))
                .Append(_label.DOFade(1f, PULSE_FADE_SECONDS));
    }
}
