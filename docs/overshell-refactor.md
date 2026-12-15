# Overshell refactor — mapping, decisions, fidelity

This is the working record of refactoring the Overshell to [overshell.md](overshell.md) Part C. It is updated at each phase boundary.

**Checkpoint:** no spec-only commit was made. The project's standing rule is "never commit unless asked", and this run was approved to refactor, not to commit. The pre-refactor state is the working tree at the start of the run, which had two kinds of changes:
- uncommitted test additions by the user (`OvershellLogicTests.cs`, preserved);
- both overshell docs deleted.

The baseline at that point:
- `dotnet build Assembly-CSharp.csproj` succeeded;
- the editor ran 20/20 `OvershellLogicTests` passing.

## Standing rules (AGENTS.md) that shape this refactor

- C# 9, no collection expressions.
- Comments only on top-level classes.
- Named types over tuples.
- One owner per concept, and no mirrors.
- Builders return results and do not write state.
- No new mutable statics.
- Methods under about 60 lines.
- Never hand-edit prefabs.
- Unsubscribe in `OnDestroy`/`OnDisable`.

## Type mapping

| Part C type | Existing | Disposition |
|---|---|---|
| `OvershellStrip` | `OvershellStrip` | adapt: navigation moves to `StripInput`; keys are delivered through `StripView.Press`; the unreachable mouse-focus branch is deleted |
| `StripInput` | navigation members of `BandOutside` | new (moved) |
| `Band` | `Band` | adapt: seating split out; the duplicate sitting-out predicate is merged; mic methods are renamed to intents; dead members are removed |
| `Seating` | seating cluster of `Band` | new (moved) |
| `Card` | `Card` | adapt: the view seam and the selection/editing mirrors are removed; `Pick(RowPick)`; `Changed(CardUpdate)`; `Start(CardStart)`; a derived `PendingMicRemoval` |
| `CardDisplay` | `CardDisplay` | delete |
| `OptionRules` | `OptionRules` | adapt: dead members removed, along with the duplicate difficulty fallback; songs are read from the band |
| `ScreenRows` | `ScreenRows` | adapt: immutable rows built from factories and `RowPick`; no writes to the card |
| `ShownRow` / `ShownScreen` / `ShownHeader` / `RowKey` / `RowPick` / `MicChoice` | `ShownScreen.cs` | adapt + new leaves |
| `MicMetering` | `MicMetering` | adapt: `TapHeard(mic, bool)` becomes `MicTaken` (the band ignored both arguments); dead accessors removed |
| `MicLevel`, `DeviceActivity`, `RowView`, `RowPools`, `JoinSlotView`, `LevelFill`, `PointerClickRelay`, `OvershellInset`, `SeatMemory`, `Seat`, `SongChoice`, `PresetFacts`, `StripKey` | same | keep (dead members pruned) |
| `JoinQueue` | `JoinQueue` | adapt: `Drain()` reads `Band.CanAcceptJoins` itself instead of taking a predicate |
| `Game` | `BandOutside` | rename + prune: navigation moves out; dead wrappers are removed |
| — | `SongFacts`, `InitialSetup` | delete: `SongFacts` is never built for display, and `InitialSetup`'s instrument, chart and force-vocals fields are never read |
| `StripView` | `StripView` | adapt: adds `Press`; subscribes to `Seating.FocusChanged`; the footer goes in through `Bind` |
| `CardView` | `CardView` | adapt: owns selection and stepper editing; adds `Press`; reacts to `CardUpdate` |

## Callers and serialized bindings

- Menu manager calls `OpenMenuStrip`, `CloseStrip`, `Hide`, `Unhide` and reads `IsEverywhere`. All unchanged.
- The Select Difficulty screen calls `OpenSong(SongChoice, ring, start, exit)` and `CloseStrip`. Both unchanged.
- `OvershellInset` reads `IsStripVisible`, `StripHeightPixels` and `CanvasScaleFactor`. All unchanged.
- The music library reads `JOIN_STRIP_HEIGHT`. Unchanged.
- Serialized MonoBehaviours `OvershellStrip`, `StripView`, `CardView`, `JoinSlotView`, `LevelFill`, `PointerClickRelay` and `OvershellInset` keep their class names, files and serialized field names. No prefab or scene edits.
- Edit-mode tests reach internals by reflection on member names. They are updated in step with the renames.

## Feasibility of game operations (`Game`)

