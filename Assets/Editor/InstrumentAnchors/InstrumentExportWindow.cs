using UnityEditor;
using UnityEngine;
using YARG.Helpers;
using YARG.Venue.Instruments;
using InstrumentAnchorsComponent = YARG.Venue.Instruments.InstrumentAnchors;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Metadata entry point for a .yarginst export. Resolves the instrument subtree through
    /// <see cref="BackgroundHelper.TryResolveInstrumentRoot"/> and forwards the export to
    /// <see cref="BackgroundHelper.ExportInstrument"/>.
    /// </summary>
    public sealed class InstrumentExportWindow : ContentExportWindow
    {
        private const string PREF_PREFIX = "instrument_export_";

        // Shipped reference instruments: |MountPoint - Fret1| of Default Guitar, Default Bass and JohnnysAxe
        private const float REFERENCE_MOUNT_TO_FRET_ONE_MIN = 0.470f;
        private const float REFERENCE_MOUNT_TO_FRET_ONE_MAX = 0.701f;

        // Gross outliers only: Plan 06 owns the geometry-normalisation decision
        private const float OUTLIER_TOLERANCE = 0.2f;

        /// <summary>
        /// Opens the window for a saved prefab asset. Called from the <c>InstrumentAnchors</c> context menu, which
        /// cannot reference this editor assembly directly.
        /// </summary>
        public static void ShowWindowForPrefab(string prefabAssetPath)
        {
            var window = GetWindow<InstrumentExportWindow>("Export Instrument");
            window.ShowForPrefab(prefabAssetPath);
        }

        [MenuItem("YARG/Tools/Export Instrument")]
        private static void ExportSelectedInstrument()
        {
            var selected = Selection.activeGameObject;
            if (selected == null)
            {
                Debug.LogError("Export Instrument: select an instrument prefab or an instance of one first.");
                return;
            }

            ShowWindowForPrefab(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(selected));
        }

        protected override string Title => "Export Instrument";
        protected override string Kind => "Instrument Package";

        protected override string HelpText =>
            "Exports the instrument subtree as a .yarginst package. A wrapper prefab is accepted when it " +
            "contains exactly one instrument. Export always uses the saved prefab asset.";

        protected override string CandidateLabel => "Instrument Prefab";
        protected override string PrefPrefix => PREF_PREFIX;
        protected override string Extension => "yarginst";
        protected override string DefaultFileName => "instrument";

        protected override bool TryResolve(GameObject candidate, out GameObject root, out string error)
        {
            return BackgroundHelper.TryResolveInstrumentRoot(candidate, out root, out error);
        }

        protected override void DrawDetails()
        {
            var anchors = Root.GetComponent<InstrumentAnchorsComponent>();
            if (anchors == null)
            {
                return;
            }

            EditorGUILayout.LabelField("Role", anchors.Role.ToString());

            if (anchors is not GuitarInstrumentAnchors guitar)
            {
                return;
            }

            string warning = GetAdvisory(guitar);
            if (warning != null)
            {
                EditorGUILayout.HelpBox(warning, MessageType.Warning);
            }
        }

        protected override void Write(string path, bool currentPlatformOnly)
        {
            if (Root.GetComponent<GuitarInstrumentAnchors>() is { } guitar &&
                GetAdvisory(guitar) is { } warning)
            {
                Debug.LogWarning("Export Instrument: " + warning, Root);
            }

            BackgroundHelper.ExportInstrument(Root, path, ContentName, ContentAuthor, ContentDescription,
                currentPlatformOnly);
        }

        /// <summary>
        /// Advisory geometry warnings: an unauthored <see cref="GuitarInstrumentAnchors.ReferenceTorsoHeight"/> and a
        /// mount-to-fret-1 distance outside the shipped reference spread. Neither blocks the export.
        /// </summary>
        private static string GetAdvisory(GuitarInstrumentAnchors guitar)
        {
            if (guitar.ReferenceTorsoHeight <= 0f)
            {
                return "ReferenceTorsoHeight is not set, so the runtime uses the shipped " +
                    $"{GuitarInstrumentAnchors.DefaultReferenceTorsoHeight:0.##} m reference torso.";
            }

            if (guitar.MountPoint == null || guitar.Fret1 == null)
            {
                return null;
            }

            float distance = Vector3.Distance(guitar.MountPoint.position, guitar.Fret1.position);
            float min = REFERENCE_MOUNT_TO_FRET_ONE_MIN * (1f - OUTLIER_TOLERANCE);
            float max = REFERENCE_MOUNT_TO_FRET_ONE_MAX * (1f + OUTLIER_TOLERANCE);

            if (distance < min || distance > max)
            {
                return $"MountPoint to Fret1 is {distance:0.###} m, outside the shipped reference spread " +
                    $"({REFERENCE_MOUNT_TO_FRET_ONE_MIN:0.###}-{REFERENCE_MOUNT_TO_FRET_ONE_MAX:0.###} m). " +
                    "The runtime reach correction will compensate on smaller characters.";
            }

            return null;
        }
    }
}
