using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    /// <summary>
    /// The default animation controller and AnimatorParameters every character without its own animations runs on.
    /// Extracted from <see cref="YARG.Gameplay.BackgroundManager"/> so the menus can load them without touching
    /// <c>GameManager.Song</c>.
    /// </summary>
    public static class CharacterAnimationDefaults
    {
        // e.g. Animations/Guitar/Default/DefaultController
        private const string ANIMATION_CONTROLLER_PATH     = "Animations/{0}/{1}/";
        private const string ANIMATION_CONTROLLER_FILENAME = "DefaultController";
        private const string ANIMATION_PARAMETERS_FILENAME = "AnimatorParameters";

        public const string GENRE = "Default";

        public static RuntimeAnimatorController LoadController(VenueCharacter.CharacterType type, string genre,
            out string basePath)
        {
            basePath = string.Format(ANIMATION_CONTROLLER_PATH, type.ToString(), genre);
            var controllerPath = Path.Combine(basePath, ANIMATION_CONTROLLER_FILENAME);
            return Resources.Load<RuntimeAnimatorController>(controllerPath);
        }

        /// <summary>
        /// Swaps the character's controller for the default one for its type and reads the animation parameters.
        /// Must only ever be called on a live instance, never on a prefab asset.
        /// </summary>
        public static void Load(GameObject character, string genre)
        {
            var animator = character.GetComponent<Animator>();
            var venueCharacter = character.GetComponent<VenueCharacter>();
            if (animator == null || venueCharacter == null)
            {
                return;
            }

            var charType = venueCharacter.Type;
            var newController = LoadController(charType, genre, out var basePath);
            if (newController != null)
            {
                animator.runtimeAnimatorController = newController;
                animator.Rebind();

                // We swapped controllers, so we need to clear the character's animation dicts
                venueCharacter.AnimationStates.Clear();
                venueCharacter.LayerStates.Clear();
            }
            else
            {
                YargLogger.LogFormatError("Failed to load default animation controller for {0}", charType);
            }

            // Read AnimatorParameters json and set _actionsPerAnimationCycle and _framesToFirstHit
            var parametersPath = Path.Combine(basePath, ANIMATION_PARAMETERS_FILENAME);
            var jsonAsset = Resources.Load<TextAsset>(parametersPath);
            if (jsonAsset == null)
            {
                YargLogger.LogFormatError("Failed to load default animation parameters for {0}", charType);
                return;
            }

            var props = JsonConvert.DeserializeObject<Dictionary<string, int>>(jsonAsset.text);
            if (props == null)
            {
                return;
            }

            if (props.TryGetValue("ActionsPerAnimationCycle", out var actionsPerAnimationCycle))
            {
                venueCharacter.ActionsPerAnimationCycle = actionsPerAnimationCycle;
            }

            if (props.TryGetValue("FramesToFirstHit", out var framesToFirstHit))
            {
                venueCharacter.FramesToFirstHit = framesToFirstHit;
            }
        }
    }
}