Each member wraps one existing operation:
- **Players and profiles**: `PlayerContainer` players, profiles, create, dispose, set order, taken checks, notify, save.
- **Devices and mics**: `IgnoredDevices`; `MidiPortHelper.GetJoinableDevice`; `MicrophoneWatcher`; `MicrophoneClaim`; `BindingsContainer.SaveBindings`; `GlobalAudioHandler.CreateInputDevice`; `BassMicManager`.
- **Profile settings and presets**: `ProfileBorderColors`; `CustomContentManager` presets.
- **Selection and labels**: `PlayerSelectionRules`; `VocalChartSelector`; `InstrumentLabels`; `ProfileSettingsCatalog`; `FiltersMenu.ResetIntensityFiltersForProfile`.
- **Menu chrome**: `HelpBar.SetBottomOffsetPixels`; `ToastManager`; `DialogManager`.

`StripInput` wraps `Navigator` (push scheme, remove scheme, add and remove interceptor, push input blocker), `NavigationScheme.SetActionDisabled` and `HelpBar.RefreshDisabledActions`.

## Open-choice resolutions

All three were decided in the spec (C2). None of them drops a pinned contract.

## Fast-lane amendments (behavior-preserving)

1. **`CountsAsSittingOut` merged into `IsSittingOut`.** The two were the same predicate: `ClassificationOf` returned one of its sitting-out values exactly when `CountsAsSittingOut` was true. `ClassificationOf` now uses `IsSittingOut`.
2. **`OptionRules.DifficultyFallback` removed.** It re-ran the same fallback that `CollectPossibleDifficulties` had already applied, and the result was identical.
3. **`MicMetering.TapHeard(mic, isDoubleTap)` replaced by `MicTaken`.** The only consumer ignored both arguments.
4. **`OvershellStrip.MoveFocusForMouseInput` deleted.** It was unreachable: a key with no player always resolves to the focused card, and focus is non-null whenever any card is seated. This is spec A10 "Correction" and B10 scenario 20.
5. **`ScreenRows` no longer clears a stale pending mic removal.** The card's `PendingMicRemoval` returns null when the mic is no longer held or missing, which gives the same visible behavior with no builder write.
6. **Dead members removed** (zero consumers, confirmed by grep):
   - **`SongFacts`**: the whole type; `Game.SongFactsFor`; `OptionRules.ResolveChart`, `PossibleModifiers`, `EnginePresetAllowed`, `IsModePlayable`.
   - **`MicMetering`**: `Levels`, `HasFreeMicrophones`, `TapOwnerCard`, `IsTapOwner`, `_lastInstructions`.
   - **`Band`**: `NotifyCardChanged`, `FocusSeatIndex`, `ChoosableBots` (the builder filters bots itself), `InitialSetup`'s instrument, chart and force-vocals fields, and `VocalChartInfo.PlayableEverySong`.
   - **`JoinQueue.Count`, `RowPools.PooledCount`.**
   - **`CardView`**: `Rebuild`, `ScrollSelectionIntoView`, `PreferredHeight`.
   - **`Game`**: `HasBindingsFor`, `HeldMicrophones`, `IsSoundServerInput`, `ResolveMicrophones`.
   - **`MachineSettings.WrapNavigation`.**
   - **`CardOptions`**: `Version`, `SongInstruments`.
   - **`Card.Songs`**: it always equals `Band.Songs` while the card exists, because opening rebuilds every card.
   - **`OvershellStrip`**: `Mode`, `Band`, `HandleMenuKey` (no callers; the tests and hosts never used them). **`StripView`**: `HasCards` (its only reader was the deleted focus move), `RingTemplate`, `AttachFooter` (folded into `Bind`). **`MicLevel.NoiseFloorDb`.**
7. **`Card.IsLockedSittingOut` removed.** Nothing read it except the code that copied it back into the next start. Whether a sitting-out card is locked comes from `Band.IsInstrumentLocked` (career song and bot profile), so classification and Confirm are unchanged.
8. **Stepper editing stops before Back-like actions, in the view.** The old card asked its display to stop editing at the start of `Back`. That check now lives in `CardView`: Back, Start and a header click each stop editing first and do nothing else when editing was active, which matches the old order. The header-click version also checks `CanClickCards` first, as the old card did.

## Suspected pre-existing quirks (preserved, reported)

- In the prefab, the strip canvas's authored sorting order is 107, the same as the open-card order. The raise to 107 may therefore be a no-op unless the scene overrides it. Unverified and unchanged.
- `Band.ClickJoinSeat` builds the card with `AttachToProfile`, which leaves it Joining with no join device. That is intended: it shows the profile picker (spec A2).

