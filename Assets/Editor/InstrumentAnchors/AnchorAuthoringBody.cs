using UnityEditor;
using UnityEngine;
using YARG.Venue.Instruments;
using Object = UnityEngine.Object;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Procedural ghost body the Edit Mode preview hangs the instrument on: a torso capsule, head, hips
    /// marker and arm stubs sized from the runtime's reference proportions, plus the mount anchor the
    /// default chest heuristic produces. It is a placement reference only - it poses nothing (that is the
    /// Play Mode preview's job) and every piece is generated, never saved.
    /// </summary>
    internal static class AnchorAuthoringBody
    {
        public const string BODY_NAME = "[AnchorAuthoring] Body";

        private const string HIPS_NAME        = "Hips";
        private const string MOUNT_ANCHOR_NAME = "MountAnchor";
        private const string WRIST_ANCHOR_NAME = "RightHandAnchor";

        // Mirrors the runtime reference proportions (ReferenceTorsoHeight 0.35, DefaultChestToMountOffset)
        private const float HIPS_HEIGHT         = 0.95f;
        private const float TORSO_HEIGHT        = 0.35f;
        private const float SHOULDER_HALF_WIDTH = 0.18f;
        private const float SHOULDER_Y_OFFSET   = 0.04f;
        private const float UPPER_ARM_LENGTH    = 0.275f;
        private const float FOREARM_LENGTH      = 0.230f;
        private const float TORSO_RADIUS        = 0.145f;
        private const float HEAD_RADIUS         = 0.11f;
        private const float ARM_DIAMETER        = 0.09f;

        /// <summary>Where the character's Hips bone sits - a stringed instrument's final runtime parent.</summary>
        public static Vector3 HipsPos => new Vector3(0f, HIPS_HEIGHT, 0f);

        public static Vector3 ChestPos => HipsPos + Vector3.up * TORSO_HEIGHT;

        /// <summary>Where the default chest mount puts the instrument's MountPoint (chest + runtime offset).</summary>
        public static Vector3 MountAnchorPos => ChestPos + GuitarInstrumentAnchors.DefaultChestToMountOffset;

        /// <summary>Where the mic grip heuristic ends up (right hand, arm hanging at rest).</summary>
        public static Vector3 RightWristPos => new Vector3(
            SHOULDER_HALF_WIDTH + 0.06f,
            ChestPos.y + SHOULDER_Y_OFFSET - UPPER_ARM_LENGTH - FOREARM_LENGTH,
            0.08f);

        public static GameObject Spawn(out Transform mountAnchor, out Transform wristAnchor)
        {
            var root = new GameObject(BODY_NAME) { hideFlags = HideFlags.DontSave };

            Primitive(PrimitiveType.Capsule, "Torso", root.transform,
                new Vector3(0f, (HIPS_HEIGHT + ChestPos.y) * 0.5f, 0f),
                Quaternion.identity,
                new Vector3(TORSO_RADIUS * 2f, 0.24f, TORSO_RADIUS * 2f));

            Primitive(PrimitiveType.Sphere, "Head", root.transform,
                new Vector3(0f, ChestPos.y + HEAD_RADIUS * 2f, 0f),
                Quaternion.identity,
                Vector3.one * (HEAD_RADIUS * 2f));

            var hips = Primitive(PrimitiveType.Sphere, HIPS_NAME, root.transform,
                HipsPos, Quaternion.identity, Vector3.one * 0.04f);

            SpawnArm(root.transform, isLeft: true);
            SpawnArm(root.transform, isLeft: false);

            mountAnchor = Anchor(root.transform, MOUNT_ANCHOR_NAME, MountAnchorPos, Quaternion.identity);
            // Tilted so a mic in its MountPoint frame points at where a face would be
            wristAnchor = Anchor(root.transform, WRIST_ANCHOR_NAME, RightWristPos,
                Quaternion.Euler(-50f, 0f, 0f));

            var labels = root.AddComponent<AnchorAuthoringBodyLabels>();
            labels.Hips = hips.transform;
            labels.MountAnchor = mountAnchor;

            return root;
        }

        private static void SpawnArm(Transform parent, bool isLeft)
        {
            float side = isLeft ? -1f : 1f;
            var shoulder = new Vector3(side * SHOULDER_HALF_WIDTH, ChestPos.y + SHOULDER_Y_OFFSET, 0f);
            var elbow = new Vector3(side * 0.215f, ChestPos.y + SHOULDER_Y_OFFSET - UPPER_ARM_LENGTH, 0.01f);
            var wrist = new Vector3(side * 0.245f, ChestPos.y + SHOULDER_Y_OFFSET - UPPER_ARM_LENGTH - FOREARM_LENGTH, 0.07f);

            Segment(parent, (isLeft ? "Left" : "Right") + "UpperArm", shoulder, elbow);
            Segment(parent, (isLeft ? "Left" : "Right") + "Forearm", elbow, wrist);
        }

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent,
            Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = localScale;
            go.hideFlags = HideFlags.DontSave;
            return go;
        }

        private static void Segment(Transform parent, string name, Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = (from + to) * 0.5f;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
            // The capsule primitive is 2 units tall at scale 1, so half the segment length per unit
            go.transform.localScale = new Vector3(ARM_DIAMETER, delta.magnitude * 0.5f, ARM_DIAMETER);
            go.hideFlags = HideFlags.DontSave;
        }

        private static Transform Anchor(Transform parent, string name, Vector3 localPosition, Quaternion localRotation)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            return go.transform;
        }
    }

    /// <summary>
    /// Labels for the generated ghost body. A component so the labels can only ever exist on the generated
    /// object, which is <c>DontSave</c>, so this never persists anywhere.
    /// </summary>
    internal sealed class AnchorAuthoringBodyLabels : MonoBehaviour
    {
        public Transform Hips;
        public Transform MountAnchor;
        public Transform InstrumentRoot;

        private void OnDrawGizmos()
        {
            if (Hips != null)
            {
                Gizmos.color = new Color(1f, 0.60f, 0.20f, 0.9f);
                Gizmos.DrawWireSphere(Hips.position, 0.02f);
                Handles.Label(Hips.position + Vector3.up * 0.07f,
                    "Hips - a stringed instrument's final runtime parent");
            }

            if (MountAnchor != null)
            {
                Gizmos.color = new Color(0.60f, 0.80f, 1f, 0.9f);
                Gizmos.DrawWireSphere(MountAnchor.position, 0.015f);
                Handles.Label(MountAnchor.position + Vector3.back * 0.06f + Vector3.up * 0.03f,
                    "MountAnchor (default chest mount)");
            }

            if (Hips != null && InstrumentRoot != null)
            {
                // Shows the parenting the runtime ends with: aligned at the chest, then handed to the hips
                Gizmos.color = new Color(0.60f, 0.80f, 1f, 0.4f);
                Gizmos.DrawLine(Hips.position, InstrumentRoot.position);
            }
        }
    }
}
