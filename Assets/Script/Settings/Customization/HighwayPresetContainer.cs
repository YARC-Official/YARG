using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using YARG.Core.Game;
using YARG.Core.Logging;

namespace YARG.Settings.Customization
{
    public class HighwayPresetContainer : CustomContent<HighwayPreset>
    {
        protected override string ContentDirectory => "highwayPresets";

        public override string PresetTypeStringName => "HighwayPreset";

        public override IReadOnlyList<HighwayPreset> DefaultPresets => HighwayPreset.Defaults;

        public override BasePreset CopyPreset(BasePreset source, BasePreset copy)
        {
            var newPreset = (HighwayPreset) base.CopyPreset(source, copy);

            if (source is not HighwayPreset sourcePreset || copy is not HighwayPreset destinationPreset)
            {
                return newPreset;
            }

            var oldPath = sourcePreset.GetExtraContentFolder();
            var newPath = newPreset.GetExtraContentFolder();

            if (oldPath != null && Directory.Exists(oldPath) && newPath != null && !oldPath.Equals(newPath))
            {
                CopyAdditionalFiles(oldPath, newPath);
            }

            return newPreset;
        }

        public override void DeletePreset(BasePreset preset)
        {
            if (preset is not HighwayPreset highwayPreset)
            {
                base.DeletePreset(preset);
                return;
            }

            var extraContentFolder = highwayPreset.GetExtraContentFolder();

            if (extraContentFolder != null && Directory.Exists(extraContentFolder))
            {
                Directory.Delete(extraContentFolder, true);
            }

            base.DeletePreset(preset);
        }

        public override void RenamePreset(BasePreset preset, string name)
        {
            // This is a little weird because the existing code deletes the original and renames it
            if (preset is not HighwayPreset highwayPreset)
            {
                return;
            }

            // Rename the original extra files folder to a temp name
            var extraContentFolder = highwayPreset.GetExtraContentFolder();

            if (extraContentFolder == null || !Directory.Exists(extraContentFolder))
            {
                base.RenamePreset(preset, name);
                return;
            }

            var tempExtraContentFolder = Path.Join(FullContentDirectory, Path.GetRandomFileName());
            Directory.Move(extraContentFolder, tempExtraContentFolder);

            base.RenamePreset(preset, name);

            // Now that preset has been renamed, it should have a valid path again, so move the extra files to the new folder
            extraContentFolder = highwayPreset.GetExtraContentFolder();
            if (extraContentFolder == null)
            {
                YargLogger.LogFormatError("Failed to get extra content folder after renaming preset. Files were left in: {0}", tempExtraContentFolder);
                return;
            }

            Directory.Move(tempExtraContentFolder, extraContentFolder);

            // Rewrite background and side texture FileInfos to match new path
            if (highwayPreset.BackgroundImage != null)
            {
                highwayPreset.BackgroundImage = new FileInfo(Path.Join(extraContentFolder, "background.png"));
            }

            if (highwayPreset.SideImage != null)
            {
                highwayPreset.SideImage = new FileInfo(Path.Join(extraContentFolder, "side.png"));
            }
        }

        protected override void AddAdditionalFilesToExport(BasePreset preset, ZipArchive archive)
        {
            base.AddAdditionalFilesToExport(preset, archive);
            var highwayPreset = (HighwayPreset) preset;
            var contentFolder = preset.GetExtraContentFolder();
            if (contentFolder == null)
            {
                return;
            }

            if (highwayPreset.BackgroundImage != null)
            {
                var backgroundPath = Path.Combine(contentFolder, "background.png");
                if (File.Exists(backgroundPath))
                {
                    archive.CreateEntryFromFile(backgroundPath, "background.png");
                }
            }

            if (highwayPreset.SideImage != null)
            {
                var sidePath = Path.Combine(contentFolder, "side.png");
                if (File.Exists(sidePath))
                {
                    archive.CreateEntryFromFile(sidePath, "side.png");
                }
            }
        }

        protected override void SaveAdditionalFilesFromExport(ZipArchive archive, HighwayPreset preset)
        {
            ZipArchiveEntry baseEntry = null;
            ZipArchiveEntry sideEntry = null;

            if (preset.BackgroundImage == null && preset.SideImage == null)
            {
                return;
            }

            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith("background.png"))
                {
                    baseEntry = entry;
                }

                if (entry.FullName.EndsWith("side.png"))
                {
                    sideEntry = entry;
                }
            }

            if (baseEntry == null && sideEntry == null)
            {
                return;
            }

            // Get the filename of this preset
            var filename = GetFileNameForPreset(preset);
            // We actually want the base name without extension
            var baseName = Path.GetFileNameWithoutExtension(filename);
            // Create a folder for the images if it doesn't already exist
            var imagePath = Path.Join(FullContentDirectory, baseName);
            Directory.CreateDirectory(imagePath);

            if (baseEntry != null && preset.BackgroundImage != null)
            {
                preset.BackgroundImage = ExtractImage(baseEntry, imagePath, "background.png");
            }

            if (sideEntry != null && preset.SideImage != null)
            {
                preset.SideImage = ExtractImage(sideEntry, imagePath, "side.png");
            }
        }

        private static FileInfo ExtractImage(ZipArchiveEntry entry, string imagePath, string fileName)
        {
            var destination = Path.Join(imagePath, fileName);
            entry.ExtractToFile(destination, true);
            return new FileInfo(destination);
        }
    }
}