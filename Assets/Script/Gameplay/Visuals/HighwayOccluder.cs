using UnityEngine;
using UnityEngine.Rendering;
using YARG.Core.Logging;
using YARG.Gameplay.Player;

namespace YARG.Gameplay.Visuals
{
    public class HighwayOccluder : MonoBehaviour
    {
        private const float HALF_WIDTH = TrackPlayer.TRACK_WIDTH / 2f + 0.05f;

        private const float START_Z = TrackPlayer.STRIKE_LINE_POS - 2f;

        private const float END_Z = TrackPlayer.STRIKE_LINE_POS + 3f;

        private const int WIDTH_SEGMENTS = 16;

        private Mesh _mesh;
        private Material _material;

        public static HighwayOccluder Create(TrackPlayer trackPlayer)
        {
            var shader = Shader.Find("HighwaysOccluder");
            if (shader == null)
            {
                YargLogger.LogError("Failed to find shader HighwaysOccluder");
                return null;
            }

            var occluderObject = new GameObject("Highway Occluder")
            {
                layer = LayerMask.NameToLayer("FadeExclude")
            };
            occluderObject.transform.SetParent(trackPlayer.transform, false);

            var occluder = occluderObject.AddComponent<HighwayOccluder>();
            occluder.Build(shader);
            return occluder;
        }

        private void Build(Shader shader)
        {
            _mesh = new Mesh { name = "Highway Occluder" };

            var vertices = new Vector3[(WIDTH_SEGMENTS + 1) * 2];
            var triangles = new int[WIDTH_SEGMENTS * 6];
            for (int i = 0; i <= WIDTH_SEGMENTS; i++)
            {
                float x = Mathf.Lerp(-HALF_WIDTH, HALF_WIDTH, (float) i / WIDTH_SEGMENTS);
                vertices[i * 2] = new Vector3(x, 0f, START_Z);
                vertices[i * 2 + 1] = new Vector3(x, 0f, END_Z);

                if (i < WIDTH_SEGMENTS)
                {
                    int t = i * 6;
                    int v = i * 2;
                    triangles[t] = v;
                    triangles[t + 1] = v + 1;
                    triangles[t + 2] = v + 2;
                    triangles[t + 3] = v + 2;
                    triangles[t + 4] = v + 1;
                    triangles[t + 5] = v + 3;
                }
            }

            _mesh.vertices = vertices;
            _mesh.triangles = triangles;
            _mesh.RecalculateBounds();

            _material = new Material(shader);

            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var meshRenderer = gameObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = _material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
        }

        private void OnDestroy()
        {
            Destroy(_mesh);
            Destroy(_material);
        }
    }
}
