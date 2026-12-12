using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;

namespace YARG.Menu.Career
{
    /// <summary>
    /// One fan of the band home's crowd: a stack of layer images, all filling the fan's rect, dressed
    /// from a seed so the same fan always looks the same.
    /// </summary>
    public class CareerCrowdFan
    {
        private const int SALT_MODEL = 1;
        private const int SALTS_PER_PART = 3;

        private readonly List<(Image image, CareerFanLayer layer)> _layers = new();

        public RectTransform Rect { get; }

        public CareerCrowdFan(RectTransform parent)
        {
            Rect = new GameObject("Fan", typeof(RectTransform)).GetComponent<RectTransform>();
            Rect.SetParent(parent, false);
        }

        public void Dress(CareerFanArt art, int seed, float depth)
        {
            var used = 0;
            var models = art != null ? art.Models : null;
            if (models is { Length: > 0 })
            {
                var model = models[CareerFanPalettes.Hash(seed, SALT_MODEL) % (uint) models.Length];
                for (var p = 0; p < (model.Parts?.Length ?? 0); p++)
                {
                    var part = model.Parts[p];
                    if (part.Sprites is not { Length: > 0 })
                    {
                        continue;
                    }

                    var salt = SALT_MODEL + 1 + p * SALTS_PER_PART;
                    if (part.Chance < 1f && CareerFanPalettes.Hash(seed, salt) % 1000 >= part.Chance * 1000f)
                    {
                        continue;
                    }

                    var sprite = part.Sprites[CareerFanPalettes.Hash(seed, salt + 1) % (uint) part.Sprites.Length];
                    if (sprite == null)
                    {
                        continue;
                    }

                    var color = CareerFanPalettes.Pick(part.Palette, CareerFanPalettes.Hash(seed, salt + 2));
                    var (image, layer) = Layer(used++, art.Material);
                    image.sprite = sprite;
                    layer.Set(color is { } c ? new Color32((byte) (c >> 16), (byte) (c >> 8), (byte) c, 255) : (Color32?) null,
                        depth);
                }
            }

            for (var i = 0; i < _layers.Count; i++)
            {
                _layers[i].image.gameObject.SetActive(i < used);
            }
        }

        private (Image, CareerFanLayer) Layer(int index, Material material)
        {
            while (_layers.Count <= index)
            {
                var go = new GameObject("Layer", typeof(RectTransform), typeof(Image), typeof(CareerFanLayer));
                var rect = go.GetComponent<RectTransform>();
                rect.SetParent(Rect, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                var image = go.GetComponent<Image>();
                image.raycastTarget = false;
                // Only the painted part of the canvas, not the transparent rest of it.
                image.useSpriteMesh = true;
                _layers.Add((image, go.GetComponent<CareerFanLayer>()));
            }

            var entry = _layers[index];
            entry.image.material = material;
            return entry;
        }
    }
}
