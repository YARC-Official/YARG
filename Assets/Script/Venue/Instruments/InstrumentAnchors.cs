using UnityEngine;
using YARG.Venue.Characters;

#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
#endif

namespace YARG.Venue.Instruments
{
    public enum InstrumentMountKind
    {
        // Guitar, Bass, Keytar: mounted to UpperChest/Spine via MultiParentConstraint
        HandheldTorso,
        // Vocals microphone: mounted to RightHand
        HandheldHand,
        // Drum kit, keyboard stand: lives in the venue and the character adapts to it
        StageFixed
    }

    /// <summary>
    /// Marker-only base component for instrument prefabs. Holds no animation logic; IK drivers read
    /// only from these fields so custom instruments can be swapped in later.
    /// </summary>
    public abstract class InstrumentAnchors : MonoBehaviour
    {
        public VenueCharacter.CharacterType Role;
        public InstrumentMountKind          MountKind;

        [Tooltip("Contact point on this prefab: the back (torso-facing) surface of the instrument body for " +
                 "HandheldTorso, the grip for HandheldHand, or the venue slot for StageFixed. The runtime aligns this " +
                 "marker - not the prefab root - to the character's front-of-torso mount point.")]
        public Transform MountPoint;

#if UNITY_EDITOR
        [ContextMenu("Export Instrument")]
        public void ExportInstrument()
        {
            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(this);
            if (string.IsNullOrEmpty(prefabPath))
            {
                prefabPath = AssetDatabase.GetAssetPath(this);
            }

            if (string.IsNullOrEmpty(prefabPath) ||
                !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("Export Instrument: '" + name +
                               "' is not part of a saved prefab asset. Save it as a prefab first.", this);
                return;
            }

            // The export window lives in the editor assembly, which this runtime assembly cannot reference.
            Type windowType = Type.GetType("YARG.Editor.InstrumentAnchors.InstrumentExportWindow, " +
                                           "Assembly-CSharp-Editor");
            MethodInfo show = windowType?.GetMethod("ShowWindowForPrefab",
                BindingFlags.Public | BindingFlags.Static);

            if (show == null)
            {
                Debug.LogError("Export Instrument: the instrument export window could not be found.", this);
                return;
            }

            show.Invoke(null, new object[] { prefabPath });
        }
#endif
    }
}
