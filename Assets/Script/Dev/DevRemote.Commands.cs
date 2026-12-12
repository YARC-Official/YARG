#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Gameplay;
using YARG.Menu;
using YARG.Menu.Dialogs;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Dev
{
    public partial class DevRemote
    {
        private static readonly FieldInfo _speedInputField = typeof(DifficultySelectMenu).GetField("_speedInput",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo _changePlayer = typeof(DifficultySelectMenu).GetMethod("ChangePlayer",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private static string Ready(string argument)
        {
            var menu = FindAnyObjectByType<DifficultySelectMenu>();
            if (menu == null || !menu.isActiveAndEnabled)
            {
                return "error the instrument/difficulty select is not open";
            }

            if (!TryParseOptions(argument, out var options, out var error, "speed"))
            {
                return $"error {error}";
            }

            if (options.TryGetValue("speed", out var speedText))
            {
                if (!int.TryParse(speedText.TrimEnd('%'), out var speed) || speed < 10 || speed > 5000)
                {
                    return "error speed must be a percent, 10..5000";
                }

                if (_speedInputField?.GetValue(menu) is not TMP_InputField input)
                {
                    return "error cannot find the speed field";
                }

                input.SetTextWithoutNotify($"{speed}%");
            }

            if (_changePlayer is null)
            {
                return "error cannot find ChangePlayer";
            }

            // One Ready per player; the menu itself skips players that sit out and starts the song after the
            // last one
            var pressed = 0;
            for (var i = 0; i < PlayerContainer.Players.Count && menu.isActiveAndEnabled; i++)
            {
                _changePlayer.Invoke(menu, new object[] { 1 });
                pressed++;
            }

            return $"ok ready x{pressed} speed={GlobalVariables.State.SongSpeed:0.##} " +
                $"song='{GlobalVariables.State.CurrentSong?.Name}' | {DescribePlayers()}";
        }

        private static IEnumerator WaitFor(string argument, Action<string> setResult)
        {
            if (!TryParseOptions(argument, out var options, out var error, "scene", "timeout") ||
                !options.TryGetValue("scene", out var scene))
            {
                setResult($"error {error ?? "usage: waitfor scene=<name> [timeout=<seconds>]"}");
                yield break;
            }

            var timeout = 300f;
            if (options.TryGetValue("timeout", out var timeoutText) &&
                !float.TryParse(timeoutText, NumberStyles.Float, CultureInfo.InvariantCulture, out timeout))
            {
                setResult("error timeout must be a number of seconds");
                yield break;
            }

            var start = Time.realtimeSinceStartup;
            while (true)
            {
                var name = SceneManager.GetActiveScene().name;
                if (name.IndexOf(scene, StringComparison.OrdinalIgnoreCase) >= 0 && !LoadingScreen.IsActive)
                {
                    setResult($"ok scene={name} after {Time.realtimeSinceStartup - start:0.0}s");
                    yield break;
                }

                if (Time.realtimeSinceStartup - start > timeout)
                {
                    setResult($"error timed out after {timeout:0}s in scene={name}");
                    yield break;
                }

                yield return new WaitForSecondsRealtime(0.25f);
            }
        }

        private static string QuitSong()
        {
            var manager = FindAnyObjectByType<GameManager>();
            if (manager == null)
            {
                return "error not in a song";
            }

            manager.ForceQuitSong();
            return "ok quit";
        }

        private static string PlugDevice(string argument)
        {
            try
            {
                var device = InputSystem.AddDevice(argument.Trim());
                return $"ok {device.name} holder={PlayerContainer.GetControllerUser(device)?.Profile.Name ?? "none"}";
            }
            catch (Exception e)
            {
                return $"error no layout '{argument}': {e.Message}";
            }
        }

        private static string UnplugDevice(string argument)
        {
            var device = FindDevice(argument.Trim());
            if (device is null)
            {
                return $"error no device '{argument.Trim()}'";
            }

            InputSystem.RemoveDevice(device);
            return $"ok unplugged {device.name}";
        }

        private static InputDevice FindDevice(string text)
        {
            return InputSystem.devices.FirstOrDefault(device =>
                device.displayName.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                device.name.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        private static string PlayerCommand(string argument)
        {
            var words = SplitWords(argument);
            if (words.Count == 1 && words[0].Equals("devices", StringComparison.OrdinalIgnoreCase))
            {
                return $"ok {DescribePlayerDevices()} | microphones: " + string.Join(", ",
                    GlobalAudioHandler.GetAllInputDevices().Select(mic =>
                        $"'{mic.DisplayName}'" + (PlayerContainer.GetMicrophoneUser(mic, false, out _) is { } user
                            ? $"[{user.Profile.Name}]"
                            : "")));
            }

            if (words.Count < 2)
            {
                return "error usage: player <add|remove|sitout|device> <profile> [argument], or player devices";
            }

            var profile = FindProfile(words[1]);
            if (profile is null)
            {
                return $"error no profile '{words[1]}'";
            }

            var existing = PlayerContainer.GetPlayerFromProfile(profile);
            switch (words[0].ToLowerInvariant())
            {
                case "add":
                    if (existing is null && PlayerContainer.CreatePlayerFromProfile(profile, false) is null)
                    {
                        return "error could not create the player";
                    }

                    break;
                case "remove":
                    if (existing is not null)
                    {
                        PlayerContainer.DisposePlayer(existing);
                    }

                    break;
                case "sitout":
                    if (existing is null || words.Count < 3 || !bool.TryParse(words[2], out var sittingOut))
                    {
                        return "error usage: player sitout <profile with a player> <true|false>";
                    }

                    existing.SittingOut = sittingOut;
                    break;
                case "device":
                    if (existing is null || words.Count < 3)
                    {
                        return "error usage: player device <profile with a player> <device name|layout>";
                    }

                    var device = FindDevice(words[2]);
                    try
                    {
                        device ??= InputSystem.AddDevice(words[2]);
                    }
                    catch (Exception e)
                    {
                        return $"error no device or layout '{words[2]}': {e.Message}";
                    }

                    PlayerContainer.GetControllerUser(device)?.DeviceInfo.RemoveController(device);
                    existing.DeviceInfo.AddController(device);
                    return $"ok {DescribePlayerDevices()}";
                default:
                    return $"error unknown player command '{words[0]}'";
            }

            return $"ok {DescribePlayers()}";
        }

        private static string DescribePlayerDevices()
        {
            return "players: " + string.Join("; ", PlayerContainer.Players.Select(player =>
            {
                var profile = player.Profile;
                var devices = player.DeviceInfo.Controllers.Select(controller =>
                        $"{controller.displayName}" +
                        $"[{player.DeviceInfo.GetSelectedGameplayBindingsForController(controller)?.Name ?? "no bindings"}]")
                    .Concat(player.DeviceInfo.Microphones.Select(mic => $"mic:{mic.DisplayName}"));
                return $"'{profile.Name}' {profile.GameMode}/{profile.CurrentInstrument}/{profile.CurrentDifficulty} " +
                    $"speed={profile.NoteSpeed} devices=[{string.Join(", ", devices)}]";
            }));
        }

        private static string DescribePlayers()
        {
            return "players: " + string.Join(", ", PlayerContainer.Players.Select(player =>
                $"'{player.Profile.Name}'{(player.Profile.IsBot ? " bot" : "")}{(player.SittingOut ? " sitting-out" : "")}"));
        }

        private static YargProfile FindProfile(string reference)
        {
            return Guid.TryParse(reference, out var id)
                ? PlayerContainer.GetProfileById(id)
                : PlayerContainer.Profiles.FirstOrDefault(profile =>
                    string.Equals(profile.Name, reference, StringComparison.OrdinalIgnoreCase));
        }

        private static Dialog OpenDialog()
        {
            return FindObjectsByType<Dialog>(FindObjectsSortMode.None).FirstOrDefault(dialog => dialog.IsOpen);
        }

        private static string DescribeDialog()
        {
            var dialog = OpenDialog();
            if (dialog == null)
            {
                return "ok no dialog";
            }

            var text = new StringBuilder($"ok {dialog.GetType().Name} title='{Plain(dialog.Title.text)}'");
            foreach (var input in dialog.GetComponentsInChildren<TMP_InputField>())
            {
                text.Append($" input='{input.text}'");
            }

            text.Append(" buttons=[");
            text.Append(string.Join(" | ", DialogButtons(dialog).Select(button => Plain(button.Text.text))));
            text.Append(']');
            return text.ToString();
        }

        private static string TypeText(string argument)
        {
            var dialog = OpenDialog();
            var input = dialog != null ? dialog.GetComponentInChildren<TMP_InputField>() : null;
            if (input == null)
            {
                return "error no open dialog with a text field";
            }

            input.text = argument.Trim('"');
            return $"ok typed '{input.text}'";
        }

        private static string PressButton(string argument)
        {
            var dialog = OpenDialog();
            if (dialog == null)
            {
                return "error no dialog";
            }

            // An exact label wins; otherwise the one button whose label contains the text
            var label = argument.Trim('"');
            var buttons = DialogButtons(dialog).ToList();
            var matches = buttons.Where(button =>
                string.Equals(Plain(button.Text.text), label, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                matches = buttons.Where(button =>
                    Plain(button.Text.text).IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            }

            if (matches.Count != 1)
            {
                return $"error {matches.Count} buttons match '{label}'; buttons: " +
                    string.Join(" | ", buttons.Select(button => $"'{Plain(button.Text.text)}'"));
            }

            var pressed = Plain(matches[0].Text.text);
            matches[0].OnClick.Invoke();
            return $"ok pressed '{pressed}'";
        }

        private static IEnumerable<ColoredButton> DialogButtons(Dialog dialog)
        {
            return dialog.GetComponentsInChildren<ColoredButton>()
                .Where(button => button.isActiveAndEnabled && button.Text != null);
        }

        // Without rich text tags
        private static string Plain(string text)
        {
            return Regex.Replace(text ?? string.Empty, "<[^>]+>", string.Empty).Trim();
        }

        private static bool TryParseOptions(string argument, out Dictionary<string, string> options,
            out string error, params string[] keys)
        {
            options = new Dictionary<string, string>();
            foreach (var word in SplitWords(argument))
            {
                var equals = word.IndexOf('=');
                var key = equals > 0 ? word.Substring(0, equals).ToLowerInvariant() : string.Empty;
                if (!keys.Contains(key))
                {
                    error = $"unknown option '{word}'";
                    return false;
                }

                options[key] = word.Substring(equals + 1);
            }

            error = null;
            return true;
        }

        // Splits on whitespace, keeping quoted text together
        private static List<string> SplitWords(string argument)
        {
            var words = new List<string>();
            var current = new StringBuilder();
            var quoted = false;

            foreach (var c in argument)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (current.Length > 0)
                    {
                        words.Add(current.ToString());
                        current.Clear();
                    }
                }
                else
                {
                    current.Append(c);
                }
            }

            if (current.Length > 0)
            {
                words.Add(current.ToString());
            }

            return words;
        }
    }
}
#endif