## Phases

### Build and test runs

| Check | Result |
| --- | --- |
| Baseline `dotnet build Assembly-CSharp.csproj` before any change | 0 errors |
| Baseline edit-mode tests (`bug-hunts/overshell/run_tests.py`) | 20/20 pass |
| `dotnet build` after the refactor (new `Seating.cs`, `StripInput.cs` added to the csproj) | 0 errors, no Overshell warnings |
| Unity `recompile` (play mode stopped first) | no errors |
| Edit-mode tests after the refactor, updated to the new names | 20/20 pass |
| Prefab smoke in play mode (`/tmp/ovsmoke/smoke.py`, not committed): real `Overshell.prefab`, menu-strip mode, one player | pass, see below |

The smoke run drove keys through `StripView.Press` into `CardView.Press` and read back the card and view state:

- Confirm on a collapsed card expands it; Left on a non-stepper row returns false.
- Down moves the selection; Confirm on the Settings link opens Settings.
- On Settings, Confirm on a stepper starts editing, Up steps it without moving the selection, Back stops editing and stays on Settings.
- Back again returns to Main with the Settings link selected (the opener row). A refresh keeps that selection.
- Start collapses the card. Close, then reopen, shows one card again.

Side effect: stepping the border-color stepper saved a choice for the throwaway test profile into the dev `border_colors.json`. That one entry was removed from the file and from the Editor's memory afterwards.

### B10 scenario checklist

"Automated" means an edit-mode test or the prefab smoke above. "Unverified" means it needs a manual run with real devices or songs.

| # | Scenario | Status |
| --- | --- | --- |
| 1 | One player, auto instrument, Ready starts | Unverified (needs a song) |
| 2 | Two players, one undecided blocks start | Automated in part (`CanStart*` tests) |
| 3 | Career bot locked, person keeps Confirm | Automated (`LockedCareerBotSittingOutDisablesConfirm`, `SittingOutCardSitsOutButNotLockedKeepsConfirm`) |
| 4 | Stuck on instrument picker disables Confirm | Automated (`CardStuckOnInstrumentScreenSitsOutAndDisablesConfirm`) |
| 5 | Device join, Ignore | Unverified (needs a device) |
| 6 | Click-join, forced Vocals | Unverified |
| 7 | Profile swap / steal | Unverified (trace below) |
| 8 | Seats restore across reopen | Automated (`SeatAllRestoresSavedSeatsByPlayer`) |
| 9 | Fifth player, spare seat refused | Automated (`SettleAddsSpareSeatBeyondFourPlayers`, `CanMoveRejectsSpareSeatAndOutOfRange`) |
| 10 | Menu strip: Start expands, Back collapses | Automated (smoke: Confirm expands, Start collapses). Restricted-player Confirm unverified |
| 11 | Expanded controller card swallows Confirm/Back | Unverified (host routing unchanged) |
| 12 | Hide removes joiners, collapses others | Automated in part (`HideCollapsesExpandedCard`) |
| 13 | Mic remove asks first, hover cancels | Unverified (needs a mic) |
| 14 | Tap claim / double-tap take | Unverified (needs a mic) |
| 15 | Vocal follower row and picker | Unverified |
| 16 | Difficulty pick returns to Main on Ready | Unverified |
| 17 | Move Left at the left end refused | Automated (`MoveSeatPickCarriesItsDirection`) |
| 18 | Strip closes during song-start slide | Unverified |
| 19 | External player add/remove | Automated in part (smoke adds through `AddExternalPlayer`) |
| 20 | Keyboard Left/Right never moves focus | By construction: the focus move is deleted (amendment 4) |

### Fidelity checklist (C3 types and C4 leaves)

