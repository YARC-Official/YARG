using System;
using System.Collections.Generic;
using UnityEngine;

namespace YARG.Venue
{
    public enum AnimatorCommandType
    {
        Trigger,
        Cue,
        BoolOn,
        BoolOff,
        Float,
        Blend,
        Randomize
    }

    public readonly struct AnimatorCommand
    {
        public readonly double              Time;
        public readonly Animator            Target;
        public readonly AnimatorCommandType Type;
        public readonly int                 ParamHash;
        public readonly float               Value;      // Bool: 1=true/0=false, Float: the value, Blend: duration
        public readonly int                 BlendLayer; // only used for Blend
        public readonly Action              Callback;

        private AnimatorCommand(double time, Animator target, AnimatorCommandType type, Action callback = null,
            int hash = 0, float value = 0f, int blendLayer = 0)
        {
            Time = time;
            Target = target;
            Type = type;
            ParamHash = hash;
            Value = value;
            BlendLayer = blendLayer;
            Callback = callback;
        }

        public static AnimatorCommand Trigger(double time, Animator target, int hash) =>
            new(time, target, AnimatorCommandType.Trigger, null, hash);
        public static AnimatorCommand Trigger(double time, Animator target, Action callback, int hash) =>
            new(time, target, AnimatorCommandType.Trigger, callback, hash);

        public static AnimatorCommand Cue(double time, Animator target, int hash, Action callback = null) =>
            new(time, target, AnimatorCommandType.Cue, callback, hash);

        public static AnimatorCommand BoolOn(double time, Animator target, int hash, float offAfterSeconds) =>
            new(time, target, AnimatorCommandType.BoolOn, null, hash, offAfterSeconds);
        public static AnimatorCommand BoolOn(double time, Animator target, Action callback, int hash, float offAfterSeconds) =>
            new(time, target, AnimatorCommandType.BoolOn, callback, hash, offAfterSeconds);

        public static AnimatorCommand BoolOff(double time, Animator target, int hash) =>
            new(time, target, AnimatorCommandType.BoolOff, null, hash);
        public static AnimatorCommand BoolOff(double time, Animator target, Action callback, int hash) =>
            new(time, target, AnimatorCommandType.BoolOff, callback, hash);

        public static AnimatorCommand Float(double time, Animator target, int hash, float value) =>
            new(time, target, AnimatorCommandType.Float, null, hash, value);
        public static AnimatorCommand Float(double time, Animator target, Action callback, int hash, float value) =>
            new(time, target, AnimatorCommandType.Float, callback, hash, value);

        public static AnimatorCommand Blend(double time, Animator target, int hash,
            float duration, int layer) =>
            new(time, target, AnimatorCommandType.Blend, null, hash, duration, layer);

        public static AnimatorCommand Blend(double time, Animator target, Action callback, int hash,
            float duration, int layer) =>
            new(time, target, AnimatorCommandType.Blend, callback, hash, duration, layer);

        public static AnimatorCommand Randomize(double time, Animator target) =>
            new(time, target, AnimatorCommandType.Randomize);
        public static AnimatorCommand Randomize(double time, Animator target, Action callback) =>
            new(time, target, AnimatorCommandType.Randomize, callback);

        public bool IsLastingBool => Type == AnimatorCommandType.BoolOff ||
            (Type == AnimatorCommandType.BoolOn && Value <= 0f);
    }

    /// <summary>
    /// A pre-sorted list of animator commands for the entire song.
    /// Consumed in order against VisualTime during Update.
    /// </summary>
    public sealed class AnimatorCommandQueue
    {
        private readonly List<AnimatorCommand> _commands = new();
        private          int                   _index;

        public void Add(AnimatorCommand cmd) => _commands.Add(cmd);

        /// <summary>Call once after all channels have finished adding commands.</summary>
        public void Sort() => _commands.Sort(static (a, b) => a.Time.CompareTo(b.Time));

        public void Reset() => _index = 0;

