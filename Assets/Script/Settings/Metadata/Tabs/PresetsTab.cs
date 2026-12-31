using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Career;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Menu;
using YARG.Menu.Navigation;
using YARG.Menu.Settings;
using YARG.Settings.Customization;
using Object = UnityEngine.Object;

namespace YARG.Settings.Metadata
{
    public class PresetsTab : Tab
    {
        // Prefabs needed for this tab type
        private static GameObject _presetTypeDropdown;
        private static GameObject _presetDropdown;
        private static GameObject _presetActions;
        private static GameObject _presetDefaultText;

        // We essentially need to create sub-tabs for each preset
        private static readonly List<PresetSubTab> _presetTabs = new()
        {
            new PresetSubTab<CameraPreset>(
                CustomContentManager.CameraSettings,
                new TrackPreviewBuilder(),
                true),

            new PresetSubTab<ColorProfile>(
                CustomContentManager.ColorProfiles,
                new TrackPreviewBuilder(),
                false),

            new PresetSubTab<EnginePreset>(
                CustomContentManager.EnginePresets,
                new TrackPreviewBuilder(forceShowHitWindow: true),
                true),

            new PresetSubTab<HighwayPreset>(
                CustomContentManager.HighwayPresets,
                new TrackPreviewBuilder(false, true, true),
                false),

            new PresetSubTab<RockMeterPreset>(
                CustomContentManager.RockMeterPresets,
                null,
                true),

            new CareerPresetSubTab(
                CustomContentManager.Careers,
                null, // TODO: Make a different kind of preview for these
                true)
        };

        private static readonly Dictionary<Type, BasePreset> _lastSelectedPresetOfType = new();
        private static readonly Dictionary<string, string> _ignoredPathContents = new();

        private PresetSubTab CurrentSubTab => _presetTabs
            .FirstOrDefault(i => i.CustomContent == SelectedContent);

        public bool IsCareerPresetSelected => CurrentSubTab is CareerPresetSubTab;

        public void ClearCareerEditor()
        {
            if (CurrentSubTab is CareerPresetSubTab careerSubTab)
            {
                careerSubTab.ClearEditor();
            }
        }

        private CustomContent _selectedContent;
        public CustomContent SelectedContent
        {
            get => _selectedContent;
            set
            {
                _selectedContent = value;
                ResetSelectedPreset();
            }
        }

        private Guid _selectedPresetId;
        public BasePreset SelectedPreset
        {
            get => SelectedContent.GetBasePresetById(_selectedPresetId);
            set
            {
                _selectedPresetId = value.Id;
                _lastSelectedPresetOfType[value.GetType()] = value;
            }
        }

        private FileSystemWatcher _watcher;

        public PresetsTab(string name, string icon = "Generic") : base(name, icon)
        {
            SelectedContent = _presetTabs.First().CustomContent;
            ResetSelectedPreset();
        }

        public void ResetSelectedPreset()
        {
            // Get the preferred preset
            SelectedPreset = GetLastSelectedBasePreset(SelectedContent);
        }

        public override void OnTabEnter()
        {
            _ignoredPathContents.Clear();

            _watcher = new FileSystemWatcher(CustomContentManager.CustomizationDirectory, "*.json")
            {
                EnableRaisingEvents = true,
                IncludeSubdirectories = true
            };

            // This is async, so we must queue an action for the main thread
            _watcher.Changed += (_, args) =>
            {
                YargLogger.LogDebug("Preset change detected!");

                // Queue the reload on the main thread
                UnityMainThreadCallback.QueueEvent(() =>
                {
                    OnPresetChanged(args.FullPath);
                });
            };
        }

        private void OnPresetChanged(string path)
        {
            if (IsIgnoredPathUpdate(path))
            {
                YargLogger.LogDebug("Ignored preset change.");
                return;
            }

            // Find which custom content container uses the directory of the preset
            foreach (var content in CustomContentManager.CustomContentContainers)
            {
                if (content.FullContentDirectory != Directory.GetParent(path)?.FullName) continue;

                // Reload it
                content.ReloadPresetAtPath(path);

                // If the settings menu is open, and in the preset tab, also reload that
                if (SettingsMenu.Instance.gameObject.activeSelf &&
                    SettingsMenu.Instance.CurrentTab is PresetsTab)
                {
                    if (File.Exists(path))
                    {
                        // Reload the selected preset, otherwise the _lastSelectedPresetOfType
                        // will be pointing to the old reference (before the change)
                        SelectedPreset = SelectedPreset;
                    }

                    SettingsMenu.Instance.Refresh();
                }

                RecordIgnoredPathContents(path);
                break;
            }
        }

        public override void OnTabExit()
        {
            _watcher?.Dispose();
            _watcher = null;
        }

        public override bool HasPreview => CurrentSubTab?.HasPreview == true;

