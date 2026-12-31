using System;

namespace YARG.Menu.Common
{
    /// <summary>
    /// Assign/unset flow shared by the content pickers: choose a target (the global preference or a connected player),
    /// optionally narrow it to a slot, and let Back walk the stages in reverse.
    /// </summary>
    public abstract class AssignToTargetPopupMenu : PopupMenu
    {
        protected enum Mode
        {
            Assign,
            Unset,
        }

        protected enum Stage
        {
            Target,
            Slot,
            Player,
        }

        protected Mode  _mode;
        protected Stage _stage;

        // Keep the music player running instead of hiding and restarting it on every popup use
        protected override bool? AllowsMusicPlayer => null;

        protected override void Back()
        {
            switch (_stage)
            {
                case Stage.Slot:
                    // The slot stage is shared by both flows, so Back must return to
                    // whichever target list led there
                    if (_mode == Mode.Unset)
                    {
                        BuildUnsetTargets();
                    }
                    else
                    {
                        BuildAssignTargets();
                    }

                    return;
                case Stage.Player:
                    BuildUnsetTargets();
                    return;
                default:
                    Close();
                    return;
            }
        }

        protected void BuildAssignTargets()
        {
            _stage = Stage.Target;
            BeforeItems();
            SetLocalizedHeader("ChooseTarget");
            CreateAssignTargetItems();
            AfterItems();
        }

        protected void BuildUnsetTargets()
        {
            _stage = Stage.Target;
            BeforeItems();
            SetLocalizedHeader("ChooseTargetUnset");
            CreateUnsetTargetItems();
            AfterItems();
        }

        protected void BuildUnsetPlayerItems()
        {
            _stage = Stage.Player;
            BeforeItems();
            SetLocalizedHeader("ChoosePlayerUnset");
            CreateUnsetPlayerItems();
            AfterItems();
        }

        protected abstract void CreateAssignTargetItems();

        protected abstract void CreateUnsetTargetItems();

        protected abstract void CreateUnsetPlayerItems();

        /// <summary>
        /// Applies the change, lets the subclass react, then closes.
        /// </summary>
        protected void Complete(Action change)
        {
            change();
            OnCompleted();
            Close();
        }

        protected virtual void OnCompleted()
        {
        }
    }
}