        public void Seek(double visualTime, VenueHashLibrary hashLib)
        {
            ClearLastingBools();
            _index = FindFirstCommandAt(visualTime);
            RestoreLastingValues();
            RestoreCurrentLooks(hashLib);
        }

        private void ClearLastingBools()
        {
            foreach (var cmd in _commands)
            {
                if (cmd.IsLastingBool)
                {
                    cmd.Target.SafeSetBool(cmd.ParamHash, false);
                }
            }
        }

        private int FindFirstCommandAt(double visualTime)
        {
            int firstIndex = _commands.FindIndex(cmd => cmd.Time >= visualTime);
            bool isPastEveryCommand = firstIndex == -1;
            return isPastEveryCommand ? _commands.Count : firstIndex;
        }

        private void RestoreLastingValues()
        {
            for (int i = 0; i < _index; i++)
            {
                var cmd = _commands[i];
                if (cmd.IsLastingBool)
                {
                    cmd.Target.SafeSetBool(cmd.ParamHash, cmd.Type == AnimatorCommandType.BoolOn);
                }
                else if (cmd.Type == AnimatorCommandType.Float)
                {
                    cmd.Target.SafeSetFloat(cmd.ParamHash, cmd.Value);
                }
            }
        }

        private void RestoreCurrentLooks(VenueHashLibrary hashLib)
        {
            var currentLooks = new Dictionary<Animator, AnimatorCommand>();
            for (int i = 0; i < _index; i++)
            {
                var cmd = _commands[i];
                if (cmd.Type is AnimatorCommandType.Cue or AnimatorCommandType.Blend)
                {
                    currentLooks[cmd.Target] = cmd;
                }
            }

            foreach (var look in currentLooks.Values)
            {
                Dispatch(look, pendingBoolOffs: null, hashLib);
            }
        }

        /// <summary>
        /// Goes back to the first command after a time, so that the commands from there on are dispatched again.
        /// </summary>
        public void RewindTo(double visualTime)
        {
            while (_index > 0 && _commands[_index - 1].Time > visualTime)
            {
                _index--;
            }
        }

        /// <summary>
        /// Dispatches all commands whose time has arrived.
        /// Returns any BoolOn commands so the caller can schedule their BoolOff pair.
        /// </summary>
        public void Flush(double visualTime, List<AnimatorCommand> pendingBoolOffs, VenueHashLibrary hashLib)
        {
            while (_index < _commands.Count && _commands[_index].Time <= visualTime)
            {
                Dispatch(_commands[_index++], pendingBoolOffs, hashLib);
            }
        }

        private static void Dispatch(AnimatorCommand cmd, List<AnimatorCommand> pendingBoolOffs, VenueHashLibrary hashLib)
        {
            switch (cmd.Type)
            {
                case AnimatorCommandType.Trigger:
                case AnimatorCommandType.Cue:
                    hashLib.Randomize(cmd.Target);
                    cmd.Target.SafeSetTrigger(cmd.ParamHash);
                    break;
                case AnimatorCommandType.BoolOn:
                    hashLib.Randomize(cmd.Target);
                    cmd.Target.SafeSetBool(cmd.ParamHash, true);
                    if (cmd.Value > 0f) // Value holds the off-delay
                        pendingBoolOffs.Add(AnimatorCommand.BoolOff(
                            cmd.Time + cmd.Value, cmd.Target, cmd.Callback, cmd.ParamHash));
                    break;
                case AnimatorCommandType.BoolOff:
                    cmd.Target.SafeSetBool(cmd.ParamHash, false);
                    break;
                case AnimatorCommandType.Float:
                    cmd.Target.SafeSetFloat(cmd.ParamHash, cmd.Value);
                    break;
                case AnimatorCommandType.Blend:
                    hashLib.Randomize(cmd.Target);
                    cmd.Target.SafeCrossFadeInFixedTime(cmd.ParamHash, cmd.Value, cmd.BlendLayer);
                    break;
                case AnimatorCommandType.Randomize:
                    hashLib.Randomize(cmd.Target);
                    break;
            }

            cmd.Callback?.Invoke();
        }
    }
}