# Overshell state inventory

Write-ownership audit of `Assets/Script/Menu/Overshell/` (15 files, 7,469 lines).
For every mutable slot: owner, decision sites that write it, readers, and any
violation of the three rules below. Line numbers refer to the working tree at
`231ab3ef6` plus the two uncommitted files (`OvershellSession.cs` eligibility
cleanup, `OvershellMicrophones.cs` tap-claim cleanup).

Rules used for ranking:

1. **Single writer** — a field's *decisions* (not just assignments) should live
   in one place. Encapsulated fields whose transition policy is decided by
   several callers still count as multi-writer.
2. **No stored derived state** — anything computable from owned state should
   not be stored; stored copies create synchronization obligations.
3. **One owner per concept** — each idea (screen, seat, focus, identity) has
   exactly one authoritative representation.

Counting rule for the totals: non-const fields and properties with setters,
including mutable collection contents. Unity-serialized wiring references are
counted separately from logic-bearing state.

## Totals

| Class | Mutable slots | Logic-bearing | Verdict |
|---|---|---|---|
| `OvershellSession` | 13 | 13 | God coordinator; owns 3 concepts at once |
| `CardModel` (per card) | 10 | 10 | Best-encapsulated class; policy still multi-authored |
| `PlayerJoiner` | 1 | 1 | Tiny count, highest leverage per slot |
| `MicLevel` + `OvershellMicrophones` | 16 | 16 | Frame-simulation state; see ranking #5 |
| `CardController` (per card) | 2 + refs | 2 | Smallest state, worst coupling (dual screen truth) |
| `CardView` (per card) | ~36 | ~12 | Rest is prefab wiring |
| `OvershellStrip` | 11 | 8 | View-side mirror of session seating |
| `OvershellMenu` | 9 | 5 | Lifecycle + song-start timers |
| `MicrophonesScreen` (per card) | 4 | 4 | Removal-confirm state survives rebuilds by re-matching |
| `CardActivity` (per card) | 14 | 14 | Tween-driven; self-contained |
| `CardActivityInput` | 4 | 4 | Input sampling caches |
| `OvershellInset` | 8 | 8 | Static registry (see ranking #9) |
| `JoinSlot` / `LevelFill` / `PointerClickRelay` | 7 | 3 | Mostly wiring |

Feature total: ~150 mutable slots, ~95 logic-bearing. The number is not the
problem; the writer counts below are.

## 1. `OvershellSession` — seating, joins, readiness, focus, mode

Owner of: band seating, pending joins, song instruments, mode/career flags,
focus, hidden/starting flags, mic coordination, readiness rules.
`OvershellSession.cs:104-127,154-156`.

| Slot | Writers (decision sites) | Readers | Notes |
|---|---|---|---|
| `_seats` sparse `List<CardModel>` (null = spare) | `ResizeSeats`/`MoveSparesToEnd` `:1348-1376`, seat assign `:873,1179,1198,1340`, swap-in-place `MoveCard` `:826`, `Unseat` nulls `:1471` | Session everywhere; `OvershellStrip` via `Seats` + `IsSpareSeat` `:1307` | Sparse-with-null-spares invariant split across Session and Strip |
| `_savedSeats` (**static**) `Dictionary<YargPlayer,int>` `:104` | Rewritten wholesale in `SyncSeating` `:1279-1285`; `Remove` on external disconnect `:992` | `ReturnToSavedSeat` `:1191-1198` | Survives `Close`/`Open`; second seating truth (rule 3) |
| `_pendingJoins` `:109` | `QueuePendingJoin` `:729`; cleared `:186,213,763,1155` | `StartPendingJoins` `:738+`, polled per-frame by `OvershellMenu.Update` | Temporal queue; drained even if join blocked mid-loop |
| `_instruments` `:110` | Set at `Open` `:160` area | Eligibility (`Evaluate`), `CardController` pickers | Written once per open; fine |
| `_mode` (`Closed`/`DifficultySelect`/`Everywhere`) `:112` | `Open` `:1152`, `Close` `:185` | `IsOpen`/`IsEverywhere` `:129-130`, input routing in `OvershellMenu` | Mode switches input scheme entirely |
| `_songs`, `CurrentSong`, `_isCareer` `:113-114,124` | `Open` `:160-162`, `Close` `:172-174` | Eligibility, option collection | Session context snapshot; acceptable |
| `FocusedCard` `:125` | ≥5 sites: `FocusCard` `:782`, `MoveFocus` `:795`, seat-add fallbacks, `ResizeSeats` `:1185`, `Unseat` repair `:1468`, null on close `:197` | `CardFor` `:1036`, input routing, Strip highlight | Focus changes fire `SeatingChanged(None)` `:783,796` (see §8) |
| `IsHidden` `:127` | `SetHidden` `:207`, `Open` `:1153` | Everywhere-mode visibility, `CanClickCards` | Toggle fans out across joins/seating/focus (§8) |
| `IsStartingSong` `:126` | `MarkStartingSong` `:1053`, reset `:1154` | Input routing/blockers | One-way latch per open |
| `_joiner`, `_microphones` refs `:106-107` | Constructor only | — | Stateful collaborators; their slots inventoried separately |

External writes made by Session into shared objects: `Player.SittingOut`
(`MarkStartingSong` `:1063`), profile game mode via `SetGameMode` `:1581`,
`profile.ClaimProfile()` `:929`, `PlayerContainer.SetPlayerOrder` in
`SyncSeating`, `SaveProfiles`/`SaveBindings` in `ChooseProfile` `:944-945`.

## 2. `CardModel` — per-card phase, readiness, screen stack

`CardModel.cs:98-110`. Field writes are encapsulated (private setters, methods
only) — the problem is that the *decisions* are made by two different callers.

| Slot | Writers | Readers | Notes |
|---|---|---|---|
| `Player` | Ctor `:131`, `BeginJoin` `:143` | Everywhere | Identity replaced by dispose/recreate on swap (see §4) |
| `Join` (`PendingJoin`) | `BeginJoin` `:144`, `Reset` clears `:154` | Joiner (`LiveDevice`, `CancelJoin`), Session (`IgnoreDevice`, controllerless check `:1556`) | `Device` means live-controller in one construction, origin device in another (`PlayerJoiner.cs:150` vs `:162`) |
| `Phase` (`Joining`/`NeedsMicrophone`/`PickingInstrument`/`SittingOut`/`Playing`) | `BeginJoin` `:146`, `Reset` `:153` | Session eligibility + `InitializeCardForMode` `:1416-1478`, controller | Transition policy authored in Session (`Reset` calls `:1420,1427,1440,1451,1478`, `SetHidden` `:229`) and Controller `:274` |
| `Readiness` (`Open`/`Collapsed`/`Ready`) | `BeginJoin` `:145`, `Reset` `:152`, `Open` `:158`, `MarkReady` `:160` | `IsCollapsed`, `ToggleReady`, status evaluation | Same multi-author policy as `Phase` |
| `_current` + `_history` (screen stack) | `ReturnHome` `:207`, `Push` `:213`, `Pop` `:223` — all internal | `Screen` `:112`, `IsCollapsed`, `Refresh*` filters in Session | Methods invoked from both Controller (`Push` `:281`, `Pop` `:287,1084,1484`, `ReturnHome` `:903`) and Session paths |
| `_modifiers`, `_difficulties`, `ExcusableModifiers` | `CollectOptions` `:162-170` | Controller builders | Called from Session `:434,481,1477`; cache refreshed at scattered points |
| `_modeBeforeVocals` (`VocalsFallback?`) | `RememberModeBeforeVocals` `:183`, `Forget` `:187`, take-once `TakeModeBeforeVocals` `:189-194` | `FinishMicrophoneSetup` `:446`, `ReturnFromVocals` `:582` | Temporal coupling: must be remembered before mode change, consumed exactly once; driven by Session `SetGameMode` `:413,414` |

Derived values already computed (good): `Screen`, `IsAtHome`, `IsReady`,
`IsCollapsed` (`:112-120`). Home screen is a pure function of `Phase`
(`ReturnHome` switch `:199-206`) — but it is *stored* into `_current`, which is
what makes the dual truth in §5 possible.

## 3. Screen truth — three representations of "which screen"

| Representation | Owner | Written | Read |
|---|---|---|---|
| `Model.Screen` (`CardModel._current`, stack top) | `CardModel` | `Push`/`Pop`/`ReturnHome` | `Rebuild` entry, Session `Refresh*` filters |
| `_builtScreen` | `CardController` `:41` | `Rebuild` `:88` (after build) | Same-screen detection `:69`, mic ticking `:107`, editing `:419`, "is opening" `:1063` |
| Mic-listening membership (`_listeningCards`) | `OvershellMicrophones` | Session `Start/StopListening` `:507,515`, driven from `CardController.Rebuild` side effect | Tap-owner priority (`IsTapOwner` reads `[0]` `:152`), claim flow |

Rule 2 + 3 violations. "Is the Microphones screen open?" has three answers
that can disagree mid-rebuild; `_builtScreen` lags `Model.Screen` by one
rebuild by construction.

## 4. `PlayerJoiner` — join/profile identity lifecycle

`PlayerJoiner.cs:1-267`. One mutable slot, but it gates the whole identity
lifecycle.

| Slot | Writers | Readers | Notes |
|---|---|---|---|
| `IsSuppressingPlayerEvents` (bool) `:35` | `CreatePlayer` `:216/223`, `DisposePlayer` `:137/144` (try/finally) | Session `AddExternalPlayer` `:974`, `RemoveExternalPlayer` `:993` | Non-reentrant: nested create/dispose clears suppression early. Event meaning ("real" vs "self-inflicted") is temporal, not structural |
| (stateless) `NEW_PROFILE_MODES` etc. | — | `CreateNewProfile` `:227-250` | Fine |

Identity operations compose destructively across Session + Joiner:
`Session.TrySwapProfile` vacates holder first (`:1202-1218`), then
`Joiner.TrySwapProfile` cancels the requester's join *before* attach succeeds
(`PlayerJoiner.cs:111-124`); attach failure unseats the requester. The atomic
primitive that would make this a non-destructive transaction already exists
unused: `PlayerContainer.SwapPlayerToProfile` (`PlayerContainer.cs:220-241`)
— checks before mutating, same `YargPlayer` object, no
`PlayerAdded`/`PlayerRemoved`. Gaps vs. the create path
(`CreatePlayerFromProfile` `:173-202`): swap path does not call
`RefreshPresets()` (`:194`) nor `ClaimProfile()` (`:199`).

## 5. `CardController` — per-card presenter transient state

| Slot | Writers | Readers | Notes |
|---|---|---|---|
| `_builtScreen` `:41` | `Rebuild` `:88` | `:69,107,419,1063` | See §3 |
| `_editingItem` `:42` | Nulled on **every** `Rebuild` `:72`; set from selection `:187`; cleared `StopEditing` `:362` | Stepper handling `:181-196,356-362` | UI transient state silently destroyed by rebuilds; rebuild is the invalidation mechanism, so any edit old enough dies |

Rendering has a hardware side effect: `Rebuild` starts/stops mic listening
(`UpdateMicrophoneListening`), so "display this screen" and "listen to
microphones" are coupled through the render path.

## 6. `OvershellMicrophones` — tap-claim frame state

`MicLevel` mutable slots (`:27-37`): `_noiseFloor`, `_secondsSinceLoudTap`,
`FreeInput`, `Device`, `Level`, `Decibels`, `RecentPeak`, `IsLoud`,
`IsLoudTap`, `IsDoubleTap` — written only inside `MicLevel` tick/update
(single-class writer; healthy).

`OvershellMicrophones` slots (`:138-143`):

| Slot | Writers | Readers | Notes |
|---|---|---|---|
| `_levels` | `Sync` rebuilds list | Claim flow, meters | Derived from watcher + assignments; rebuilt wholesale |
| `_pendingTapAges` | Age `:357`, set `:432`, removed `:444,453,612,618,724` | `TryClaimFree` `:428+` | Pending-tap age relocated here by the uncommitted cleanup; 5 clear points to keep consistent |
| `_listeningCards` | `StartListening` `:198`, `StopListening` `:205`, `Clear` `:216` | `IsTapOwner` `[0]` priority `:152`, claim `:366` | List order *is* priority — temporal state encoded positionally |
| `_ambientMetering` | `SetAmbientMetering` `:227` | Tick gates `:246,330,335` | Mirrors "any mic screen open" — third screen truth (§3) |
| `_syncedAmbientMicCount` | `:675` | `:670` | Cache of `_levels` free-count; stored derived state |

## 7. View-side mirrors: `OvershellStrip`, `CardView`, `OvershellMenu`, `OvershellInset`

| Slot(s) | Owner | Writers | Notes |
|---|---|---|---|
| `_cardsByModel`, `_joinSlots`, `_dismissingViews` | `OvershellStrip` `:31-33` | `Sync` family: create `:232`, remove `:391`, dismiss `:395-404`, prune `:624`; slots `:582,588,594` | Hand-rolled diff of Session.`_seats`; spare-seat rule duplicated here (`IsSpareSeat` reads `:340,493,512`) |
| `_needsRefit` | `OvershellStrip` `:40` | `:63,74,83` | Dirty flag for layout; fine |
| `_rows`, `_collapse`, `_isLeaving` (+ ~9 wiring refs) | `CardView` `:158,170,171` | `BeginContent` destroys/recreates rows; collapse tween lifecycle | Rebuild-coupled animation state; ready-collapse defers rebuild to tween end (`CardController` `:339`) |
| `_startDelay`, `_startInputBlocker` | `OvershellMenu` `:39-40` | `StartSong` `:380-385`, cleared `ClearSongStart` | Song start triggered from status event, delayed 0.3 s (`SLIDE_SECONDS`) |
| `Insets` (static list), `_stripVisible` (static bool) | `OvershellInset` `:25-26` | Register/unregister `:82,88`, prune `:59`, reset `:36-37`; visible set from `OvershellMenu` `:143` | Global registry; layout reads it at `:161`. Static lifetime independent of any menu instance |
| `_askingMic/_askingRow/_askingName`, `_heldMeters` | `MicrophonesScreen` `:24-28` | Ask `:233-235`, cancel/forget `:139-143`, re-match during build `:214-216` | Two-step removal-confirm survives rebuilds only by re-matching a boxed object identity per build; "fresh entry" answered via `_builtScreen` (`CardController` `:1063`) |
| Tween set (`_holdTween`…`_borderTween`), `_controlHeld`, `_micLit`, amounts | `CardActivity` `:36-43` | Internal callbacks | Self-contained; acceptable local complexity |
| `_lastValues`, `_heldButtons`, `_isListening` | `CardActivityInput` `:21-24` | Sampling `:50,107-110,155,216-225` | Self-contained sampling caches |

## 8. Event fan-out (invalidation graph)

Events (`OvershellSession.cs:154-156`): `SeatingChanged(SeatingChange)`,
`BandStatusChanged`, `CardChanged(CardModel)`. All are whole-grain
"re-read the mutable model" notifications.

`CardChanged` invocation sites (Session): `:247` (hide), `:560`
(`RefreshMicrophoneCards`), `:574` (`RefreshOtherMicrophoneScreens`), `:627`
(`RefreshVocalCards`), `:838`, `:960` (`RefreshProfilePickers`), `:1231`
(vacate-rejoin). The `Refresh*` filters inspect `CardScreen` values — the
domain layer decides view invalidation.

`BandStatusChanged` invocation sites: `NotifyBandStatusChanged` `:340`
(called from `:390,467,543,708` and `CardController:301`) and directly `:1296`
in `SyncSeating`.

`SeatingChanged` lies twice: focus-only changes invoke
`SeatingChanged(None)` `:783,796`, forcing `OvershellStrip.Sync` (re-measure,
re-slot, re-localize prompts, re-sort) to change one border color. The event
name does not describe the fact.

Rebuild cascade per notification: Session filter → `CardChanged` →
`CardController.Rebuild` (destroy all rows, restore selection by index on same
screen / focus key on new screen, null `_editingItem`, side-effect mic
listening) → `CardView.Fit` → possible tween-deferred rebuild.

## 9. External shared state (boundary, not inventoried field-by-field)

Overshell reads/writes global static state directly; there is no owned model
boundary:

- `PlayerContainer` statics: `_players`, `_playersByProfile`, `_profiles`;
  create/dispose/swap at `PlayerContainer.cs:168-241`. Overshell's
  create/dispose paths fire `PlayerAdded`/`PlayerRemoved` unless suppressed
  (§4); the swap path fires neither.
- `YargPlayer`: `Profile`, `DeviceInfo`, `SittingOut` — mutated by Session
  (`:929,1063,1581`) and Joiner attach logic.
- `YargProfile`: `GameMode`, `CurrentInstrument`, `LastUsed` (`ClaimProfile`,
  `YARG.Core/Game/YargProfile.cs:618-621`) — written via Session helpers.
- `BindingsContainer` / `MicrophoneWatcher`: device resolution and mic
  enumeration consumed by Joiner and `OvershellMicrophones`.

## Ranked violations (deletion targets, in order)

1. **Screen truth ×3** (§3) — delete `_builtScreen`; pass the transition into
   `Rebuild` explicitly; derive mic listening from `Model.Screen` in one place.
2. **Seating truth ×3** (§1) — fold static `_savedSeats` into session-owned
   ordered state; one representation for "who sits where", spare-seat rule in
   exactly one class.
3. **Event semantics** (§8) — split `FocusChanged` from `SeatingChanged`;
   focus-only changes should not run `Strip.Sync`.
4. **Player identity transaction** (§4) — single `TryAssignProfile` in
   `PlayerJoiner` using `SwapPlayerToProfile`; split `PendingJoin.Device`
   into origin/live; reentrant suppression scope. Deletes
   `VacateCard`/`ReleasePlayer`/dual-`PendingJoin` construction.
5. **Mic claim state** (§6) — pending-tap ages have 5 clear points; tap-owner
   priority is list position. Consolidate into one explicit claim state.
6. **Policy multi-authorship** (§2) — `Phase`/`Readiness` transitions decided
   in both Session and Controller; centralize transition decisions in
   `CardModel` methods with named intents.
7. **Rebuild-coupled transients** (§5, §7) — `_editingItem` nulled per
   rebuild; `_askingMic` re-matched per build. Move transient UI state out of
   the rebuild path or key it in the model.
8. **Static registry** (§7) — `OvershellInset.Insets`/`_stripVisible` outlive
   menu instances; instance-scope it or make lifetime explicit.
9. **Refresh\* view knowledge in Session** (§8) — `CardScreen` filters in the
   domain layer; move invalidation filtering to controllers.

## Verification checklist (re-walk after each deletion)

1. Choose a profile held by a joining card (swap / vacate / rejoin).
2. Join from controller press and from empty-seat click (incl. controllerless
   → vocals path).
3. Open, tap-claim, remove, and leave the Microphones screen (single mic,
   sibling bleed, group tap, double-tap steal block, mic-limit tap).
4. Ready the last player → song start (blockers: missing mic, vocal limit,
   chart unavailable, career bot locked, sitting out).
5. Hide overshell mid-join (Everywhere mode).
6. Focus-only movement (selected border, no strip re-sync expected).
7. Disconnect a player during pending tap / during join.
