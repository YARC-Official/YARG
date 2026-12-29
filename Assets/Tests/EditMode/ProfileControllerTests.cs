using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers how profiles keep their settings and controllers in the Profiles menu.
    /// </summary>
    public class ProfileControllerTests
    {
        private const string MENU_PREFAB = "Assets/Prefabs/Menu/ProfileList/ProfileListMenu.prefab";
        private const BindingFlags ANY = BindingFlags.Static | BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type InputSystemType = Production("UnityEngine.InputSystem.InputSystem");
        private static readonly Type InputManagerType = Production("YARG.Input.InputManager");
        private static readonly Type DeviceInfoType = Production("YARG.Input.PlayerDeviceInfo");
        private static readonly Type ContainerType = Production("YARG.Player.PlayerContainer");
        private static readonly Type ProfileViewType = Production("YARG.Menu.ProfileList.ProfileView");
        private static readonly Type CenterPaneType = Production("YARG.Menu.ProfileList.ProfileCenterPane");
        private static readonly Type ProfilesMenuType = Production("YARG.Menu.ProfileList.ProfilesMenu");
        private static readonly Type ToastManagerType = Production("YARG.Menu.Persistent.ToastManager");

        private readonly List<object> _devices = new();
        private readonly List<object> _players = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var player in _players)
            {
                PlayersByProfile.Remove(Property(player, "Profile"));
                Call(ContainerType, "UntrackPlaceholderPlayer", player);
                Call(player, "Dispose");
            }
            _players.Clear();

            foreach (var device in _devices)
            {
                Call(InputSystemType, "RemoveDevice", device);
            }
            _devices.Clear();
        }

        [Test]
        public void UnpluggingTwoIdenticalControllersRemovesBothAndRemembersBoth()
        {
            var deviceInfo = Activator.CreateInstance(DeviceInfoType, new YargProfile());
            var controllers = new[] { AddGamepad(), AddGamepad() };
            foreach (var controller in controllers)
            {
                Call(deviceInfo, "AddController", controller);
            }

            foreach (var controller in controllers)
            {
                Call(deviceInfo, "OnControllerRemoved", controller);
            }

            Assert.That(Controllers(deviceInfo), Is.Empty);
            Assert.That(SavedControllerCount(deviceInfo), Is.EqualTo(2));
        }

        [Test]
        public void DisconnectingAProfileRemembersBothIdenticalControllers()
        {
            var deviceInfo = Activator.CreateInstance(DeviceInfoType, new YargProfile());
            Call(deviceInfo, "AddController", AddGamepad());
            Call(deviceInfo, "AddController", AddGamepad());

            Call(deviceInfo, "ReleaseControllers");

            Assert.That(Controllers(deviceInfo), Is.Empty);
            Assert.That(SavedControllerCount(deviceInfo), Is.EqualTo(2));
        }

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void ReturningToTheGameOnlyAddsControllersPluggedInWhileAway(bool pluggedInWhileAway, int expectedAdds)
        {
            var controller = AddGamepad();
            var waiting = Field(InputManagerType, "_disabledDevices").GetValue(null);
            var focusChanged = Field(InputManagerType, "_focusChanged");
            var deviceAdded = Field(InputManagerType, "DeviceAdded");
            var originalHandlers = deviceAdded.GetValue(null);
            var originalFocusChanged = focusChanged.GetValue(null);
            int adds = 0;
            Action<object> countAdd = _ => adds++;

            try
            {
                deviceAdded.SetValue(null, Delegate.CreateDelegate(deviceAdded.FieldType, countAdd.Target, countAdd.Method));
                focusChanged.SetValue(null, true);
                if (pluggedInWhileAway)
                {
                    Call(waiting, "Add", controller);
                }

                var changeType = Production("UnityEngine.InputSystem.InputDeviceChange");
                Call(InputManagerType, "OnDeviceChange", controller, Enum.Parse(changeType, "Enabled"));

                Assert.That(adds, Is.EqualTo(expectedAdds));
            }
            finally
            {
                Call(waiting, "Remove", controller);
                Call(Field(InputManagerType, "_seenDevices").GetValue(null), "Remove", controller);
                Call(Field(ToastManagerType, "_toastQueue").GetValue(null), "Clear");
                focusChanged.SetValue(null, originalFocusChanged);
                deviceAdded.SetValue(null, originalHandlers);
            }
        }

        [Test]
        public void ClosingTheControllerTypePromptLeavesTheControllerWithItsOwner()
        {
            var controller = AddGamepad();
            var owner = AddPlayer(GameMode.FiveFretGuitar);
            var newPlayer = AddPlayer(GameMode.FiveFretGuitar);
            Call(DeviceInfo(owner), "AddController", controller);

            bool assigned = AssignController(newPlayer, controller, chosenMode: null);

            Assert.That(assigned, Is.False);
            Assert.That(Controllers(DeviceInfo(owner)), Is.EqualTo(new[] { controller }));
            Assert.That(Controllers(DeviceInfo(newPlayer)), Is.Empty);
        }

        [Test]
        public void AnsweringTheControllerTypePromptMovesTheController()
        {
            var controller = AddGamepad();
            var owner = AddPlayer(GameMode.FiveFretGuitar);
            var newPlayer = AddPlayer(GameMode.FiveFretGuitar);
            Call(DeviceInfo(owner), "AddController", controller);

            bool assigned = AssignController(newPlayer, controller, chosenMode: "Gamepad");

            Assert.That(assigned, Is.True);
            Assert.That(Controllers(DeviceInfo(owner)), Is.Empty);
            Assert.That(Controllers(DeviceInfo(newPlayer)), Is.EqualTo(new[] { controller }));
        }

        [Test]
        public void AProfileWhoseColorProfileWasDeletedUsesTheDefaultColors()
        {
            var profile = new YargProfile { ColorProfile = Guid.NewGuid() };

            var colors = Call(ProfilesMenuType, "GetColorProfile", profile);

            Assert.That(colors, Is.SameAs(ColorProfile.Default));
        }

        [Test]
        public void ShowingAProfileDoesNotCountAsChangingItsInputMode()
        {
            var player = AddPlayer(GameMode.FourLaneDrums);
            var profile = (YargProfile) Property(player, "Profile");
            PlayersByProfile.Add(profile, player);
            var activePlayers = (IList) Field(ContainerType, "_players").GetValue(null);
            var menu = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(MENU_PREFAB));

            try
            {
                activePlayers.Add(player);
                var pane = menu.GetComponentInChildren(CenterPaneType, includeInactive: true);
                Call(pane, "Awake");
                var dropdown = Field(CenterPaneType, "_gameModeDropdown").GetValue(pane);
                var modeChanged = (UnityEngine.Events.UnityEvent<int>) Property(dropdown, "onValueChanged");
                int changes = 0;
                modeChanged.AddListener(_ => changes++);

                Call(pane, "UpdateCenterPane", profile, null);

                var catalog = Production("YARG.Menu.ProfileList.ProfileSettingsCatalog");
                var modes = (GameMode[]) Field(catalog, "GAME_MODES").GetValue(null);
                Assert.That(modes[(int) Property(dropdown, "value")], Is.EqualTo(GameMode.FourLaneDrums));
                Assert.That(changes, Is.Zero);
            }
            finally
            {
                activePlayers.Remove(player);
                Object.DestroyImmediate(menu);
            }
        }

        [Test]
        public void SwitchingProfilesRebuildsAllowedEnginesAndPreservesTheSelectedPreset()
        {
            var guitar = AddPlayer(GameMode.FiveFretGuitar);
            var drums = AddPlayer(GameMode.FourLaneDrums);
            var guitarist = (YargProfile) Property(guitar, "Profile");
            var drummer = (YargProfile) Property(drums, "Profile");
            guitarist.EnginePreset = EnginePreset.SoloTaps.Id;
            drummer.EnginePreset = EnginePreset.SoloTaps.Id;
            PlayersByProfile.Add(guitarist, guitar);
            PlayersByProfile.Add(drummer, drums);
            var activePlayers = (IList) Field(ContainerType, "_players").GetValue(null);
            var menu = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(MENU_PREFAB));

            try
            {
                activePlayers.Add(guitar);
                activePlayers.Add(drums);
                var pane = menu.GetComponentInChildren(CenterPaneType, includeInactive: true);
                Call(pane, "Awake");
                Call(pane, "UpdateCenterPane", guitarist, null);
                Assert.That(guitarist.EnginePreset, Is.EqualTo(EnginePreset.SoloTaps.Id));

                Call(pane, "UpdateCenterPane", drummer, null);
                Assert.That(drummer.EnginePreset, Is.Not.EqualTo(EnginePreset.SoloTaps.Id));

                Call(pane, "UpdateCenterPane", guitarist, null);
                Assert.That(guitarist.EnginePreset, Is.EqualTo(EnginePreset.SoloTaps.Id));
            }
            finally
            {
                activePlayers.Remove(guitar);
                activePlayers.Remove(drums);
                Object.DestroyImmediate(menu);
            }
        }

        [Test]
        public void SettingsVisualsReferenceTheirSharedRowBackground()
        {
            const string DIRECTORY = "Assets/Prefabs/Menu/Settings/Visuals";
            const string BACKGROUND = "Assets/Prefabs/Menu/Common/Even Background.prefab";
            var visualType = Production("YARG.Menu.Settings.Visuals.BaseSettingVisual");
            int checkedVisuals = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { DIRECTORY }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var visual = prefab.GetComponent(visualType);
                if (visual == null)
                    continue;

                var background = (GameObject) Field(visualType, "_evenBackground").GetValue(visual);
                Assert.That(background, Is.Not.Null, path);
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(background);
                Assert.That(AssetDatabase.GetAssetPath(source), Is.EqualTo(BACKGROUND), path);
                checkedVisuals++;
            }

            Assert.That(checkedVisuals, Is.Positive);
        }

        private object AddGamepad()
        {
            var device = InputSystemType
                .GetMethod("AddDevice", new[] { typeof(string), typeof(string), typeof(string) })
                .Invoke(null, new object[] { "Gamepad", null, null });
            _devices.Add(device);
            return device;
        }

        private object AddPlayer(GameMode mode)
        {
            var player = Call(ContainerType, "CreatePlaceholderPlayer", new YargProfile { GameMode = mode });
            _players.Add(player);
            return player;
        }

        private static bool AssignController(object player, object controller, string chosenMode)
        {
            var method = ProfileViewType.GetMethod("TryAssignController", ANY);
            var promptType = method.GetParameters().Last().ParameterType;
            var taskType = promptType.GetGenericArguments()[0];
            var modeType = taskType.GetGenericArguments()[0];
            var mode = chosenMode is null ? null : Enum.Parse(Nullable.GetUnderlyingType(modeType), chosenMode);
            var answer = Expression.New(taskType.GetConstructor(new[] { modeType }), Expression.Constant(mode, modeType));
            var prompt = Expression.Lambda(promptType, answer).Compile();

            var result = method.Invoke(null, new[] { player, controller, true, prompt });
            return (bool) Call(Call(result, "GetAwaiter"), "GetResult");
        }

        private static IDictionary PlayersByProfile => (IDictionary) Field(ContainerType, "_playersByProfile").GetValue(null);

        private static object DeviceInfo(object player) => Property(player, "DeviceInfo");

        private static IEnumerable Controllers(object deviceInfo) => (IEnumerable) Property(deviceInfo, "Controllers");

        private static int SavedControllerCount(object deviceInfo)
        {
            var saved = Call(deviceInfo, "Serialize");
            return ((ICollection) Field(saved.GetType(), "Controllers").GetValue(saved)).Count;
        }

        private static object Property(object target, string name) => target.GetType().GetProperty(name, ANY).GetValue(target);

        private static FieldInfo Field(Type type, string name) => type.GetField(name, ANY);

        private static object Call(object target, string name, params object[] arguments)
        {
            var type = target as Type ?? target.GetType();
            var method = type.GetMethods(ANY).First(candidate => Accepts(candidate, name, arguments));
            return method.Invoke(target is Type ? null : target, arguments);
        }

        private static bool Accepts(MethodInfo method, string name, object[] arguments)
        {
            var parameters = method.GetParameters();
            return method.Name == name &&
                parameters.Length == arguments.Length &&
                parameters.Zip(arguments, (parameter, argument) =>
                    argument is null || parameter.ParameterType.IsInstanceOfType(argument)).All(matches => matches);
        }

        private static Type Production(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(name))
                .First(type => type is not null);
        }
    }
}
