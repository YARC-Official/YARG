using System;
using UnityEngine;
using YARG.Career;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The pictures the crowd is made of. Each model's parts are separate layers on one canvas (so they
    /// line up when stacked), painted in grayscale and coloured from a palette when drawn.
    /// </summary>
    [CreateAssetMenu(menuName = "YARG/Career Fan Art")]
    public class CareerFanArt : ScriptableObject
    {
        [Serializable]
        public class Part
        {
            public string Name;
            /// <summary>One of these is drawn; each fan picks its own.</summary>
            public Sprite[] Sprites;
            public CareerFanPalettes.Palette Palette;
            [Range(0f, 1f)]
            public float Chance = 1f;
        }

        [Serializable]
        public class Model
        {
            public string Name;
            /// <summary>Drawn in this order, the first at the back.</summary>
            public Part[] Parts;
        }

        public Model[] Models;

        /// <summary>The shader that blends a layer with its palette colour (UI/Fan Overlay).</summary>
        public Shader OverlayShader;

        /// <summary>How much of the painting's shading is kept (1 = as painted).</summary>
        [Range(0f, 1f)]
        public float Highlights = 1f;
        [Range(0f, 1f)]
        public float Shadows = 1f;

        [NonSerialized]
        private Material _material;

        public Material Material
        {
            get
            {
                if (_material == null && OverlayShader != null)
                {
                    _material = new Material(OverlayShader) { name = "Fan Overlay" };
                    _material.SetFloat("_Highlights", Highlights);
                    _material.SetFloat("_Shadows", Shadows);
                }

                return _material;
            }
        }

        /// <summary>Width over height of the models' canvas.</summary>
        public float Aspect
        {
            get
            {
                foreach (var model in Models ?? Array.Empty<Model>())
                {
                    foreach (var part in model.Parts ?? Array.Empty<Part>())
                    {
                        foreach (var sprite in part.Sprites ?? Array.Empty<Sprite>())
                        {
                            if (sprite != null && sprite.rect.height > 0f)
                            {
                                return sprite.rect.width / sprite.rect.height;
                            }
                        }
                    }
                }

                return 0.5f;
            }
        }
    }
}
