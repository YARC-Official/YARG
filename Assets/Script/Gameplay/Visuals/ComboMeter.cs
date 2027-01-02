using TMPro;
using System.Collections;
using DG.Tweening;
using UnityEngine;
using YARG.Core.Game;
using YARG.Helpers.UI;
using YARG.Settings;

namespace YARG.Gameplay.Visuals
{
    public class ComboMeter : MonoBehaviour
    {
        private static readonly int _spriteIndexProperty = Shader.PropertyToID("_SpriteIndex");
        private static readonly int _multiplierColorProperty = Shader.PropertyToID("_MultiplierColor");

        [SerializeField]
        private TextMeshPro _multiplierText;
        [SerializeField]
        private MeshRenderer _comboMesh;

        [Header("FC Ring")]
        [SerializeField]
        private MeshRenderer _ringMesh;
        [SerializeField]
        private Material _fcRingMaterial;
        [SerializeField]
        private Material _noFcRingMaterial;

        [Header("Combo Number")]
        [SerializeField]
        private MeshRenderer _comboWing;
        [SerializeField]
        private TextMeshPro _comboText;
        [SerializeField]
        private Color _noFcColor;
        [SerializeField]
        private Color _FcColor;

        [Header("Extension Wing")]
        [SerializeField]
        private MeshRenderer _judgeWing;
        [SerializeField]
        private TextMeshPro _neckPlayerName;

        [Header("Judgement Colors")]
        [SerializeField]
        private TextMeshPro _accuracy;
        [SerializeField]
        private Color _Perfect;
        [SerializeField]
        private Color _Okay; // This will be implemented soon...
        [SerializeField]
        private Color _Poor;
        [SerializeField]
        private Color _Miss;

        [Header("Preset Colors")]
        [SerializeField]
        private Color _defaultPresetColor;
        [SerializeField]
        private Color _customPresetColor;
        [SerializeField]
        private Color _soloTapsPresetColor;

        private TextMeshPro[] _textCache;

        private static bool StreakCounterEnabled => SettingsManager.Settings.StreakCounter.Value;
        private static ShowDisplay GameplayPlayerDisplay => SettingsManager.Settings.ShowPlayerGameplayDisplay.Value;

        public void Initialize(EnginePreset preset, int maxMultiplier, bool isMultiplayer, string playerName)
        {
            _multiplierText.enabled = false;
            _multiplierText.text = string.Empty;
            _judgeWing.enabled = false;
            _accuracy.enabled = false;
            _accuracy.text = string.Empty;
            _neckPlayerName.SetText("");
            _textCache = MultiplierTextHelper.CreateMultiplierTextCache(maxMultiplier, _multiplierText, isMultiplayer);

            Color color;

            // Right now Solo Taps is the only default preset that has a different color. Add more here if needed.
            if (preset == EnginePreset.SoloTaps)
            {
                color = _soloTapsPresetColor;
            }
            else if (EnginePreset.Defaults.Contains(preset))
            {
                color = _defaultPresetColor;
            }
            else
            {
                color = _customPresetColor;
            }

            // Set the combo text and wing visibility based on the StreakCounter setting
            if (StreakCounterEnabled)
            {
                _comboText.enabled = true;
                _comboWing.enabled = true;
            }
            else
            {
                _comboText.enabled = false;
                _comboWing.enabled = false;
            }

            // Set the "whatever" text and wing visibility based on the "whatever" setting
            switch (GameplayPlayerDisplay)
            {
                case ShowDisplay.Judgement:
                    _judgeWing.enabled = true;
                    _accuracy.enabled = true;
                    break;
                case ShowDisplay.PlayerName:
                    _judgeWing.enabled = true;
                    _neckPlayerName.enabled = true;
                    _neckPlayerName.SetText(playerName);
                    break;
                case ShowDisplay.Off:
                    _neckPlayerName.enabled = false;
                    _judgeWing.enabled = false;
                    break;
            }

            _comboText.color = _FcColor;
            _comboMesh.material.SetColor(_multiplierColorProperty, color);
        }

        public void SetCombo(int multiplier, int displayMultiplier, int maxMultiplier, int combo, bool codaStarted)
        {
            _multiplierText.enabled = false;

            // Update the combo text everytime.
            _comboText.SetText("{0}", combo);

            // No multiplier text or updates while coda is active
            if (codaStarted)
            {
                _comboMesh.material.SetFloat(_spriteIndexProperty, 0);
                return;
            }

            if (displayMultiplier > 1)
            {
                _multiplierText = _textCache[displayMultiplier - 2];
                _multiplierText.enabled = true;
            }

            int index = combo % 10;
            if (combo != 0 && index == 0)
            {
                index = 10;
            }
            else if (multiplier == maxMultiplier)
            {
                index = 10;
            }

            _comboMesh.material.SetFloat(_spriteIndexProperty, index);
        }

        public void SetFullCombo(bool isFc)
        {
            _ringMesh.sharedMaterial = isFc ? _fcRingMaterial : _noFcRingMaterial;
            _comboText.color = isFc ? _FcColor : _noFcColor;
        }

        // This will be simplified later...
        public void JudgementPerfect()
        {
            // Originally supposed to be PEFRECT
            _accuracy.SetText("PERFECT");
            _accuracy.color = _Perfect;
            StartCoroutine(FadeCoroutine());
        }

        // This will be implemented soon...
        public void JudgementOkay()
        {
            _accuracy.SetText("OKAY");
            _accuracy.color = _Okay;
            StartCoroutine(FadeCoroutine());
        }

        public void JudgementPoor()
        {
            _accuracy.SetText("POOR");
            _accuracy.color = _Poor;
            StartCoroutine(FadeCoroutine());
        }

        public void JudgementMiss()
        {
            _accuracy.SetText("MISS");
            _accuracy.color = _Miss;
            StartCoroutine(FadeCoroutine());
        }

        private IEnumerator FadeCoroutine()
        {
            _accuracy.DOFade(1f, 0f).SetLink(gameObject).WaitForCompletion();
            _accuracy.alpha = 1f;

            // Then fade to 0 in a second
            yield return _accuracy.DOFade(0f, 0.2f).SetLink(gameObject).WaitForCompletion();
        }

    }
}
