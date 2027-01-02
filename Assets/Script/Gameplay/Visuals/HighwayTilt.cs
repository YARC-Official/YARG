using UnityEngine;

namespace YARG.Gameplay.Visuals
{
    public static class HighwayTilt
    {
        private static readonly int _ignoreHighwayTilt = Shader.PropertyToID("_YargIgnoreHighwayTilt");

        public static void Ignore(Renderer renderer)
        {
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetFloat(_ignoreHighwayTilt, 1f);
            renderer.SetPropertyBlock(properties);
        }
    }
}
