using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Career
{
    /// <summary>
    /// Hands one layer of a fan its colour for the UI/Fan Overlay shader, in the vertices' second UV
    /// channel: the palette colour (sRGB) or a negative red for a layer drawn as painted, and how far
    /// back in the crowd the fan stands.
    /// </summary>
    [RequireComponent(typeof(Graphic))]
    public class CareerFanLayer : BaseMeshEffect
    {
        private Vector4 _data;

        public void Set(Color32? color, float depth)
        {
            var data = color is { } c
                ? new Vector4(c.r / 255f, c.g / 255f, c.b / 255f, depth)
                : new Vector4(-1f, 0f, 0f, depth);
            if (data == _data)
            {
                return;
            }

            _data = data;
            graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            var vertex = new UIVertex();
            for (var i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);
                vertex.uv1 = _data;
                vh.SetUIVertex(vertex, i);
            }
        }
    }
}