        public override void BuildSettingTab(Transform settingContainer, NavigationGroup navGroup)
        {
            if (_presetTypeDropdown == null)
            {
                _presetTypeDropdown = Addressables
                    .LoadAssetAsync<GameObject>("SettingTab/PresetTypeDropdown")
                    .WaitForCompletion();
            }
            if (_presetDropdown == null)
            {
                 _presetDropdown = Addressables
                    .LoadAssetAsync<GameObject>("SettingTab/PresetDropdown")
                    .WaitForCompletion();
            }
            if (_presetActions == null)
            {
                 _presetActions = Addressables
                    .LoadAssetAsync<GameObject>("SettingTab/PresetActions")
                    .WaitForCompletion();
            }
            if (_presetDefaultText == null)
            {
                 _presetDefaultText = Addressables
                    .LoadAssetAsync<GameObject>("SettingTab/PresetDefaultText")
                    .WaitForCompletion();
            }

            // Try to get the preset, and if unsuccessful, load the default one instead
            var preset = SelectedPreset;
            if (preset is null)
            {
                ResetSelectedPreset();
                preset = SelectedPreset;
            }

            // Create the preset type dropdown
            var typeDropdown = Object.Instantiate(_presetTypeDropdown, settingContainer);
            typeDropdown.GetComponent<PresetTypeDropdown>().Initialize(this,
                _presetTabs.Select(i => i.CustomContent).ToArray());

            // Create the preset dropdown
            var dropdown = Object.Instantiate(_presetDropdown, settingContainer);
            dropdown.GetComponent<PresetDropdown>().Initialize(this);

            // Create the preset actions
            var actions = Object.Instantiate(_presetActions, settingContainer);
            actions.GetComponent<PresetActions>().Initialize(this);

            // Controller navigation for the rows above (they were mouse-only).
            // Confirm on a dropdown row opens the actual TMP list and navigates
            // it (see RuntimeNavigatable.OpenDropdownList); the action buttons
            // confirm as clicks. All registered before the sub-tab's fields so
            // the nav order matches the visual order.
            navGroup.AddNavigatable(RuntimeNavigatable.Attach(typeDropdown,
                () => RuntimeNavigatable.OpenDropdownList(
                    typeDropdown.GetComponentInChildren<TMP_Dropdown>())));
            navGroup.AddNavigatable(RuntimeNavigatable.Attach(dropdown,
                () => RuntimeNavigatable.OpenDropdownList(
                    dropdown.GetComponentInChildren<TMP_Dropdown>())));
            foreach (var actionButton in actions.GetComponentsInChildren<ColoredButton>())
            {
                var button = actionButton;
                navGroup.AddNavigatable(RuntimeNavigatable.Attach(button.gameObject,
                    () => button.OnClick.Invoke()));
            }

            // Get the tab for the selected custom content type
            var tab = CurrentSubTab;
            if (tab is null) return;

            if (preset is null)
            {
                Object.Instantiate(_presetDefaultText, settingContainer);
            }
            else
            {
                tab.SetPresetReference(SelectedPreset);
                tab.ReadOnlyFields = preset.DefaultPreset;
                if (preset.DefaultPreset)
                {
                    // Keep the default-preset notice above its read-only fields.
                    Object.Instantiate(_presetDefaultText, settingContainer);
                }
                tab.BuildSettingTab(settingContainer, navGroup);
            }
        }

        public override async UniTask BuildPreviewWorld(Transform worldContainer)
        {
            var tab = CurrentSubTab;
            if (tab is null) return;

            await tab.BuildPreviewWorld(worldContainer);
        }

        public override async UniTask BuildPreviewUI(Transform uiContainer)
        {
            var tab = CurrentSubTab;
            if (tab is null) return;

            await tab.BuildPreviewUI(uiContainer);
        }

        public override void OnSettingChanged()
        {
            CurrentSubTab?.OnSettingChanged();
        }

        public override void OnSettingSelected(string unlocalizedName)
        {
            CurrentSubTab?.OnSettingSelected(unlocalizedName);
        }

        private static BasePreset GetLastSelectedBasePreset(CustomContent customContent)
        {
            // We need to get the type of the preset, so without reflection, this is the easiest way
            var defaultPreset = customContent.DefaultBasePresets[0];
            var lastPreset = _lastSelectedPresetOfType.GetValueOrDefault(defaultPreset.GetType());

            if (lastPreset is null)
            {
                return defaultPreset;
            }

            if (!customContent.HasPresetId(lastPreset.Id))
            {
                // Prevent an unadded preset from becoming the last selected one
                _lastSelectedPresetOfType.Remove(defaultPreset.GetType());

                return defaultPreset;
            }

            return lastPreset;
        }

        public static T GetLastSelectedPreset<T>(CustomContent<T> customContent) where T : BasePreset
        {
            return (T) GetLastSelectedBasePreset(customContent);
        }

        public static void IgnorePathUpdate(string path, string contents)
        {
            _ignoredPathContents[path] = contents;
        }

        private static bool IsIgnoredPathUpdate(string path)
        {
            if (!_ignoredPathContents.TryGetValue(path, out var contents))
            {
                return false;
            }

            if (contents == null)
            {
                return !File.Exists(path);
            }

            try
            {
                string currentContents = File.ReadAllText(path);
                return string.Equals(currentContents, contents, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void RecordIgnoredPathContents(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    _ignoredPathContents[path] = null;
                    return;
                }

                _ignoredPathContents[path] = File.ReadAllText(path);
            }
            catch (Exception)
            {
                _ignoredPathContents.Remove(path);
            }
        }
    }
}
