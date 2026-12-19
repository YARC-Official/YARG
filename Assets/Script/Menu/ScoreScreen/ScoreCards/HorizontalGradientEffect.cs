using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.ScoreScreen
{
    /// <summary>
    /// Fades a graphic from one color to another across its width, including alpha. It blends by
    /// each vertex's position instead of using a gradient texture, so it works on sliced images
    /// without distorting their rounded corners.
    /// </summary>
    [RequireComponent(typeof(Graphic))]
    public class HorizontalGradientEffect : BaseMeshEffect
    {
        private Color _left = Color.white;
        private Color _right = Color.white;

        public void SetColors(Color left, Color right)
        {
            _left = left;
            _right = right;

            if (graphic != null)
            {
                graphic.SetVerticesDirty();
            }
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0)
            {
                return;
            }

            var rect = graphic.rectTransform.rect;
            var vertex = new UIVertex();
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);

                float t = Mathf.InverseLerp(rect.xMin, rect.xMax, vertex.position.x);
                vertex.color = (Color) vertex.color * Color.Lerp(_left, _right, t);
                vh.SetUIVertex(vertex, i);
            }
        }
    }
}
