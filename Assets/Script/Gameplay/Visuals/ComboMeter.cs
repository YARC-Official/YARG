using TMPro;
using UnityEngine;
using YARG.Core.Game;
using YARG.Helpers.UI;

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

        [Header("Preset Colors")]
        [SerializeField]
        private Color _defaultPresetColor;
        [SerializeField]
        private Color _customPresetColor;
        [SerializeField]
        private Color _soloTapsPresetColor;

        private TextMeshPro[] _textCache;
        private int _displayedMultiplier;
        private int _spriteIndex;

        public void Initialize(EnginePreset preset, int maxMultiplier, bool isMultiplayer)
        {
            _multiplierText.enabled = false;
            _displayedMultiplier = 0;
            _spriteIndex = -1;
            _multiplierText.text = string.Empty;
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

            _comboMesh.material.SetColor(_multiplierColorProperty, color);
        }

        public void SetCombo(int multiplier, int displayMultiplier, int maxMultiplier, int combo, bool codaStarted)
        {
            // Toggling a cached TMP label forces it to rebuild even when the text is unchanged.
            int visibleMultiplier = codaStarted || displayMultiplier <= 1 ? 0 : displayMultiplier;
            if (visibleMultiplier != _displayedMultiplier)
            {
                _multiplierText.enabled = false;
                if (visibleMultiplier > 0)
                {
                    _multiplierText = _textCache[visibleMultiplier - 2];
                    _multiplierText.enabled = true;
                }

                _displayedMultiplier = visibleMultiplier;
            }

            int index = combo % 10;
            if (codaStarted)
            {
                index = 0;
            }
            else if ((combo != 0 && index == 0) || multiplier == maxMultiplier)
            {
                index = 10;
            }

            if (index != _spriteIndex)
            {
                _comboMesh.material.SetFloat(_spriteIndexProperty, index);
                _spriteIndex = index;
            }
        }

        public void SetFullCombo(bool isFc)
        {
            _ringMesh.sharedMaterial = isFc ? _fcRingMaterial : _noFcRingMaterial;
        }
    }
}