| Spec item | Built as | Note |
| --- | --- | --- |
| `OvershellStrip` | `OvershellStrip` | Composition root in `Awake`, reverse teardown in `OnDestroy`. External surface unchanged. |
| `StripInput` | `StripInput` (new) | Song navigation, menu interceptor, Confirm toggle, input blocker, remove. |
| `Band` | `Band` | No `FocusChanged`; the view listens to `Seating.FocusChanged`. |
| `Seating` | `Seating` (new) | Seats, focus, spares, moves, settle with seat memory. |
| `Card` | `Card` | Publishes `Changed(card, CardUpdate)`; no view reference, no selection mirror. |
| `OptionRules` | `OptionRules` | Takes `Game`; reads songs from the card's band. |
| `ScreenRows` | `ScreenRows` | Returns `ShownScreen(header, rows)`; writes nothing. |
| `MicMetering` | `MicMetering` | `MicTaken` replaces `TapHeard`. |
| `DeviceActivity`, `JoinQueue` | same names | `JoinQueue.Drain()` reads `Band.CanAcceptJoins` itself. |
| `StripView` | `StripView` | `Bind(..., footerBackground)`, `Press(card, key)`. |
| `CardView` | `CardView` | Owns selection and stepper editing; `Press(key)`; plays the motion named by `CardUpdate`. |
| `Game` | `Game` (renamed from the old outside surface) | Navigation moved to `StripInput`. |
| `CardUpdate`, `CardMotion`, `CardStart` | as specified | `CardStart` has no locked flag (amendment 7). |
| `RowPick`, `RowPickKind`, `MicChoice`, `ProfileSetting` | as specified | One factory per pick, payload only. |
| `ShownRow`, `ShownHeader`, `ShownScreen` | as specified | Immutable, factory-built. |

### Cold-read traces

**Profile pick (scenario 7).** The player picks a profile row on the profile picker:

1. `RowView.PickRequested` → `CardView.OnRowPickRequested` → `Card.Pick(row.Pick, ...)`.
2. `Card.Pick` sees `RowPickKind.Profile` and calls its `PickProfile(pick.Profile)`.
3. That calls `Band.PickProfile(picker, target)`, which:
   - works out the outcome;
   - takes the profile (a swap, or the holder leaves);
   - restarts the displaced holder and resets its screen;
   - claims a person profile;
   - restarts the picker;
   - syncs seating.
4. Back in the card, any outcome other than `Failed` publishes `CardUpdate.NewScreenFromTop(null)`.
5. `CardView.OnCardChanged` captures its top edge, redraws (new screen, so selection goes to the default row and editing is cleared), then animates from the old top edge.

That is the same visible order as before, where the old card called its display for the top edge around a fresh rebuild.

**Confirm on a row.** A controller presses Green on an expanded card in song mode:

1. `StripInput`'s scheme entry calls the host's `HandleSongKey`, which queues the key.
2. `Update` → `RouteSongKey` resolves the card → `StripView.Press(card, key)` → `CardView.Press(key)`.
3. `CardView.Confirm`:
   - `Card.Expand()` returns false because the card is open;
   - if the selected row is not a stepper, it calls the navigation group's `ConfirmSelection`;
   - that fires the row's pick → `Card.Pick`.

The old path went card → display → navigation group → row → card. Now the view handles the key and the card is reached once.

### State the reader must track (before → after)

| Progress/state | Before | After | Invariant |
| --- | --- | --- | --- |
| Selected row | Card `_selection`, copied back from the view after every rebuild, plus the view's nav group | View's nav group only; the card names a row to select only inside a `CardUpdate` | One owner: the view |
| Stepper being edited | Card `_editingStepper` mirrored from the view | `CardView._editing` only | Cleared on a new screen |
| Redraw motion | Card called display methods around a rebuild | `CardUpdate.Motion` carried in the change event | The view plays exactly the named motion |
| Pending mic removal | Card field, cleared by the row builder when stale | Card field, read through `PendingMicRemoval`, which is null when stale | The builder writes nothing |
| Row payload | Mutable `ShownRow` with ~10 `Target*` fields set after construction | Immutable `ShownRow` carrying one `RowPick` | A row's pick has only its own payload |
| Seats and focus | Inside `Band`, mixed with card lifecycle | `Seating` | At least 4 seats; focus null only when no card is seated |
| Locked sitting out | Card flag copied between starts | Derived from `Band.IsInstrumentLocked` | — |

### Guards removed and kept

Removed as unreachable:

- **The `!swapped` branch in the profile swap.** The outcome check had already confirmed `CanTakeProfile` for the same holder, so the swap could not fail there.
- **`MoveFocusForMouseInput`**: see amendment 4.
- **The `Display == null` checks in the old card.** Every card that receives keys has a bound view, because cards get views on `CardAdded` before any key can route to them. The new code has no display reference, so there is nothing to check.

Kept, each with the case that triggers it:

- **`StripView.Press` returns false when a card has no view.** A card removed mid-frame (drop-out) can still be the target of a queued song key.
- **`Seating.CanMove` range check.** Move Left at the leftmost seat comes from real input (scenario 17).
- **`Card.Expand` phase check.** Confirm on an already open card is normal input.
