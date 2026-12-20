using UnityEditor;
using UnityEngine;
using YARG.Venue.Instruments;
using InstrumentAnchorsComponent = YARG.Venue.Instruments.InstrumentAnchors;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Scene View overlay for instrument anchor authoring: canonical hand frames, the fret ladder the driver actually
    /// samples, the strum arc, the elbow poles and the mount. Read-only - the author moves the markers with Unity's own
    /// transform tools, so no handles live here. Every overlay guards its markers, because a prefab mid-scaffold has
    /// unassigned fields.
    /// </summary>
    public static class AnchorAuthoringGizmos
    {
        private const float FRAME_LENGTH     = 0.12f; // metres
        private const float TICK_HALF_WIDTH  = 0.012f;
        private const float HINT_RADIUS      = 0.012f;
        private const float MOUNT_RAY_LENGTH = 0.10f;
        private const int   FRET_COUNT       = 20;

        // Hand proxy: a palm slab plus finger stubs drawn in the marker's canonical frame, so a rotation is
        // judged by looking at it (fingers crossing the board, palm onto the strings) instead of reading dots.
        // The slab's far edge IS the knuckle line: the driver puts the wrist so that the knuckles land at
        // anchor + ReferencePalmLength, so the slab is always drawn at the anchors' own reference. Never at a
        // separate constant - a longer slab than the reference makes the author place the markers too far back.
        private const float PROXY_PALM_WIDTH  = 0.08f;
        private const float PROXY_FINGER_LENGTH = 0.06f;

        private static readonly Color AXIS_X_COLOR   = new Color(0.95f, 0.25f, 0.25f, 1f);
        private static readonly Color AXIS_Y_COLOR   = new Color(0.25f, 0.95f, 0.35f, 1f);
        private static readonly Color AXIS_Z_COLOR   = new Color(0.30f, 0.45f, 1f, 1f);
        private static readonly Color LADDER_COLOR   = new Color(1f, 0.80f, 0.20f, 0.80f);
        private static readonly Color STRUM_COLOR    = new Color(0.35f, 0.95f, 0.60f, 0.90f);
        private static readonly Color HINT_COLOR     = new Color(1f, 0.75f, 0.20f, 0.90f);
        private static readonly Color MOUNT_COLOR    = new Color(1f, 0.60f, 0.20f, 0.90f);
        private static readonly Color HAND_COLOR     = new Color(0.40f, 0.85f, 1.00f, 0.90f);

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawGuitarAnchors(GuitarInstrumentAnchors anchors, GizmoType gizmoType)
        {
            if (anchors == null)
            {
                return;
            }

            DrawCanonicalFrames(anchors);
            DrawFretLadder(anchors);
            DrawStrumArc(anchors);
            DrawElbowHints(anchors);
            DrawMount(anchors);

            // The one readout that belongs next to the instrument rather than in the panel
            if (anchors.Fret1 != null && anchors.Fret20 != null)
            {
                float neckUp = Mathf.Asin(Mathf.Clamp(
                    (anchors.Fret1.position - anchors.Fret20.position).normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                Handles.Label(anchors.Fret1.position + Vector3.up * 0.04f, $"fret1 (neck up {neckUp:0.0} deg)");
            }
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawMountOnly(InstrumentAnchorsComponent anchors, GizmoType gizmoType)
        {
            // Guitar anchors get the full overlay from the drawer above
            if (anchors == null || anchors is GuitarInstrumentAnchors)
            {
                return;
            }

            DrawMount(anchors);
        }

        private static void DrawCanonicalFrames(GuitarInstrumentAnchors anchors)
        {
            DrawFrame(anchors.Fret1, "Fret1");
            DrawFrame(anchors.Fret20, "Fret20");
            DrawFrame(anchors.StrumTarget, "Strum");

            float palmLength = anchors.EffectiveReferencePalmLength;
            DrawHandProxy(anchors.Fret1, palmLength);
            DrawHandProxy(anchors.Fret20, palmLength);
            DrawHandProxy(anchors.StrumTarget, palmLength);
        }

        /// <summary>
        /// A palm slab and finger stubs in the marker's own canonical frame (+Z fingers, -Y palm, +Y dorsal).
        /// This is what "correct rotation" looks like: the slab should wrap the neck and the stubs should run
        /// across the frets (or along the strings at the strum target).
        /// </summary>
        private static void DrawHandProxy(Transform marker, float palmLength)
        {
            if (marker == null)
            {
                return;
            }

            Gizmos.color = HAND_COLOR;
            var previous = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(marker.position, marker.rotation, Vector3.one);

            // Palm slab sits just behind the knuckle line, on the palm side (-Y) of the wrist origin
            Gizmos.DrawWireCube(
                new Vector3(0f, -0.010f, palmLength * 0.5f),
                new Vector3(PROXY_PALM_WIDTH, 0.025f, palmLength));

            for (int finger = 0; finger < 4; finger++)
            {
                float x = -PROXY_PALM_WIDTH * 0.375f + finger * PROXY_PALM_WIDTH * 0.25f;
                Gizmos.DrawLine(
                    new Vector3(x, -0.005f, palmLength),
                    new Vector3(x, -0.005f, palmLength + PROXY_FINGER_LENGTH));
            }

            // Thumb stub, off the near side of the palm
            Gizmos.DrawLine(
                new Vector3(PROXY_PALM_WIDTH * 0.5f, -0.010f, 0.02f),
                new Vector3(PROXY_PALM_WIDTH * 0.85f, -0.010f, 0.05f));

            Gizmos.matrix = previous;
        }

        private static void DrawFrame(Transform marker, string label)
        {
            if (marker == null)
            {
                return;
            }

            Vector3 origin = marker.position;
            DrawAxis(origin, marker.right * FRAME_LENGTH, AXIS_X_COLOR);
            DrawAxis(origin, marker.up * FRAME_LENGTH, AXIS_Y_COLOR);
            DrawAxis(origin, marker.forward * FRAME_LENGTH, AXIS_Z_COLOR);
            Handles.Label(origin + marker.up * FRAME_LENGTH, label);
        }

        private static void DrawAxis(Vector3 origin, Vector3 axis, Color color)
        {
            Gizmos.color = color;
            Gizmos.DrawLine(origin, origin + axis);
            Gizmos.DrawWireSphere(origin + axis, 0.004f);
        }

        private static void DrawFretLadder(GuitarInstrumentAnchors anchors)
        {
            if (anchors.Fret1 == null || anchors.Fret20 == null)
            {
                return;
            }

            Gizmos.color = LADDER_COLOR;
            for (int fret = 1; fret <= FRET_COUNT; fret++)
            {
                // The driver's own spacing, so the ladder cannot disagree with where the hand is driven
                anchors.EvaluateFret(fret, out var position, out var rotation);
                Vector3 across = rotation * Vector3.right * TICK_HALF_WIDTH;
                Gizmos.DrawLine(position - across, position + across);
            }
        }

        private static void DrawStrumArc(GuitarInstrumentAnchors anchors)
        {
            var strum = anchors.StrumTarget;
            if (strum == null)
            {
                return;
            }

            Gizmos.color = STRUM_COLOR;
            Vector3 sweep = strum.right * anchors.StrumArcAmplitude;
            Vector3 center = strum.position;
            Gizmos.DrawLine(center - sweep, center + sweep);

            // +X is the down-strum direction (GuitarIKDriver sweeps along it), so the arrow points that way
            Vector3 tip = center + sweep;
            Vector3 barb = sweep * 0.4f;
            Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(150f, strum.up) * barb);
            Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(-150f, strum.up) * barb);
        }

        private static void DrawElbowHints(GuitarInstrumentAnchors anchors)
        {
            var leftHint = anchors.LeftElbowHint;
            var rightHint = anchors.RightElbowHint;

            Gizmos.color = HINT_COLOR;
            DrawHint(leftHint, anchors.Fret1 != null ? anchors.Fret1.position : anchors.transform.position);
            DrawHint(rightHint, anchors.StrumTarget != null ? anchors.StrumTarget.position : anchors.transform.position);
        }

        private static void DrawHint(Transform hint, Vector3 handTarget)
        {
            if (hint == null)
            {
                return;
            }

            // Only the direction from the hand target matters to the solver; the distance away is arbitrary
            Gizmos.DrawWireSphere(hint.position, HINT_RADIUS);
            Gizmos.DrawLine(handTarget, hint.position);
        }

        private static void DrawMount(InstrumentAnchorsComponent anchors)
        {
            var mount = anchors.MountPoint;
            if (mount == null)
            {
                return;
            }

            Gizmos.color = MOUNT_COLOR;
            Gizmos.DrawWireSphere(mount.position, HINT_RADIUS);
            // The instrument's -Z is toward the headstock: the ray shows which way the body faces away from the torso
            Gizmos.DrawLine(mount.position, mount.position - mount.forward * MOUNT_RAY_LENGTH);
            Handles.Label(mount.position - mount.forward * MOUNT_RAY_LENGTH, "MountPoint");
        }
    }
}
