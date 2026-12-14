# Overshell — Feature Specification

This document lets a fresh developer recreate the Overshell exactly as-is in behavior and appearance, without seeing the code. Parts A and B describe behavior and appearance only — never code organization, class structure, or implementation walkthroughs. Part C is a clean-room architecture draft derived only from the finished Parts A and B: boundaries and responsibilities first, then wiring, then proposed core types, then leaf contracts, sequence flows, and presenter internals. Part C names are invented for the recreation design and do not copy the existing implementation.

Measurements are in the strip's own UI units (the units authored in its prefabs) unless a section says screen pixels. Canvas-scale-dependent sizes are called out where they occur.

The Overshell is the band strip at the bottom of the screen: one card per player, side by side, with empty seats that invite new players to join. It runs in two modes that share the same cards:

- **Menu-strip mode** ("everywhere" in the rules below): an always-available strip over ordinary menus. Cards start collapsed (header only). There is no ready state and no song to start.
- **Song mode**: a dedicated full-screen setup over the song/difficulty screen. Cards start open, each player picks an instrument and difficulty, readies up, and when the band is decided the strip slides away and the song starts.

---

# Part A — Behavior Rules

## A1 When it appears

- Menu-strip mode appears over a menu screen only when that screen is the current top menu, is marked as supporting the Overshell, and is active in the hierarchy. The supporting screens are: Main Menu, Music Library, History, Content (Store), Career List, Career, Game Modes, Venue Select, and Instrument Select. The Profile List screen does not support it. The song/difficulty screen does not support it as a menu-strip host either — song mode is opened directly by that screen, not by the host rule.
- If the top menu stops supporting the Overshell (navigating to a non-supporting screen, or the menu scene is disabled), the strip closes completely. Coming back to a supporting screen reopens it fresh.
- Opening, closing, or switching between supporting menus does not reset who sits where: each player returns to their last seat (see A5).
- In song mode, the strip is open exactly while the difficulty screen is open. Leaving that screen (backing out, or the song starting) closes it.
- While the global Settings or Filters panel is open over a menu-strip, the strip hides: footer and cards disappear, pending joins are dropped, joining cards are cancelled and removed, and open cards collapse. Closing the panel brings the collapsed strip back; cancelled joining cards do not come back.
- Neither mode's cards can be clicked while a modal dialog is showing, while the strip is hidden, or (song mode) while the song is starting. Joining by controller press is likewise blocked in those states.

## A2 The band of cards

- There is a row of seats, left to right. Each seat is either occupied by one player's card or empty. There are always at least 4 seats, and (when nobody is joining) exactly one spare empty seat beyond the occupied ones, up to the seat cap described in A3. The spare seat, when it exists beyond the minimum 4, is drawn as a narrow add-tab instead of a full card.
- Every player already in the game when the strip opens gets a card, seated in their remembered seat if that seat is still free, otherwise in the first free seat in order. Focus (the highlighted card used by mouse/keyboard in song mode) starts on the first occupied seat.
- Players added to or removed from the game while the strip is open gain and lose cards to match, in the first free seat (or a new seat at the end if none is free). A player removed from the game forgets their remembered seat; a player who merely leaves the strip keeps theirs.
- A card's border is its profile's chosen color. Joining cards always use the default blue. In song mode the focused card's border is brighter than the others; in menu-strip mode all borders are equally bright. If a keyboard profile is connected, no card is highlighted in song mode.

## A3 Joining

- Maximum band size is 32 players. When the game already has 32 players, empty seats show "Full (32 of 32)" instead of the join prompt, and no new joins happen.
- Pressing a button on a controller (or MIDI device) that belongs to nobody queues a join. Queued joins are processed on the next frame in press order: each queued device that is still free and while the band has room joins with a profile (below), becomes a joining card in a free seat, and the prompt/seat layout updates. Ignored devices never queue. Devices already taken by a seated player never join.
- Clicking an empty full-size seat joins a player into exactly that seat, with no device. This is a *controllerless click-join*, and it matters later (A4): such a player is forced to Vocals when they pick a profile.
- Clicking the narrow spare add-tab does the same seat-join into the spare seat.
- A join by device picks its profile as: the profile already associated with that device if any, otherwise the most recently used non-bot profile that is not already taken in the game. If no such profile exists, nobody joins. A seat-join (no device) picks: free profiles preferred in the order non-bot before bot, then most recently used first; if none is free, nobody joins.
- A joining card starts on the Choose Profile screen. It is not yet playing: it does not count as decided, sing, or use microphones.

## A4 Choosing a profile — a steal is usually a swap

- The profile picker lists every profile that can be taken: a profile is blocked only if another seated, non-joining card holds it with a controller assigned. Profiles held only by joining or controllerless cards can be taken.
- Picking a free profile: the joining card's temporary player is replaced by a real player for that profile, keeping its live controller if that controller still matches, otherwise the join device becomes a session-only controller (and if there is no live device at all, the join device is remembered as dropped for later reconnection). The card stays a joining card and re-runs its starting rules (A6).
- Picking a profile held by another card is a **swap, not a theft**, when the holder may stay seated: the holder takes over the picking card's previous profile (with its own controller), and both cards are reset to their starting screens. Only when the holder is a bot or a replay does the holder leave the strip entirely and the picking card simply takes the profile.
- Picking the profile the card already has still succeeds and re-runs the starting rules.
- A successful pick by a non-bot claims the profile for its player and saves the profile list. A failed pick (profile became unchoosable) rebuilds the picker so the list is current.
- The picker's first focus is the row for the card's current profile, or the Bots row if the current profile is a bot and that row exists; otherwise the first row.
- Bots live behind a Bots row showing how many are available ("{0} available"). The bot picker lists choosable bots by name, then a Cancel row.
- "Ignore This Device" appears only on a joining card that arrived by device. Picking it ignores that device for future joins, drops the joining card, and toasts "Device ignored. You can see and restore ignored devices in Settings".
- "Drop Out" (on the profile picker and on the main screen) removes the card's player and frees the seat. Backing out of the profile picker, or backing out of the instrument screen when that screen is the card's home, also drops out.
- Controllerless click-join special case: a card that joined by clicking a seat (no join device), is not a bot, and has no controller assigned is forced to the Vocals game mode when it picks a profile, even if the picked profile was set to another mode. The mode change is announced like any part change. In song mode it then goes straight to Playing with options collected, without auto-selecting an instrument first.

## A5 Seats, focus, and moving

- Seat memory: whenever seating settles (open, join, leave, move, add, profile change), every seated player's seat index is remembered for the rest of the game's run, across strip closes and scene rebuilds. On reopen, saved seats are restored first (in player order), then remaining players fill the first free seats left to right.
- Seat count settling: total seats = the larger of 4 and (occupied + spare), where spare is 1 when nobody is joining and 0 while anyone is joining. Empty seats are always moved to the end of the row. A seat is a "spare seat" for display only when the row has more than 4 seats and that seat is empty (in practice, the trailing tab).
- Focus moves to the nearest occupied seat in the requested direction, skipping empties, and does not wrap. Removing the focused card moves focus to the nearest occupied seat to its right, else to its left. Adding the first card to an empty band focuses it.
- A card can move one seat left or right only if the destination is inside the row and is not a spare seat. Moving swaps the two seats' cards, saves the profile list, and keeps focus on the moved card. The Position screen's Move Left/Move Right rows are enabled exactly when that move is legal; after a successful move the selection stays on the same-direction row if still legal, otherwise it switches to the opposite row.

## A6 How a card starts (initial phase)

When a card is created, a profile is picked, or a player is added externally, its starting phase is decided:

- Menu-strip mode: always starts as a Playing card, collapsed, on the Main screen. No instrument logic runs.
- Song mode, in order:
  1. If the song run is a career run and the profile is a bot, the card starts on the Sitting Out screen, locked: its only row is disabled and it counts as locked-out sitting out (A8).
  2. Else if the profile's preferred instrument, or failing that its current instrument, is both offered by this song and pickable by this player right now, that instrument is auto-selected, options are collected, and the card starts Playing on Main.
  3. Else if any instrument is pickable, the card starts in the Picking Instrument phase on the Instrument screen as its home screen.
  4. Else (nothing pickable) options are collected and the card starts Playing on Main anyway — its ready blocker will explain why it cannot ready (A8).

## A7 Picking instrument, difficulty, and input mode (song mode)

- The song's instrument list is computed once when song mode opens: every instrument any game mode offers for the current song (excluding the Menu and Pro Guitar modes, and excluding the plain Vocals and Harmony instruments), in enum order, keeping only instruments that every song in the set has a chart for. Drum charts convert between 4-lane, 5-lane, and Pro Drums; Party Vocals counts as present when a harmony chart resolves.
- An instrument is *pickable* for a player when: for vocal instruments, only Party Vocals counts, the player's mode is Vocals, and the player is a bot, already has a microphone, or any microphone is connected at all; for other instruments, the player's mode offers the instrument on this song, and the player is a bot or has a controller with gameplay bindings for their mode. It is *playable* when the same holds with "any microphone connected" disallowed. Pickable determines what the picker lists and what the Main screen offers; playable determines ready blockers and whether a card counts as sitting out.
- The picker lists pickable instruments with the player's native-mode instruments first (stable within each group). Each row shows the instrument name, a 6-fret-mode suffix "(5-Fret)" or "(5-Lane)" when a 5-fret instrument is shown in 6-fret mode, and a dimmed tier second line ("{intensity} - {tier name}", "? - Unknown" when uncharted, orange at intensity 5, red at 6+).
- Party Vocals in the picker becomes two chart rows — Solo first, then Harmony — instead of one instrument row. The first singer in seat order (the vocal leader, A9) sees both; every later singer sees only the leader's chart row. A chart row is enabled only when every song in the set can play that chart. A failed pick attempt rebuilds the picker in place; a successful pick goes to Playing.
- Picking a non-vocal instrument sets it current, and updates the saved preferred instrument only if the old preference was also offered by this song. Picking a vocal chart as leader saves it as the leader's own chart preference; picking as a follower never overwrites their saved preference.
- After any successful instrument pick: an engine preset the player's mode does not allow is reset to the default preset; the part change is announced (intensity filters reset for that profile, profile-changed notification); the card's modifier and difficulty options are (re)collected; and other ready vocal cards that are now blocked lose their ready state (A8).
- Difficulty options are the difficulties charted for the current instrument in *every* song of the set (vocals: all except Expert+; the Pro Keys instrument: never Beginner; drum conversions count). When options are collected, the current difficulty is moved to the closest available one: searching down from the saved fallback difficulty first, then up. Picking a difficulty sets both the current and fallback difficulty, saves, and returns to the Main screen with the Ready row focused.
- Input Mode is a Settings screen, not a card phase. It lists, in order: 5-Fret Guitar, 6-Fret Guitar, Elite Drums (MIDI Drumkit), 4-Lane Drums, 5-Lane Drums, Vocals, Pro Keys. A bot sees all seven. A human sees their current mode always, plus any other mode they can currently play (controller with bindings for that mode, or Vocals with a microphone assigned or any microphone connected). Picking a mode applies that mode's profile defaults (Vocals runs the vocals migration; other modes set the mode and its first instrument; a disallowed engine preset resets to default), refreshes the player's device mode, and announces the part change. Picking the already-current mode changes nothing but still closes the screen. In song mode only, after a real switch the card tries to auto-select its preferred/current instrument and recollect options if that works; otherwise, if it had chosen an instrument, it is sent to the instrument picker as its home screen. In menu-strip mode no instrument logic runs after a switch.

## A8 Ready, blockers, sitting out, and starting the song

- Ready exists only for Playing cards. A card toggles ready only when it is already ready, or when it has no ready blocker. A blocked toggle attempt rebuilds the card so the blocker is visible.
- Ready blockers (song mode, non-replay players only; menu-strip and replay cards never have one), checked in this order:
  1. Non-vocals mode with no playable instrument: the no-playable-instruments text, shown as a red label at the top of the Main screen in place of the Ready row. The text is: bots → "No {mode} parts"; Vocals with a microphone → "No {mode} parts"; Vocals without → "No microphone assigned"; other modes without a controller → "No controller assigned"; with a controller but no bindings for the mode → "No bindings for {mode}"; otherwise "No {mode} parts".
  2. Vocals mode when the song has no Party Vocals instrument: "No vocals part", top label.
  3. Vocals mode while the player is missing a microphone: "No microphone assigned", shown in place of the Microphones row body (red, wrapped).
  4. Vocals mode with more than 7 microphones counted (bound plus unresolved): "Vocals supports up to seven microphones per profile.", in place of the Microphones row body.
  5. Vocals mode when the leader's chart cannot be played by every song: "Selected vocal chart unavailable", in place of the Instrument row body.
- Any blocker hides the Ready/Unready row. A card that is already ready never shows a blocker on its Main screen.
- When a band change can block a ready vocalist — an instrument pick, an input-mode switch, finishing microphone setup, or any seating change other than opening — every *other* ready vocal card that now has a blocker silently loses ready. Ready non-vocal cards are never auto-unreadied this way (their blocker can only appear via their own actions, which rebuild them).
- Losing a microphone (disconnect, removal, binding change) also un-readies a ready vocalist who is now missing a microphone.
- How a card counts for band readiness, in order:
  - On the Sitting Out screen: sitting out — locked if a career bot, plain otherwise.
  - On the Instrument screen with nothing playable: sitting out if that screen is the card's home, otherwise "stuck" (a pushed picker with nothing to pick).
  - Song mode, on Main with nothing pickable: sitting out.
  - On Main, ready, and unblocked: ready.
  - Anything else: undecided (still has to act).
- The band can start when at least one card is ready and no card is undecided. Sitting-out cards (including plain sitting out) do not block the start. The Confirm (Green) action is disabled only when no card can still confirm — that is, the band is empty, or every card is stuck or locked-out. A single plain sitting-out or undecided card keeps Confirm enabled.
- When the band can start, the song starts immediately (no extra confirm): input is blocked, the strip slides down off screen, and only then the song load is invoked. During the slide-out nothing on the strip responds.

## A9 Vocal leader and charts

- The vocal leader is the first card in seat order that has chosen an instrument, is not a replay, is in Vocals mode, and is not sitting out. For any given singer, their leader is the first such singer strictly before them, or themselves if there is none.
- Later singers follow the leader's chart preference for this session: their Instrument row shows the leader's resolved chart (with "(following {leader name})" appended), a "(fallback)" suffix when the requested chart resolves to a different chart on the current song, and only the leader may change the preference (A7). A follower's own saved preference is never overwritten by following.
- When the song starts, the leader's modifiers are shared to every other non-sitting-out vocalist for this session only (their saved modifiers survive).

## A10 Microphones

- A card uses microphones only when its profile mode is Vocals, it is not a bot, and it is not a replay. Only such cards get a Microphones row, a missing-microphone reading, and microphone screens.
- The Main screen's Microphones row body summarizes bound microphones: "No microphones" when none are bound, else "{count} connected" counting bound microphones only (unresolved saved ones are shown separately as a warning label, A11). A player counts as *missing a microphone* when in Vocals or Party Vocals mode, not a bot, not a replay, and with no microphone bound. A missing-microphone card gets its Microphones row as the default focus.
- The Microphones screen prompt, in priority order: microphone limit reached (bound plus unresolved ≥ 7) → "Vocals supports up to seven microphones per profile."; no microphones connected at all → "No microphones connected"; this card is the tap owner (below) with free microphones metered → "Tap the top of your mic to add it"; this player already has microphones or this card is tap owner → no prompt; otherwise → "Another player is adding mics".
- Tap-to-add: while any card shows its Microphones screen, *listening* metering runs: every non-replay player's held microphones plus every free connected microphone input is metered (sound-server inputs are metered only if no other free inputs exist). Held microphones are muted during listening so taps are seen but not heard. The tap owner is the first listening card in seat order; only the owner can claim taps.
- A tap is a loud hit on a metered microphone: level at or above the microphone sensitivity setting and at least 15 dB above that microphone's tracked noise floor. A second loud tap 0.1–1.0 s after the previous one is a double-tap. A tapped free microphone may be claimed by the tap owner when it is loud enough (within 15 dB of the loudest loud microphone this frame), not suppressed by a sibling channel (below), and the owner is under the microphone limit. With a sibling channel also metered on the same device, the claim is deferred 0.05 s and cancelled if the sibling suppresses it.
- Sibling rule: two metered microphones on the same device (same endpoint or base name) count as the same microphone when either is silent or their recent peaks are within 15 dB. A sibling suppresses a claim when it outranks the tapped one: a free sibling outranks when it is loud on a lower channel; a held sibling outranks when the tapped mic is free, when the listener holds the sibling, or when it is loud on a lower channel.
- Taking a held microphone needs a double-tap, the same loudness and sibling rules, the claimant under the limit, and the current holder not ready (a ready holder's microphone cannot be taken). The microphone is transferred to the tap owner; whether a saved binding is matched depends on whether the tapped microphone id is uniquely connected.
- The Microphones screen lists bound microphones first (in bound order, each a meter row), then unresolved saved microphones (each with a "Missing" header). A microphone's displayed name uses its full display name when a sibling channel is also held or saved, otherwise its base name, in both cases through the shared microphone display-name formatting.
- Removing a microphone is a two-step confirm on its row: the first pick turns the row's body into "Remove {name}?" in the warning color; picking it again removes it (bound: metering for it closes and it is unbound; saved-missing: the saved binding is removed), saves bindings, and refreshes all cards. Moving the selection away, pressing Back, or rebuilding the screen cancels the prompt and restores the name. Back on the Microphones screen cancels a pending removal first; a second Back (or Done) leaves, runs microphone-setup finishing (A7's auto-select attempt in song mode for Vocals cards), and returns to the row that opened the screen.
- When nobody is on a Microphones screen but the strip is visible, *ambient* metering runs instead: only seated players' microphones are metered, with normal monitoring at the global vocal-monitoring setting. Closing the strip stops all metering and restores held microphones' monitoring. Any microphone change (claim, take, remove, connect/disconnect) saves bindings and refreshes cards; a ready vocalist left missing a microphone loses ready.
- Held-microphone rows show a live level fill (0–1, lower is quieter); the card header also reacts to the loudest bound microphone's level (A13).

## A11 Warnings and labels on the Main screen

- If a microphone-using player has unresolved (saved but not currently connected) microphones, and there is no ready blocker, the Main screen shows a red warning label above the Ready row: "{bound} of {bound + unresolved} bound microphones are available. Missing: {comma-separated names}. Reconnect them or remove their bindings in profile setup." It is not selectable.

## A12 Screens, navigation, and Back

- Each card has a home screen by phase — Joining → Profile Picker, Picking Instrument → Instrument, Sitting Out → Sitting Out, Playing → Main — and a stack of screens pushed on top of home. Closing a pushed screen returns focus to the exact row that opened it. Returning home from a pushed screen can focus a named row (used for Ready after picking a difficulty).
- Screen order is fixed per screen (Part B5). Focus defaults: a screen may mark one row as its default; reopening a screen tries, in order: the row it was opened from, then the default row, then the first selectable row. Rebuilding the same screen in place keeps the current selection and any in-progress stepper edit; when the kept row no longer exists, the default/first rule applies. A newly opened screen scrolls to the top; a rebuilt screen keeps its scroll except as needed to reveal the selection.
- Controller input in song mode: Up/Down move selection (or step an editing stepper: Up increases, Down decreases), Green confirms, Red goes back, Left/Right step a selected stepper row and otherwise do nothing for a controller player. Left/Right from the mouse/keyboard (no player) move card focus instead. Red at a card's top level exits the difficulty screen instead of reaching the card: top level means home screen and (not joining, and either not ready or not Playing). A joining card never exits this way — its Red drops out. A player whose profile cannot control menus can still drive their own card in song mode, but their Red cannot exit the screen.
- Menu-strip mode intercepts menu input instead: Start toggles the acting player's card expanded/collapsed (joining cards ignore Start). While a player's card is expanded, that player's Up/Down/Green/Red/Left/Right all go to the card and nothing reaches the host menu. A collapsed card's player who cannot control menus presses Green to expand their own card. Green/Red from anyone are swallowed (blocked from the host menu) while any controller-assigned card is expanded and not sitting out — including joining cards. Input is never intercepted while the strip is hidden or a dialog is showing.
- In both modes, a player whose profile has Overshell Control off never resolves to a card from controller input; the mouse still can (mouse resolves to the focused card in song mode; in menu-strip mode each card is clickable regardless).
- Back, per screen (after cancelling a stepper edit, which Back does first when a stepper is being edited):
  - Profile Picker, or Instrument as home screen: drop out (card and player removed).
  - Main: if ready, un-ready; otherwise collapse (menu-strip only — in song mode a non-ready Main card is at top level, so Red exits the screen and never arrives here).
  - Sitting Out: open the instrument picker (no-op when locked).
  - Microphones: cancel a removal prompt, else leave the screen.
  - Any other pushed screen: pop back to the previous screen, focusing the row that opened it.
- Mouse: clicking a card's rows activates them normally through their own buttons. Clicking the header area (outside the rows) of a pushed screen collapses the card (menu-strip only) or, on the Profile Picker, drops out. Clicking a ready card anywhere un-readies it. Clicking a collapsed card anywhere expands it. In menu-strip mode, clicking the header of an expanded Main card goes back (collapsing it). Hovering a row selects it and, in the strip, focuses that card; mouse wheel scrolls the card's rows. Clicking a stepper row's left half steps down, right half steps up.
- Stepper editing: confirming a selected stepper row enters edit mode (its body turns ready-cyan); while editing, Up/Down step the value, Left/Right also step, Green or Back exits edit mode without leaving the screen, and moving the selection away exits edit mode. Confirming a non-stepper row activates it.

## A13 Live activity feedback

- While the strip visibly shows cards, raw controller activity of seated players lights up their own card: a button press (not release) pulses the header and lights the border/name; holding any button keeps it lit until all are released. Axis movement counts only after moving at least 0.2 (single axis) or 0.25 (vector) from the last reported value. Noisy controls, editor-frame events, devices not assigned to a seated player, and device disconnects produce no activity (disconnect also clears held state).
- A microphone level of 0.25 or more also lights the card; from 0.25 to 0.9 the header grows up to half its punch size. The header punch (scale to 1.05) combines button pulses and microphone level, whichever is larger, and relaxes when both subside.

## A14 Leaving, hiding, and reopening

- Closing the strip (mode switch, host change, song-mode screen exit, or destruction): joining players are disposed and their cards discarded; seated players stay in the game; all seat, focus, and microphone-listening state is forgotten for the session; metering stops; footer, help-bar offset, and input subscriptions are torn down. Seat memory (A5) survives closing.
- Hiding (menu-strip only, Settings/Filters open): same joiner cancellation as A1, expanded cards collapse, but seats and players are kept; unhiding shows the collapsed strip again with the same seats.
- Reopening rebuilds cards from the game's current players and re-runs starting rules (A6) for each. Nothing about a previous session's phases, screens, readiness, or selections survives except seat positions.
- Song start is the one close that first animates: ready state is frozen, sitting-out flags are stamped onto players, vocal modifiers are shared (A9), input is blocked, cards slide off, and only on slide completion is the song load invoked. Closing by any other route during that slide cancels the slide and the pending start.

---

# Part B — Buildable Detail

## B1 Hosts, lifecycle, layout contracts

- One strip instance lives for the whole menu scene, hosted by the menu system. It has two opening paths, which first close any current session:
  - *Menu-strip open*: shown when the top menu supports the Overshell and is active. Hidden (not closed) while Settings or Filters is open. Closed when the top menu no longer supports it or the menu scene disables.
  - *Song open*: opened directly by the difficulty screen on enable (with that screen's difficulty-ring template, a start-song action, and an exit-menu action), closed on disable. This screen's own menu entry is marked non-supporting, so the menu-strip rule never also claims it.
- Footer contract: while the strip shows cards, a footer bar of height **54** sits at the bottom; the help bar's bottom offset becomes footer height × canvas scale factor (in screen pixels), and every registered bottom-inset surface re-lays-out. When hidden or closed the offset is 0.
- Bottom insets: surfaces that must clear the bottom chrome carry an inset with authored margin **0**. The inset's bottom offset = margin + (help-bar height if it reserves the help bar + visible strip height), divided by its canvas scale factor. Inset hosts and reservation: Music Library (does **not** reserve help bar; instead its own spacer reserves help-bar height + 54), History, Career List, Career, Venue Select, Instrument Select (reserve help bar). Main Menu, Game Modes, and Content/Store support the strip but have no inset; they rely on the help-bar offset alone.
- All other menu screens keep their own layouts; the strip overlays the bottom of the screen and cards grow upward over menu content. The strip's own canvas sorting order is **107** (captured as its base order from the prefab; an open card in menu-strip mode raises it to 107). The footer canvas sorting order is **102**. The strip root is a full-width rect (size delta −86 × −177 against its parent) with a rect mask whose bottom padding is **103**, clipping cards as they slide from below.
- Open/close/hide semantics are exactly A14/A1. Reopen starts from current players only.

## B2 Data consumed

Persisted profile fields read and written (functional definitions):

- Identity/presentation: profile id, name, avatar image, bot flag, last-used time.
- Part: game mode; current instrument and preferred instrument; current difficulty and difficulty fallback; party-vocals chart preference (Solo/Harmony); current modifiers (flags) plus profile range-enabled flag and open-lane display type (Never / IfChartContainsOpens / Always).
- Highway: note speed, highway length, lefty-flip flag.
- Presets by id: engine preset, note-theme preset, highway preset.
- Permissions: can-control-menus, can-control-overshell (both default true on new profiles; the Overshell Control setting is editable only outside the Overshell, in the profile editor).
- Border-color pick per profile id, stored beside the profiles file in `border_colors.json` (8-color palette, B8); an unknown/absent pick means the default (Blue).

Per-player (session) state read: assigned controllers (any, and with gameplay bindings for a given mode), bound microphones, unresolved saved microphones, dropped join device (remembered on swap), replay flag, sitting-out stamp. Device-info rules used: has-controller = any controller assigned (including session-only); has-microphone = at least one bound microphone; missing-microphone as defined in A10; microphone count = bound + unresolved.

External state read: the game's player list and profile list (order matters: profile order is the storage order), free/taken profile and controller queries; connected microphone inputs and their display names; global settings for microphone sensitivity and vocal monitoring; dialog visibility; help-bar height/offset; whether a keyboard profile is connected; the current song, the setlist's songs, per-song instrument charts and tier values; preset containers (default then custom presets, by id lookup). Writes back: profile edits + profile-list save on difficulty/modifier/toggle/stepper/preset border-color changes and on seating/profile changes; bindings save on any microphone change; player order is re-set to seat order whenever seating syncs.

Song context: the chosen song, the full song list it was picked from (one for a single song, many for a setlist), and whether this is a career run. Menu-strip mode has no song (empty list, no current song, not career).

## B3 Reference tables

Card screens, in the order a reader meets them (home screen by phase in A12; pushed screens in B5):

| Screen | Reached from | Home for phase |
|---|---|---|
| Profile Picker | Joining home | Joining |
| Bot Picker | Bots row on Profile Picker | — |
| Main | Playing home | Playing |
| Difficulty | Difficulty row on Main | — |
| Instrument | Picking home; Instrument row on Main; Sitting Out row | Picking Instrument |
| Adjustments | Adjustments row on Main | — |
| Modifiers | Modifiers row on Adjustments | — |
| Accessibility | Accessibility row on Adjustments (only when options exist, B5) | — |
| Open Lane | Open Note Lane row on Modifiers (Pro Keys only) | — |
| Sitting Out | Sitting-out phase home | Sitting Out (locked career bots, and instrument-less fallbacks per A6/A8) |
| Position | Position button on Settings | — |
| Settings | Settings button on Main | — |
| Highway | Highway row on Settings (non-Vocals modes only) | — |
| Input Mode | Input Mode row on Settings | — |
| Engine Preset | Engine Preset row on Settings (when available) | — |
| Note Theme | Note Theme row on Highway (when available) | — |
| Highway Preset | Highway Preset row on Highway (when available) | — |
| Microphones | Microphones row on Main (microphone users only) | — |

Game modes offered on the Input Mode screen, in display order: FiveFretGuitar "Guitar (5-Fret)", SixFretGuitar "Guitar (6-Fret)", EliteDrums "MIDI Drumkit", FourLaneDrums "Drumkit (4-Lane, Pro)", FiveLaneDrums "Drumkit (5-Lane)", Vocals "Vocals", ProKeys "Keys (5-Lane, Pro)". (Pro Guitar and Menu modes are never offered.)

Difficulties, display/enum order: Beginner, Easy, Medium, Hard, Expert, Expert+ (localized height names in B7).

Instruments and native modes (for picker ordering and native-first sort): FiveFretGuitar/Bass/Rhythm/CoopGuitar/Keys → FiveFretGuitar mode; SixFret* and SixLaneKeys → SixFretGuitar; FourLaneDrums/ProDrums → FourLaneDrums; FiveLaneDrums → FiveLaneDrums; EliteDrums instrument does not exist as a separate enum value (Elite mode offers FourLaneDrums, ProDrums, FiveLaneDrums); ProGuitar 17/22-fret guitar/bass → ProGuitar (never offered in song instruments because Pro Guitar mode is excluded at collection); ProKeys → ProKeys; Vocals/Harmony → Vocals; PartyVocals → PartyVocals. A mode's possible instruments for a song: SixFretGuitar offers its six 6-fret instruments plus the five 5-fret equivalents; EliteDrums offers only FiveLaneDrums when the song has it, otherwise FourLaneDrums + ProDrums; every other mode offers its fixed instrument list (FiveFret: Guitar, Bass, Rhythm, Co-op, Keys; FourLane: FourLaneDrums, ProDrums; FiveLane: FiveLaneDrums; ProKeys: ProKeys, Keys, FiveFretGuitar, FiveFretBass, FiveFretRhythm, FiveFretCoopGuitar; Vocals: Vocals, Harmony, PartyVocals; PartyVocals mode: PartyVocals).

Possible modifiers per mode/instrument and excusable modifiers come from the profile's mode definition (external catalog; the Overshell only collects, lists, and toggles them). Accessibility modifiers are exactly: Opens To Greens, No Kicks, Unpitched Only, Range Compress. Open-lane display types in catalog order: Never, IfChartContainsOpens, Always.

Border-color palette, in stepper order (index 0 is the default): Blue `#007AB8`, Orange `#FF8A1F`, Magenta `#FF3DA5`, Lime `#8FE33B`, Violet `#A070FF`, Yellow `#FFD23F`, Red `#FF4D4D`, Mint `#3DFFB0`.

Preset option lists: engine/note-theme/highway-preset containers list default presets first, then custom presets, in container order. Engine allowlist by mode: Solo Taps engine → FiveFretGuitar only; Casual engine → FiveFretGuitar, Vocals, or SixFretGuitar; Precision engine → every mode except ProKeys; all other engines → every mode. Note-theme and highway presets: no mode restriction.

## B4 Visual design

Units below are prefab/UI units. Colors as hex (alpha where relevant).

**Strip anatomy, bottom to top**: footer background (black, full width, height 54 at runtime) → seat row (cards and join slots side by side, centered as a group) → each card grows upward from the footer line. The strip rect is masked at the bottom (padding 103) so cards sliding in from below are clipped until they pass the footer.

**Seat layout formula** (strip width W, seat count N, spare count S, non-spare count C = N − S): gaps total `8 × (N − 1)`; card width = `min(460, (W − gaps − 72 × S) / C)`; spare (add-tab) width = **72**; the whole row is centered: first seat's left edge at `−(C × cardW + 72 × S + gaps) / 2`, seats laid left to right with 8-unit spacing. A seat's frame sets its root's x-center and width only; height comes from the card content (or the join slot's authored 157 height).

**Card anatomy** (top to bottom): header row (avatar or instrument icon + heading text) → scrollable rows viewport → (collapsed: nothing below header). Card background is a rounded-square sprite tinted `#13253D` at full opacity. Card vertical layout padding: left 2, right 2, top **54**, bottom **121** expanded; collapsed bottom padding is 121 − 18 = **103**, so a collapsed card's height is 54 + 103 = **157** (= the join slot's authored height, so collapsing and joining line up). Rows layout spacing **2**, no padding, force-expand width.

**Header**: horizontal layout, spacing `10 × iconScale²` where `iconScale = clamp01(cardWidth × 0.25 / 38)`; bottom padding 6. Icon/avatar target size **38** × iconScale (min/max/preferred all set to it); the icon shows only when the card is at least **110** wide and a sprite exists. A valid profile avatar is center-square-cropped into a sprite shown inside a circle mask (flipped vertically in profile rows, not in the header); otherwise the mode's instrument icon resource (`InstrumentIcons[{mode resource name}]`) shows, or nothing when the mode has no icon. Heading text: profile name normally; "Choose Profile" on the Profile Picker and "Bots" on the Bot Picker (no avatar/icon then). Heading color is the card prefab's authored heading color, except a ready profile's heading is ready cyan `#00D3FF`. Heading font: autosize min 6, max 26 (card variant). Header text fitting (shrink-to-fit within card width minus `40 × iconScale²` margin) is shared header behavior; exact shrink is inspector/runtime text behavior, not Overshell-authored.

**Border**: a full-card border image behind the card art. Rest color = profile color × brightness (focused **0.75**, unfocused **0.5**, alpha preserved). Lit (activity) color = full profile color. Joining cards always use default blue `#007AB8`; others use their palette pick (B3).

**Row kinds and heights**:

| Kind | Prefab role | Height | Text |
|---|---|---|---|
| Normal button (single-line body) | OvershellItem variant of the shared DifficultyItem | preferred **52** | header/body 26, autosize min 13, ellipsis, no wrap |
| Two-line link row (header + body) | same | forced **72** (or formula below) | header 18 / body 28 compact (min = half), ellipsis unless wrap requested |
| Ready button (Ready/Unready) | OvershellItemGreen variant | 52 | green-family text `#17E289` (authored on the body's font color) on a plain filled background (sprite cleared, white tint) |
| Small button (Drop Out, Cancel, Ignore This Device) | OvershellItemSmallRed variant | 52, body font base **18.85** in the Overshell variant (shared red variant base is 18) | text `#F32B37` |
| Instrument button | OvershellInstrumentItem variant (+ shared ring row when a ring template exists, song mode only) | **72 + ringRowHeight(40, instrumentCount)** | as two-line row; ring row height = `rows × 40 + (rows − 1) × 6 + 8`, rows = 1 up to 6 rings, then `ceil(count / 6)` |
| Profile button | OvershellProfileItem variant | preferred **64** | name 26 autosize; avatar at left (below) |
| Stepper row | OvershellStepperItem variant | preferred **72** | header/value compact; value rendered as `<  {value}  >` |
| Meter row (held microphone) | OvershellMeterItem variant (+ level fill) | shared item height (authored rect 483 × 96.9 in variant source; layout preferred comes from the shared meter item) | body 26 autosize |
| Toggle row | OvershellModifierItem variant of shared ModifierItem | shared modifier-item height (authored rect 483 × 60) | title 25 autosize; check box graphic (Toggle sprite, checked/unchecked sub-images) |
| Label (prompt/title/warning) | OvershellItem as title | 52 unless a height is given (no-playable-instrument label and settings titles use 72 / wrapped growth) | compact 20 (min 10), warning labels in `#FB443F`; wrapped labels: min font 4, wrap on, overflow |

- Wrapped growth: a row marked wrap-if-long whose single-line preferred width exceeds its actual width wraps to two lines and grows by **20** (72 − 52) over its base height. "Base height" always means the row's preferred height at creation.
- Adjustments row height: `72 + max(0, summaryLineCount − 1) × 34`.
- Two-line rows default to 72 wherever B5 says two-line; the Difficulty, Modifiers, Accessibility, Microphones, Highway, and preset-setting link rows are two-line rows.
- Divider: every row after the first carries a divider image at its top (color `#007AB8` at alpha 0.3), thickness `1 / canvasScaleFactor` (one screen pixel), sized when the screen build finishes. The dividers above and below the selected row are hidden; all others show. There is no divider on the first row.
- Disabled rows (not interactable): whole-row alpha **0.3**, no raycasts, not selectable, no divider hiding exception (they still count as rows for divider placement; selection never lands on them).
- Current-value marking (picked option rows, difficulty row): body text in ready cyan `#00D3FF`, and the row becomes the screen's default focus.
- Editing stepper: body text in ready cyan `#00D3FF` while editing; cleared on exit.
- Warning text (blockers, missing-microphone warning, removal question, Ignore This Device at rest): `#FB443F` for blockers/questions; Ignore This Device uses accent `#FF8C1A` at rest and white when selected.
- Selected row visuals (highlight background sprite, text tint on selection) are the shared navigatable-button visuals (inspector-set on the shared item prefab); the Overshell layers only the colors above. A recreation must reuse those shared visuals or match them by eye (B9).
- Meter fill: a plain fill image `#2DD9FE` at alpha 0.35 (`#2DD9FE59`) whose right anchor is the clamped level 0–1, stretching from the row's left edge.
- Scrollbar: a shared scrollbar prefab instance pinned right (width 15 authored, resized at runtime to `min(15, cardWidth × 0.08)`); when content is taller than the viewport, the rows' right padding becomes `ceil(scrollbarWidth)`, else 0.
- Viewport fade: a rect mask with vertical softness **28**; at rest the mask padding pulls in by −28 at the bottom when scrolled to the bottom (within 0.5) and at the top when at the top (within 0.5), producing a fade only on the side with more content. (Padding values are −softness on the non-scrollable side, 0 on the scrollable side.)

**Avatar fitting (profile rows)**: full size = row base height (64) − 12; shown size = `min(fullSize, cardWidth × 0.25)`; scale = shown/full; edge inset = `12 × scale`; gap = `6 × scale`; the row's horizontal layout padding on both sides = `ceil(edge + shown + gap)`. Real avatars are square-cropped sprites flipped vertically; fallback avatars are the generic/bot sprites (no flip). Rows allow tiny text (min font 4) after avatar fitting.

**Card fitting**: on every rebuild and resize: wrapped rows re-measure; viewport preferred height = `min(contentPreferredHeight, max(52, stripHeight − cardPaddingVertical))` where stripHeight is the strip rect's height and padding vertical is 175 expanded / 157 collapsed; then scrollbar fit, forced layout rebuild, scroll-to-selection. Collapsed cards fit with the collapsed bottom padding.

**Join slot anatomy**: full-size slot (157 + authored card rect 483 × 157 source): background rounded-square black at alpha 0.98, border image default blue `#007AB8`, centered prompt text 18 autosize (min 15, max 30), hidden add-tab text 36. Spare slot: same card, prompt hidden, add-tab both-mark ("+") label shown (the add-tab label's authored text is set in the prefab; recreation shows the same mark). Slot root pivot is center-bottom; cards replace it in place on join.

**Animations** (all unscaled-time, OutCubic unless noted):

| Motion | Duration | Distance/easing |
|---|---|---|
| Card rise from below / screen-change rise (grow up keeping top edge) | 0.3 s | from offset −900 (off-screen) or computed top-edge offset |
| Card fall on screen change (shrink viewport to new height) | 0.3 s | from `newHeight + offset` down to new height, layout rebuilt each frame |
| Collapse slide-down | 0.3 s | anchored Y from 0 to `collapsedHeight − currentHeight` (up to −(height−157)) |
| Seat shift (move + resize together) | 0.3 s, delay per B6 | anchored X and width to the new frame |
| New join slot rise | 0.3 s after its delay | Y −900 → 0 |
| Leaving card / slot slide-off, song-start slide-off | 0.3 s | Y → −900, InCubic; song-start holds 0.3 s before all slides begin (sequence length 0.3 s total) |
| Header punch out / back | 0.08 s / 0.14 s | scale to 1.05 (OutCubic), back to 1 when released |
| Activity lit fade (border + name) | 0.08 s | OutCubic color tween |
| Hold-lit delay after a pulse | 0.1 s | lit held this long after the last pulse unless held/lit by mic |

Seat-shift delays: shift delay = 0.3 s when a card was removed or the change is Left, else 0. Join-slot rise delay = 0.3 s when a card was removed; else Joined → 0.6 s, Left → 0.3 s, ProfileChanged → 0.3 s, otherwise no rise animation (new slots for Opened/Added/Moved appear in place, except Moved reuses displaced slots). A seat shift that moves/resizes by less than 0.5 units snaps instantly.

Arrival animation: a Joined card starts at its replaced slot's rect, then animates from that top edge with its new content height. Other arrivals rise from −900, except in menu-strip mode arrivals that are not Added (e.g. profile-change replacements already have views; external adds do rise). Opening (either mode) plays no seat-shift animation; arrivals on open rise from below in song mode and in menu-strip Added only.

**Focus/selection visuals**: selected row uses the shared highlight (B4 above); dividers hide around it; the card border brightness marks the focused card (song mode) — in menu-strip mode every card border is at focused brightness.

## B5 Screen-by-screen spec

Conventions: "Default" = the row marked as the screen's default focus (selection fallback order in A12). "Current" = cyan body + default (B4). Link rows are two-line (header over body) unless stated. Small rows are the small-red prefab. Every screen ends with the rows listed; a Done row, where listed, closes the screen.

**Profile Picker** (home while Joining; header "Choose Profile", no avatar):
1. Device label (only with a join device): the device's display name, non-selectable label.
2. One profile row per choosable non-bot profile, sorted by last-used descending, then name ascending (case-insensitive, current culture). Avatar + name. Default: the row matching the card's current profile.
3. Bots link row (only if at least one choosable bot): header "Bots", body "{0} available". Default if the card's current profile is a bot (overrides step 2's default only in that case, since bots have no row in step 2).
4. Ignore This Device small row (only with a join device): accent `#FF8C1A`, white when selected. Picks A4's ignore.
5. Drop Out small row.
Row clicks pick the profile; header-area click drops out; Back drops out.

**Bot Picker** (header "Bots"): choosable bot profile rows sorted by name ascending (default: current profile's row if present), then Cancel small row ("Cancel"). Picking a bot chooses it; Cancel/Back pops to the Profile Picker focusing the Bots row.

**Main** (home while Playing). If the card is collapsed (collapsed or ready on Main), the body is empty (header only). Otherwise song mode rows:
1. If blocked at the top label: warning label with the blocker text (red, wrapped, non-selectable) — and no Ready row and no missing-microphone warning.
2. Else when unblocked: missing-microphone warning label if applicable (A11, red, non-selectable), then Ready/Unready button (default) — body "Ready" or "Unready". This is the green ready-prefab row.
3. Instrument row (only when a pickable instrument exists): header "Instrument", body = current instrument display (A7/A9 rules, including vocal-chart resolution suffixes, or the chart-unavailable blocker in red wrapped); enabled unless ready. Height per B4 with rings in song mode. Picks: pushes Instrument screen (clears ready first).
4. Difficulty link row (only when a pickable instrument exists): header "Difficulty", body = current difficulty name. Enabled only when not ready and at least one difficulty option was collected.
5. Adjustments link row: header "Adjustments", body = adjustments summary (B6), enabled unless ready, height by summary lines.
6. Microphones link row (only for microphone users): header "Microphones", body = mic summary, or the mic-row blocker in red wrapped. Enabled unless ready. Default if the player is missing a microphone (this overrides the Ready row's default).
7. Settings button: body "Settings", enabled unless ready. Pushes Settings.
8. Drop Out small row.

Menu-strip Main shows only rows 6–8 (no song rows, no blocker concept); a collapsed card shows none.

**Difficulty** (pushed): one plain button per collected difficulty in enum order (Beginner → Expert+), localized names; the current difficulty is Current. Picking sets current+fallback difficulty, saves, and returns Main focusing Ready. Back pops to Main focusing the Difficulty row. (If no difficulties were collected the screen is empty and unreachable because its link row is disabled.)

**Instrument** (home while Picking, or pushed from Main/Sitting Out): pickable instruments in B3 order. Non-vocal rows: display name with suffix and tier second line (A7), height 72, default-marked when it is the current instrument and this is not the home screen. Party Vocals is replaced in place by Solo then Harmony chart rows per A7/A9, height 72, default-marked for the current choice when not home. If nothing is pickable: a wrapped label (height 72) with the no-playable-instruments text; when this Instrument screen is the home screen, the band rows follow it (Microphones row if applicable, Settings, Drop Out — as on Main, with no blocker). Picking success → card becomes Playing at home (Main) rebuilt fresh; failure → rebuild in place keeping selection. Back: home → drop out; pushed → pop to the opener row.

**Adjustments** (pushed): Modifiers link row (header "Modifiers", body = modifier summary B6); Accessibility link row only when the profile has accessibility options (B6) (header "Accessibility", body = accessibility summary); Done. All rows enabled (the parent row's ready-disable applies at the parent).

**Modifiers** (pushed): toggle rows for every collected modifier that is not an accessibility modifier, in collected (enum) order, label = modifier name, state = currently active; then, for Pro Keys only, the Open Note Lane link row (header "Open Note Lane", body = current open-lane display type name); then Done. Toggling applies immediately and saves (B6); Back/Done pops.

**Accessibility** (pushed): when the mode supports range shifts (5-Fret Guitar or Pro Keys), a "No Range Shifts" toggle first (on = shifts off by either mechanism, B6); then toggles for every collected generic accessibility modifier (accessibility modifiers except Range Compress), in collected order; then Done.

**Open Lane** (pushed, Pro Keys): option rows for Never, IfChartContainsOpens, Always (localized names), current marked Current. Picking saves and pops back to Modifiers focusing the Open Note Lane row.

**Sitting Out** (home while Sitting Out phase): one button, body "Skipping This Song", enabled unless locked (career bot). Picking or Back opens the instrument picker as a pushed screen (no-op when locked). Header shows the profile name/avatar normally.

**Position** (pushed from Settings): Move Left button (enabled iff can move left), Move Right button (enabled iff can move right), Done. See A5 for post-move focus.

**Settings** (pushed from Main): rows in order —
1. Input Mode link row (two-line, wrapping body): header = setting title "Input Mode", body = current game-mode name.
2. Highway link row (only when the profile's mode is not Vocals): header "Highway", body wrapped summary: "{speed} speed" (speed formatted `0.0###`, current culture), plus ", {note theme preset name}" when a note-theme setting is available for this profile.
3. Engine Preset link row (only when available, B6): header "Engine Preset", body = current preset name or empty when the preset id is unknown.
4. Border Color stepper row: header "Color", value = current palette color's localized name, shown as `<  {name}  >`. Steps cycle the palette with wraparound, saved immediately.
5. Menu Control toggle row (only when available): label "Menu Control", state = can-control-menus.
6. Position button: body "Position" (single-line), pushes Position screen.
7. Done.
All link rows push their screens and regain focus on return. Availability: the union of setting keys offered by Vocals mode and by the profile's current mode, minus bot-irrelevant settings for bots (B6).

**Highway** (pushed from Settings): Note Speed stepper (header "Note Speed", value formatted `0.0###`; range 0–100, step 0.5), Track Length stepper (header "Track Length"; range 0.1–10, step 0.1), Highway Preset link row when available, Note Theme link row when available, Lefty Flip toggle when the mode supports it (5-Fret/6-Fret Guitar, 4-Lane/5-Lane Drums, Elite Drums) with direct label "Lefty Flip", Done. Stepper changes round to 3 decimals, clamp, and save per step.

**Input Mode / Engine Preset / Note Theme / Highway Preset** (pushed option screens): a wrapped title label with the setting's title ("Input Mode", "Engine Preset", "Note Theme", "Highway Preset"), then option rows per A7/B3 (mode rows are plain buttons with the current mode Current; preset rows list defaults then customs, disallowed engine presets skipped, current preset Current). Picking saves (mode pick per A7) and pops to the parent screen focusing the opener row. Note: the Highway Preset and Note Theme screens show the preset *name* as the row body.

**Microphones** (pushed; header = profile name): optional prompt label first (A10 priority, wrapped), then held-microphone meter rows (B4) in bound order, then missing-microphone rows (header "Missing", body = formatted name, wrapping button) in saved order, then Done (default when the player has any bound microphone). Row picks run the two-step removal (A10). Back cancels removal else leaves; Done leaves. Leaving runs setup finishing and pops to Main focusing the Microphones row.

**Join slot** (empty seat): prompt text centered — "Press to Join", or "Full (32 of 32)" when full; spare seat shows only the add-tab mark. Clicking joins at that seat if allowed (A3).

## B6 Algorithms and exact rules

**Seat settling.** After every seating change: seat count := max(4, occupied + (anyJoining ? 0 : 1)); shrink by removing last empties, grow by appending empties, then move all empties to the end preserving occupied order; remember each occupied player's index. Spare-seat display predicate: seatCount > 4 and seat empty. Player order for the game := occupied players in seat order, re-set on every seating sync; only then are cards settled and the seating change broadcast.

**Saved-seat restore.** On seat-all: size := max(4, playerCount + 1); for each card in input order, if its player's remembered seat exists and is empty, place there; then place remaining cards into the first empty seat in order. Focus := first occupied seat.

**Focus moves.** Focus-to-card: only if seated and different. Directional: nearest occupied from focus+direction stepping by direction. Remove: if the removed card had focus, nearest occupied to the right from its index, else nearest to the left, else none.

**Starting rules per card** are A6. Auto-select tries preferred instrument first, then current; a candidate must be in the song instrument list and pickable (mic help allowed). Collecting options = collect possible modifiers (returns excusable set; active modifiers not in the possible set are removed unless excusable) and collect possible difficulties (below), in that order.

**Difficulty collection and fallback.** Possible := difficulties where every song has a playable difficulty for the instrument (vocals instruments: every difficulty except Expert+; ProKeys instrument: no Beginner; otherwise the song's chart for the instrument or its drum-conversion source: FourLaneDrums/ProDrums may use FiveLaneDrums charts and vice versa). Fallback: start at the saved fallback difficulty and walk down to Beginner for the first possible one; if none, walk up from fallback+1 to Expert+ for the first possible one; if the possible list is empty this walk ends past Expert+ (an undefined difficulty value) — unreachable in the UI because the Difficulty row is disabled with zero options, but a recreation following this algorithm literally reproduces it.

**Modifier summaries.** Listed-modifier gate for the main summary: currentModifiers minus excusable minus accessibility set is non-None. Modifier lines (in collected order): every collected non-accessibility modifier currently active (the gate only decides whether any lines appear; excusable modifiers are not filtered per-line). Pro Keys open-lane lines: Always → "Open Lane Always", IfChartContainsOpens → "Open Lane When Charted", Never → no line. Accessibility lines: "No Range Shifts" when the mode supports range shifts and shifts are off (`!rangeEnabled || RangeCompress active`); then every collected accessibility modifier except RangeCompress that is active. Summary text = lines joined by "\n", or "None" when empty. The Adjustments screen's Modifiers row uses modifier lines only; its Accessibility row uses accessibility lines only. The Main screen's Adjustments row uses both, and its height counts total lines.

**No-range-shifts toggle.** On = `!rangeEnabled || (RangeCompress is possible and active)`. Turning on: rangeEnabled := false, and add RangeCompress if possible. Turning off: rangeEnabled := true, and remove RangeCompress if possible. Saves.

**Setting availability (Settings/Highway rows).** Available := union of setting keys from the Vocals mode's possible profile settings and the current mode's, minus the bot-irrelevant set for bots: Controllers, Microphones, Input Calibration, Menu Control, Overshell Control. Rows gated by availability: Highway link (mode ≠ Vocals, plus the theme suffix needs the theme setting), Engine Preset link, Menu Control toggle, Highway Preset link, Note Theme link. Input Mode, Border Color, Position, and the two highway steppers are unconditional (steppers/toggles still respect their own mode gates: Lefty Flip by mode list in B5).

**Stepper math.** New value := clamp(round(current + direction × step, 3 decimals), min, max); saved immediately per step. Note Speed: step 0.5, min 0, max 100. Track Length: step 0.1, min 0.1 (the Overshell's stepper minimum; the profile editor's absolute clamp is 0.001), max 10. Display format `0.0###` in the current culture. Border Color: index := wrap(current ± 1 mod 8), saved to `border_colors.json` by profile id.

**Vocal-chart resolution.** A preference (Solo/Harmony) resolves per song through the shared vocal-chart selector; a chart is *playable for the band* when it resolves on every song in the set. The Instrument row for a Party Vocals player shows the leader's preference resolved against the *current* song: resolved chart's localized name ("Solo"/"Harmonies" family names via the chart's source instrument), plus " (fallback)" when resolution changed the chart, plus " (following {leader profile name})" when the card is not the leader. Ring display swaps the Party Vocals ring for the effective chart's source instrument.

**Mic metering numbers.** Silent threshold −160 dB. Meter level: target = clamp01((peakDb − noiseFloor) / 40); level = max(target, level − 1.5 × dt) when peak > −160, else level decays at 1.5/s toward 0. Noise floor: first sample sets it; then floor = min(peak, floor + 3 × dt). Recent peak decays at 60 dB/s. Loud: peak > −160, peak ≥ sensitivity setting, and peak − floor ≥ 15. Tap draining happens before the new peak is read each update. Double-tap window: second loud tap 0.1–1.0 s after the previous loud tap (both bounds inclusive). Sibling pending-claim delay 0.05 s. Claim loudness: candidate peak ≥ loudest loud peak − 15 (loudest defaults to −160 when nothing is loud). Same-mic: same device (endpoint id if present else base name) and (either peak ≤ −160 or |recentPeak difference| ≤ 15). Limit: microphone-count (bound + unresolved) ≥ 7 and the id is not already saved, for independent-microphone profiles. Free-input metering excludes sound-server inputs when any other free input exists. Monitoring: listening → held and free both 0; ambient/closed → held at the global vocal-monitoring setting, free devices disposed. A meter's device is closed (recording off, queue cleared, monitoring restored) when it leaves the wanted set; wanted set recomputes on sync: listening → all non-replay players' held mics + free inputs; ambient → seated (non-replay, device-info present) players' held mics; neither → empty. Staleness check each tick: any wanted held mic unmetered or any metered held mic unwanted forces a resync before level updates.

**Ready-blocker clearing.** After a seating sync (except Opened), after an instrument pick, after an input-mode switch, and after microphone setup finishes (the last three without the song-mode gate on instrument pick, with it on switch/setup), every other ready Vocals-mode card in song mode (instrument pick: any mode, but blockers are null outside song mode so it is a no-op there) whose blocker is now non-null loses ready. Microphone refreshes (connect change, removal, claim) do the same for ready vocalists missing a microphone only.

**Seat-shift timing** is B4's animation table (delays 0 / 0.3 / 0.6 s). Join-slot assignment: slots whose seat is now occupied or out of range are displaced; on Moved changes, displaced slots are reused for the new empty seats in order (keeping their views, only the seat index changes); on other changes displaced slots slide off and destroy, and new slots are created at their frames. A newly arrived card inheriting a seat takes the replaced slot's exact position/size and the slot is destroyed immediately.

**Sorting order update.** In menu-strip mode only: strip canvas order := 107 when any card is expanded or collapsing (or a dismissing view remains), else the base order captured at startup. Song mode never changes it.

## B7 Localization strings

Every user-visible English string the Overshell shows (keys resolved in `Assets/StreamingAssets/lang/en-US.json`; placeholders are {0}, {1}, … in order). Strings produced by shared enum localization are listed with their enum section.

Band/Main (Menu.DifficultySelect.Band.* unless noted): Title "Select Difficulty" (the difficulty screen header, shown by the host screen); JoinPrompt "Press to Join"; Full "Full ({0} of {0})" ({0} = max players, passed once, so both slots render 32); ChooseProfile "Choose Profile"; BotsAvailable "{0} available" ({0} = choosable bot count, Menu.ProfileList.Bots "Bots" is the header); IgnoreDevice "Ignore This Device"; DeviceIgnored "Device ignored. You can see and restore ignored devices in Settings" (toast); NoPlayableInstruments "No playable instruments" (unused fallback key present in the file); NoMicrophone "No microphone assigned"; NoVocalsPart "No vocals part"; Microphones "Microphones"; MicrophoneCount "{0} connected" ({0} = bound microphone count); NoMicrophones "No microphones"; MissingMicrophone "Missing"; TapMicrophone "Tap the top of your mic to add it"; OtherPlayerAddingMicrophones "Another player is adding mics"; ConfirmRemoveMicrophone "Remove {0}?" ({0} = microphone display name); NoMicrophonesConnected "No microphones connected"; NoController "No controller assigned"; NoBindingsForMode "No bindings for {0}" ({0} = game-mode name); NoModeParts "No {0} parts" ({0} = game-mode name); Ready "Ready"; Unready "Unready"; SittingOut "Skipping This Song"; DropOut "Drop Out"; Position "Position"; Settings "Settings"; MoveLeft "Move Left"; MoveRight "Move Right"; Highway "Highway"; NoteSpeedSummary "{0} speed" ({0} = formatted note speed); HighwaySummary "{0}, {1}" ({0} = note-speed summary, {1} = note-theme preset name).

DifficultySelect root: WarningMissingBoundMicrophones "{0} of {1} bound microphones are available. Missing: {2}. Reconnect them or remove their bindings in profile setup." ({0} bound, {1} bound+unresolved, {2} comma-joined saved names); ChartFallback "(fallback)"; ChartFollowing "(following {0})" ({0} = leader profile name); PartyMicLimit "Vocals supports up to seven microphones per profile."; ChartUnavailable "Selected vocal chart unavailable"; Instrument "Instrument"; Difficulty "Difficulty"; Adjustments "Adjustments"; Modifiers "Modifiers"; Accessibility "Accessibility"; LeftyFlip "Lefty Flip"; NoRangeShifts "No Range Shifts"; DedicatedOpenLane "Open Note Lane"; OpenLaneAlways "Open Lane Always"; OpenLaneWhenCharted "Open Lane When Charted"; Done "Done"; Menu.Common.Cancel "Cancel"; Menu.Common.Up/Down/Confirm/Back/Left/Right "Up"/"Down"/"Confirm"/"Back"/"Left"/"Right" (help-bar action labels for the song-mode scheme; Left/Right are hidden there).

Setting titles (Menu.ProfileList.Tooltip.Profiles.Settings.{Setting}.Title): InputMode "Input Mode"; NoteSpeed "Note Speed"; HighwayLength "Track Length"; BorderColor "Color"; MenuControl "Menu Control"; LeftyFlip "Lefty Flip" (title exists but the Overshell Lefty Flip toggle uses the direct DifficultySelect string above); EnginePreset "Engine Preset"; NoteTheme "Note Theme"; HighwayPreset "Highway Preset".

Enum names (Enum.*): Difficulty — Beginner "Beginner", Easy "Easy", Medium "Medium", Hard "Hard", Expert "Expert", ExpertPlus "Expert+". GameMode — FiveFretGuitar "Guitar (5-Fret)", SixFretGuitar "Guitar (6-Fret)", EliteDrums "MIDI Drumkit", FourLaneDrums "Drumkit (4-Lane, Pro)", FiveLaneDrums "Drumkit (5-Lane)", ProGuitar "Pro Guitar (17-Fret, 22-Fret)", ProKeys "Keys (5-Lane, Pro)", Vocals "Vocals", PartyVocals "Party Vocals", Menu "Menu Navigation". Instrument — FiveFretGuitar "Guitar", FiveFretBass "Bass", FiveFretRhythm "Rhythm", FiveFretCoopGuitar "Co-op", Keys "Keys", SixFretGuitar "Guitar (6-Fret)", SixFretBass "Bass (6-Fret)", SixFretRhythm "Rhythm (6-Fret)", SixFretCoopGuitar "Co-op (6-Fret)", SixLaneKeys "Keys (6-Lane)", FourLaneDrums "4-Lane Drums", ProDrums "Pro Drums", FiveLaneDrums "5-Lane Drums", ProGuitar_17Fret "Pro Guitar (17-Fret)", ProGuitar_22Fret "Pro Guitar (22-Fret)", ProBass_17Fret "Pro Bass (17-Fret)", ProBass_22Fret "Pro Bass (22-Fret)", ProKeys "Pro Keys", Vocals "Vocals", Harmony "Harmony", PartyVocals "Party Vocals", Band "Band" (there is no EliteDrums instrument value; the localization file's unused "Elite Drums" instrument name has no corresponding instrument — Elite Drums is a game mode, §B3). Modifier — None "None", AllStrums "All Strums", AllHopos "All HOPOs", AllTaps "All Taps", HoposToTaps "HOPOs To Taps", NoteShuffle "Note Shuffle", NoKicks "No Kicks", TapsToHopos "Taps to HOPOs", UnpitchedOnly "Unpitched Only", NoDynamics "No Dynamics", NoVocalPercussion "No Percussion", RangeCompress "No Range Shifts", OpensToGreens "Opens To Greens". OpenLaneDisplayType — Never "Never", Always "Always", IfChartContainsOpens "If chart contains open notes". BorderColors — Blue/Orange/Magenta/Lime/Violet/Yellow/Red/Mint (each its own name). Vocal charts — "Harmonies" (Menu.DifficultySelect.ChartHarmonies) and "Solo" (Menu.DifficultySelect.ChartSolo); other chart names come from the resolved chart's source-instrument localization above. Tier names inside instrument labels come from the shared intensity labels ("{intensity} - {tier}", "? - Unknown" for uncharted; the Unknown word is Menu.Filters.Intensities.Unknown, exact text external to the Overshell).

Hard-coded (not localized): the 6-fret suffixes "(5-Fret)" / "(5-Lane)" (A7); the stepper arrows rendered as `<  value  >` with rich-text parsed-off angle brackets; the join slot's add-tab mark is prefab-authored text (B9).

## B8 Numeric constants

| Constant | Value |
|---|---|
| Max players (band cap) | 32 |
| Minimum seats | 4 |
| Footer/strip height | 54 |
| Card max width / spacing / add-tab width | 460 / 8 / 72 |
| Card padding (L/R/T/B expanded) | 2 / 2 / 54 / 121 |
| Collapsed bottom trim / collapsed height | 18 / 157 |
| Row heights: base / two-line / wrapped extra | 52 / 72 / +20 |
| Profile row height / stepper height | 64 / 72 |
| Adjustment summary extra line height | 34 per extra line |
| Ring size / ring row padding / vertical ring spacing / max rings per row | 40 / 8 / 6 / 6 |
| Avatar: edge total / margin / width share | 12 (6 per side) / 6 / 0.25 of card width |
| Header icon size / min card width to show / header spacing / header margin | 38 / 110 / 10 / 40 |
| Label compact font / two-line header / two-line body / tier line font | 20 / 18 / 28 / 18 |
| Scrollbar width cap / width share | 15 / 0.08 of card width |
| Viewport mask softness (Y) / scroll edge tolerance | 28 / 0.5 |
| Divider thickness | 1 canvas-scale unit (one screen pixel) |
| Seat-shift settle tolerance | 0.5 |
| Slide distance / slide seconds | 900 / 0.3 |
| Sorting orders: strip open / footer | 107 / 102 |
| Disabled row alpha | 0.3 |
| Border brightness focused / unfocused | 0.75 / 0.5 |
| Activity: axis threshold / vector threshold | 0.2 / 0.25 |
| Punch scale / out / back / hold delay / lit fade | 1.05 / 0.08 s / 0.14 s / 0.1 s / 0.08 s |
| Mic lit threshold / full-scale level / max mic punch share / name tint | 0.25 / 0.9 / 0.5 / 0.6 |
| Mic meter range / fall / noise rise / recent-peak fall | 40 dB / 1.5 per s / 3 dB per s / 60 dB per s |
| Mic loud above noise / silent dB | 15 dB / −160 dB |
| Double-tap window | 0.1–1.0 s |
| Sibling confirm delay / same-mic / bleed tolerance | 0.05 s / 15 dB / 15 dB |
| Max microphones per profile | 7 |
| Note speed stepper | min 0, max 100, step 0.5 |
| Highway length stepper | min 0.1, max 10, step 0.1 |
| Stepper rounding decimals / number format | 3 / `0.0###` |
| Tiny-text minimum font | 4 |

## B9 Visual assets

Pixel-exact recreation needs these assets (paths in-repo):

- Card/strip background & join-slot art: `Assets/Art/Menu/Common/RoundedSquare.png` (sliced rounded rect; tinted `#13253D` on cards, black alpha 0.98 on join slots).
- Avatar circle mask: `Assets/Art/Menu/Common/Circle.png`.
- Row backgrounds: shared item art `Assets/Art/Menu/DifficultySelect/DifficultyItem.png` (normal background), `Assets/Art/Menu/Common/SelectedItem.png` (selected background); toggle check art `Assets/Art/Menu/Common/Toggle.png` (checked/unchecked sub-images). Ready/small-red rows clear the sprite and rely on their variant tints (B4).
- Fallback avatars: `Assets/Art/Menu/Common/ProfileGeneric.png`, `Assets/Art/Menu/Common/ProfileBot.png`.
- Font: Red Hat Display Bold text-mesh asset (`Assets/Art/Fonts/RedHatDisplay/RedHatDisplay-Bold.asset`) — all strip text.
- Scrollbar: shared `Assets/Prefabs/Menu/Common/Scrollbar.prefab` instance on each card.
- Card base prefab: `Assets/Prefabs/Menu/Common/PlayerCard.prefab` instanced as the card inside `OvershellColumn.prefab`, with the variant overrides in B4 (name "Card", bottom-anchored, background `#13253D`, heading font 26 max / 6 min, header bottom padding 6).
- Row prefabs (all under `Assets/Prefabs/Menu/Overshell/`): `OvershellItem.prefab` (normal; variant of shared DifficultyItem, fonts 26/26/13 autosize, preferred height 52), `OvershellItemGreen.prefab` (ready; variant of shared DifficultyItemGreen), `OvershellItemSmallRed.prefab` (small; variant of shared DifficultyItemSmallRed), `OvershellInstrumentItem.prefab` (variant of OvershellItem with the shared ring-row component; authored rect 483 × 96.9), `OvershellProfileItem.prefab` (preferred height 64, avatar picture with aspect-ratio fit and circle mask), `OvershellStepperItem.prefab` (preferred height 72, click relay), `OvershellMeterItem.prefab` (level-fill child), `OvershellModifierItem.prefab` (variant of shared ModifierItem; transparent background image, divider present).
- Strip prefabs: `Overshell.prefab` (footer, strip canvas order 107, one authored join slot used as the slot template with prompt 18 / add-tab 36 texts, border default blue, background black alpha 0.98) and `OvershellColumn.prefab` (the card: header layout, heading, icon, avatar mask + avatar, scroll rect + viewport mask softness Y 28 + scrollbar instance, rows layout spacing 2, activity component on the header/border/name).
- Runtime-only art (not in-repo files to copy, must be reproduced or supplied by the same external systems): per-profile avatar textures (square-cropped at runtime), per-mode instrument icons from the `InstrumentIcons[…]` resource set, the difficulty-ring template supplied by the difficulty screen (song mode only; menu-strip mode has none, so instrument rows there show no rings), and the shared navigatable-button highlight visuals.

## B10 Invariants and acceptance scenarios

Invariants (must hold under all permutations):

1. Seats: count ≥ 4; count = max(4, occupied + (anyJoining ? 0 : 1)) after every settle; empties trail occupied seats; no player seated twice; no card for a player not in the game (except joining cards, whose players are in the game provisionally).
2. Joining cards have occupation but no instrument choice, no microphones, and never count as ready or sitting out; they are disposed (not merely hidden) on close/hide.
3. Readiness exists only in Playing phase; Collapsed and Ready are the only collapsed readings, and both imply the Main screen.
4. Everywhere-mode cards are never ready in the band-status sense that matters (no start exists there), and their Main screen never shows song rows or blockers.
5. A ready card shows no blocker; a blocked card shows no Ready row; clearing rules only ever unset ready, never set it.
6. The vocal leader is unique, is the first eligible singer in seat order, and followers never overwrite their saved chart preference.
7. At most one card is the microphone tap owner: the first card in seat order showing the Microphones screen. Held microphones are muted exactly while listening metering runs.
8. Focus is always either none (empty band) or a seated card; removing the focused card refocuses by the right-then-left rule.
9. Profile picks never leave two controller-assigned seated cards holding the same profile (the choosable rule), and a bot/replay holder is the only holder that leaves rather than swaps.
10. Seat memory is written on every settle and forgotten only on external player removal.

Acceptance scenarios (check each):

1. Menu-strip open over Main Menu with 0 players: 4 join slots with "Press to Join"; click one → controllerless joining card on Choose Profile; pick a profile → card forced to Vocals mode, collapsed on Main with Microphones/Settings/Drop Out only.
2. Same, but press a controller: joining card shows the device name label; pick the device's own profile → normal start (collapsed), device assigned; band full at 32 shows "Full (32 of 32)" and presses queue nothing.
3. Hide via Settings with a joining card open and another card expanded: joining card gone, expanded card collapsed, seats of others unchanged; unhide shows collapsed strip.
4. Steal: card A (controller) picks profile held by seated card B (controllerless): B receives A's old profile and both reset. Repeat with B a bot: B leaves the strip.
5. Song mode, one player whose saved instrument is charted: card starts Playing on Main, Ready row focused; readying collapses the card and starts the song (slide-out, then load). A second undecided player prevents the start; Confirm stays enabled.
6. Song mode, player with no controller and guitar mode: Main shows "No controller assigned" top label, no Ready row; band status with only that card: Confirm disabled.
7. Career bot in song mode: Sitting Out screen, row disabled, Confirm disabled when it is the only card; with a ready human beside it, the song still starts.
8. Two singers: leader picks Harmony chart; follower's Instrument row shows the Harmony chart with "(following {leader})", their picker offers only that chart, and their saved preference is unchanged after close/reopen. Readying the follower while the leader's chart is unplayable on the set is blocked with the chart-unavailable blocker on the Instrument row.
9. Microphones: singer opens Microphones with no mics connected → "No microphones connected" prompt; connect one → tap it → it claims to the first-listening card, appears as a meter row, bindings saved; select it once → "Remove {name}?" in red; move selection away → name restored; select twice → removed. A second singer's Microphones screen meanwhile shows "Another player is adding mics" and cannot claim.
10. Double-tap a mic held by a ready singer: nothing transfers. Double-tap the same mic held by a non-ready singer: it transfers to the tap owner.
11. seat limits: with 4 players seated, a 5th seat appears as the narrow add-tab; Move Right on the 4th card is disabled (spare target), Move Left enabled; moving swaps and persists after close/reopen (saved seats restore).
12. Difficulty fallback: fallback Expert with only Easy/Hard charted → current becomes Hard; with only Expert+ charted → Expert+.
13. Stepper edits: Note Speed steps by 0.5 clamped 0–100, formatted with one decimal; Border Color cycles 8 names with wraparound and recolors the card border live.
14. Activity: pressing a seated player's button pulses only their card's header/border; releasing all buttons relaxes it; speaking into their bound mic lights it at ≥ 0.25 level and grows the header.
15. Reopen memory: close the strip mid-join (joining card disposed), reopen — original players return to remembered seats, joining player absent, all cards back at their A6 starting screens.

# Part C — Draft Architecture (clean-room, derived only from Parts A/B)

One sentence: a single MonoBehaviour host composes a plain session that owns seats and cards, calls pure rule modules over fresh info, drives per-card controllers/builders, and renders through seat/card presenters fed by two live-signal services (§B1–B6). Thirteen core types follow; outside-system and presenter contracts are external leaves pinned in C4. Names below are invented for this recreation.

## C1 Boundaries and responsibilities

Outside the feature, named only as Parts A/B name them: the menu system that hosts one strip for the whole menu scene and the difficulty screen that opens song mode (§B1); the game state holding the player/profile lists, controllers, and per-player bindings (§B2); song/setlist chart and tier data and the vocal-chart selector (§B2, §B6); connected microphone/input devices and global settings (§B2); dialog visibility, help-bar/footer insets, keyboard-profile presence, localisation, and preset/modifier catalogs (§B1–B3, §B6–B7). Inside:

- **Hosts/lifecycle — `StripHost`**: the one framework-native entry point; composes the graph, forwards external open/hide/close calls and per-frame ticks, wires events, and tears down in reverse (§B1, §A14).
- **Session/state — `StripSession`, `CardState`**: `StripSession` owns mode, seats, focus, join queue, song-start freeze, and cross-card effects (§A5, §A14). `CardState` owns one card's phase, screen stack, selection, ready/collapsed readings, stepper edit, pending mic removal, and collected options (§A6, §A12, §B10).
- **Rules/transitions — `Seating`, `InstrumentRules`, `ReadyRules`, `ProfileRules`**: stateless calculations over the pinned info leaves — seat settling/focus/timing (§A5, §B6), song instruments/start/pickable/difficulties/vocal leader (§A6–A9, §B6), ready blockers, ready statuses, and unreadying blocked singers (§A8, §B6), choosable profiles and profile picks and swaps (§A3–A4).
- **Card actions and screen building — `CardHandler`, `ScreenBuilder`**: `CardHandler` turns one card's key/row actions into intent calls on its `CardState` and cross-card effects via session methods (§A12). `ScreenBuilder` builds the current screen's row info and defaults from bound card info, with no writes (§B5).
- **Presenters — `StripPresenter`, `CardPresenter`**: seat/slot/card views, layout, fitting, scrolling, row binding/pooling, and all slide/shift/punch motion (§B4, §B6); they raise input, they never decide rules (§A12).
- **Live-signal services — `MicMeterService`, `InputRouter`**: microphone metering/tap candidates under metering instructions supplied per tick (§A10, §B6); raw-device routing, join-press capture, and activity levels (§A3, §A12–A13).
- **External outside systems (leaves in C4, implementations supplied by hosts)**: profile/player info and saves (§B2), song catalog/vocal resolution/song start (§A7, §B6), microphone devices/monitoring/bindings (§A10), raw input frames (§A12).

```
outside: menu/difficulty hosts · game state · song data · mic/input devices (§B1–B2)
StripHost -> StripSession -> CardHandler -> ScreenBuilder -> presenters
StripSession -> Seat/Instrument/Ready/Profile rules (pure, on card info)
StripSession <-> MicMeterService (tick + events, one hop); StripHost -> InputRouter (tick, events wired to session)
```

## C2 Wiring and ownership edges

Principles: one native entry point (`StripHost.Awake/Update/OnDestroy`) (§B1); direct calls/events, no mediator round-trip back to a sender (§A12); repeated reads bound once per frame/settle into one `SongChoice` and one `CardInfo` per card rather than per row (§B2, §B6).

State-ownership table (exactly one owner per mutable item; all others read through the owner or its events):

| Mutable state | Sole owner | Everyone else |
|---|---|---|
| Mode (menu-strip/song), open/hidden/closed, song-starting, join queue, cross-card clears | `StripSession` | Host requests transitions; router reads `IsInputBlocked()` (§A1, §A14) |
| `SongChoice` (song set, career flag, ring-template presence) | `StripSession`, set once at song open | Rules/builder read via `CardInfo` (§B1, §A7) |
| Seat assignments, seat count, player order, focus card | `StripSession` applying a `SeatArrangement` | `Seating` computes only; presenter receives the arrangement (§A5, §B6) |
| Seat memory across closes/scenes | Run-scoped store behind `ProfileStore` (external) | Session reads/writes through the outside system at every settle; no copy (§A5) |
| Per-card phase, screen stack, selection, ready, collapsed, stepper edit, pending mic removal | `CardState` | `CardHandler` mutates via intent methods; builder reads (§A12, §B10) |
| Collected difficulties/modifiers per card | `CardState.Options` info | `InstrumentRules` returns replacements; builder reads the version (§A7, §B6) |
| Profile fields, border pick, permissions, presets | External profile store via `ProfileStore` | Session/controller request writes; each read fetches fresh info (§B2) |
| Player list, temporary joining players, controller assignment, sitting-out stamp | Outside game state via `ProfileStore` | Session applies seat arrangements through `ProfileStore` (§A2–A4) |
| Persisted vocal-chart preference | External profile of the leader only | `InstrumentRules` reads; followers never written (§A9) |
| Session-only shared vocal modifiers | `StripSession` frozen copy | Applied via `SongCatalog` only at song-start completion (§A9, §A14) |
| Mic bindings (bound/unresolved) | Outside game state via `MicrophoneDevices` | Session applies claims/removals; counts read into card info (§A10–A11) |
| Meter levels, noise floors, tap history, pending sibling claim, tap owner (last received metering instructions) | `MicMeterService` | Session consumes `TapResolved`/`LevelsChanged`; owner itself is derived per tick (§A10, §B6) |
| Raw button holds, axis last-values, activity lit state | `InputRouter` | Presenter receives `CardActivity` values (§A13) |
| Row views, scroll, hover, animation offsets, header punch | Presenters (local) | Session/builder request via `IStripView` methods (§B4) |
| Footer height, help-bar offset effect, canvas ordering | `StripPresenter` (visual), driven by host open/hide/close | No other type writes layout (§B1) |

Assembly/lifetime sequence (§B1): (1) `StripHost.Awake` creates stateless rules and `ScreenBuilder`, then `MicMeterService(MicrophoneDevices)`, `InputRouter`, then `StripSession` with every outside system/rule/service and the serialized `StripPresenter` as its `IStripView`; the session subscribes to `MicMeterService.TapResolved` in its constructor. (2) Host binds presenter events and router events to session methods, `MicMeterService.LevelsChanged` to the presenter's meter-level method, and outside system change notifications to session methods; all subscriptions are host/session-owned. (3) An open first closes any current session (§B1). (4) Per frame `StripHost.Update` pulls a `RawInputFrame`, calls `StripSession.ProcessJoinQueue()` (presses queued last frame, §A3), then `StripSession.Tick(dt)` (microphone metering and tap application), then `InputRouter.Tick(frame, session.GetInputInfo())`; presenter `Update`s advance only animations already started (§B4). (5) Disposal is reverse: host unsubscribes, session `Dispose`/`Close` cancels joins and any song slide, `MicMeterService.StopMetering`, `InputRouter.ClearHeldInput`, `StripPresenter.ShutdownViews` (§A14).

- `StripHost`: composes the whole graph in `Configure` (§B1) and wires presenter events directly to session methods there: `JoinSlotClicked` → `ClickSeatJoin` (§A3), `SlideOutFinished` → `CompleteSongStart` (§A8, §A14), row actions → `HandleRowAction` (§A12).
- `StripSession`: creates one `CardState`+`CardHandler` per seat and applies `SeatArrangement` writes in the §B6 order — player order, seat memory, card states, then broadcast (§B6); dispatches presenter row actions and router key actions to the owning card handler via `GetHandler` (§A12); applies profile/mic/ready outcomes sent directly by card handlers (as `StripSession`) and `MicMeterService` (§A4, §A8, §A10); publishes `SeatingChanged`/`CardContentChanged` to the view (§B5).
- `CardState`/`CardHandler`: controller writes only its own card through intent methods (§A12); cross-card work (swap, dropout, seat move, unreadying blocked singers, mic-setup finish) goes straight to the `StripSession` session methods (§A4–A5, §A8, §A10) (§A4, §A5).
- `Seating`: pure seat/focus/move/timing calculations from seat inputs and remembered seats (§A5, §B4, §B6).
- `InstrumentRules`: song instrument list computed once at song open (§A7); start decision, pickable/playable, options/difficulty fallback, vocal leader and chart choices (§A6–A9, §B6).
- `ReadyRules`: blocker in check order, ready status, can-start and Confirm-enabled calculations, and the ready-vocalist clearing predicate (§A8, §B6).
- `ProfileRules`: choosable sets, device/seat join profile choice, and free/swap/holder-leaves/same/failed profile picks (§A3–A4).
- `ScreenBuilder`: `Build(CardInfo)` returns the top screen's `ScreenContent` — rows, targets, defaults/current marks (§B3–B5); it performs no writes (§B2).
- Presenters: `StripPresenter` applies seat arrangements, creates/destroys card and slot views, raises row/header/join events one hop to the host (§A12, §B6); `CardPresenter` binds one `ScreenContent`, local-meter/activity refresh, hover/wheel/stepper-half input (§A10–A13, §B4).
- `MicMeterService`: ticks under a per-tick `MicMetering`, resolves tap candidates, emits `TapResolved` to `StripSession.ApplyMicTap` and `LevelsChanged` to the view (§A10, §B6).
- `InputRouter`: routes raw actions to cards or menu passthrough per mode (§A12), raises device presses for next-frame joins (§A3), and emits activity readings (§A13). No rules or presenters call outside systems directly (§B2).

Open choices (genuinely underdetermined by Parts A/B; signatures below are provisional only where marked, otherwise the stated rationale is the decision):

- O1 Concrete outside system implementations and who constructs them: A/B name the external systems functionally (menu system, difficulty screen, game state) but never their construction. Tension: a composition root needs instances, but naming providers would peek outside A/B. Provisional decision: `StripHost.Configure` receives `ProfileStore`/`SongCatalog`/`MicrophoneDevices`/`IInputSource` implementations from the hosting scene; only the contracts in C4 are fixed here (§B1–B2).
- O2 Seat-memory storage: A/B require memory for the rest of the run across closes and scene rebuilds, but name no store (§A5). Tension: survival vs. no named owner. Provisional: write-through via `ProfileStore` run-scoped memory; the external store is the sole owner (C2 table).
- O3 Temporary joining-player creation/removal mechanics: A/B require a provisional player replaced on pick and disposed on close, but not the creating call (§A3–A4, §A14). Provisional outside system methods in C4 are marked †; their implementations are outside this design.
- O4 Raw input event source and axis "last reported" semantics: A/B define actions, thresholds, and intercept rules, not an event API (§A12–A13, §B6). Provisional: host-injected `IInputSource` delivering one `RawInputFrame` per `Update`; router owns last-axis values within a frame stream.
- O5 Join-profile tie-breaks and catalog shapes: A/B order join choice by bot/category and recency but not equal-recency ties, and describe modifier/preset/setting catalogs only as external (§A3–A4, §B2–B3, §B6). Provisional: storage order breaks ties (profile order is storage order, §B2); catalogs arrive inside the info objects.
- O6 Vocal-chart resolution mechanism: A/B name a shared selector and its observable results, not its inputs beyond song and preference (§A9, §B6). Provisional: `SongCatalog.ResolveVocalChart` returns the pinned `VocalResolution` leaf (C4).

## C3 Proposed core types/signatures

Thirteen core types. One block per type, declarations only. Traceability is in each heading. `StripHost.Configure` is the composition entry for MonoBehaviours created by the hosting scene (§B1); `StripSession`'s constructor accounts for every plain dependency (§B2).

### `StripHost` — hosts/lifecycle (§B1, §A1, §A14)

```csharp
public sealed class StripHost : MonoBehaviour
    public StripSession Session { get; }
    public StripPresenter Presenter { get; }
    public void Configure(ProfileStore profiles, SongCatalog songs, MicrophoneDevices mics, IInputSource input, StripPresenter presenter);
    public void Awake();
    public void Update();
    public void OnDestroy();
    public void OpenMenuStrip();
    public void OpenSong(SongChoice song);
    public void Hide();
    public void Unhide();
    public void Close();
```

### `StripSession` — session/state, coordinator (§A2–A14, §B6)

```csharp
public sealed class StripSession : IDisposable
    public StripSession(ProfileStore profiles, SongCatalog songs, MicrophoneDevices mics, Seating seats, InstrumentRules instruments, ReadyRules ready, ProfileRules profileRules, ScreenBuilder builder, MicMeterService micMeter, InputRouter inputRouter, IStripView view);
    public event Action<SeatArrangement> SeatingChanged;
    public event Action<CardId> CardContentChanged;
    public StripMode Mode { get; }
    public bool IsOpen { get; }
    public bool IsHidden { get; }
    public bool IsSongStarting { get; }
    public SongChoice Song { get; }
    public IReadOnlyList<CardState> Cards { get; }
    public CardId? FocusCardId { get; }
    public bool BandCanStart { get; }
    public bool ConfirmEnabled { get; }
    public void OpenMenuStrip();
    public void OpenSong(SongChoice song);
    public void Hide();
    public void Unhide();
    public void Close();
    public void Tick(float deltaSeconds);
    public void ProcessJoinQueue();
    public void EnqueueDeviceJoin(DeviceKey device);
    public void ClickSeatJoin(int seatIndex);
    public void HandleRowAction(RowAction action);
    public void DispatchKey(CardId card, KeyAction key);
    public void HoverRow(CardId card, int rowId);
    public void ApplyMicTap(TapEvent tap);
    public void HandlePlayersChanged();
    public void HandleMicDevicesChanged();
    public InputInfo GetInputInfo();
    public CardInfo InfoFor(CardState card);
    public CardHandler GetHandler(CardId card);
    public PickOutcome ApplyProfilePick(CardId card, ProfileKey profile);
    public bool ApplyInstrumentPick(CardId card, Instrument instrument, VocalChart? chart);
    public void DropOut(CardId card);
    public bool MoveSeat(CardId card, int direction);
    public void SaveCardProfile(ProfileInfo profile);
    public void AnnouncePartChange(CardId card);
    public void FinishMicSetup(CardId card);
    public void UnreadyBlockedVocalists(CardId exceptCard);
    public void CompleteSongStart();
    public void CancelSongStart();
    public bool IsInputBlocked();
    public void Dispose();
```

### `CardState` — session/state (§A6, §A12, §B10)

```csharp
public sealed class CardState
    public CardState(CardId id, PlayerKey player, JoinOrigin origin, DeviceKey? joinDevice);
    public CardId Id { get; }
    public PlayerKey Player { get; }
    public JoinOrigin Origin { get; }
    public DeviceKey? JoinDevice { get; }
    public Phase Phase { get; }
    public IReadOnlyList<ScreenFrame> ScreenStack { get; }
    public Screen TopScreen { get; }
    public bool IsReady { get; }
    public bool IsCollapsed { get; }
    public int SelectionRowId { get; }
    public int? EditingStepperRowId { get; }
    public MicKey? PendingMicRemoval { get; }
    public CollectedOptions Options { get; }
    public int OptionsVersion { get; }
    public void SetPlayer(PlayerKey player);
    public void EnterPhase(Phase phase);
    public void PushScreen(Screen screen, int openerRowId);
    public void PopScreen(int focusRowId);
    public void GoHome(int focusRowId);
    public void SetReady(bool ready);
    public void SetCollapsed(bool collapsed);
    public void SetSelection(int rowId);
    public void BeginStepperEdit(int rowId);
    public void EndStepperEdit();
    public void RequestMicRemoval(MicKey mic);
    public void ClearMicRemoval();
    public void ReplaceOptions(CollectedOptions options);
```

### `Seating` — rules/transitions (§A5, §B4, §B6)

```csharp
public sealed class Seating
    public Seating();
    public SeatArrangement ArrangeSeats(SeatArrangementInput input);
    public CardId? NearestOccupiedSeat(SeatArrangement seats, int fromSeatIndex, int direction);
    public bool CanMoveSeat(SeatArrangement seats, int seatIndex, int direction);
    public SeatTiming ComputeTiming(SeatChange change, bool hadRemoval, int direction);
```

### `InstrumentRules` — rules/transitions (§A6–A9, §B6)

```csharp
public sealed class InstrumentRules
    public InstrumentRules();
    public Instrument[] SongInstruments(SongChoice song, SongCatalogInfo catalog);
    public InitialSetup ChooseInitialSetup(CardInfo card);
    public bool IsPickable(CardInfo card, Instrument instrument);
    public bool IsPlayable(CardInfo card, Instrument instrument);
    public InstrumentOption[] PickerOptions(CardInfo card);
    public CollectedOptions CollectOptions(CardInfo card, Instrument? instrument);
    public Difficulty ResolveDifficulty(Difficulty fallback, Difficulty[] possible);
    public CardId? VocalLeader(IReadOnlyList<CardInfo> cards);
    public VocalChartInfo VocalChartInfoFor(CardInfo card, IReadOnlyList<CardInfo> cards);
    public Instrument? AutoSelectedInstrument(CardInfo card);
```

### `ReadyRules` — rules/transitions (§A8, §B6, §B10)

```csharp
public sealed class ReadyRules
    public ReadyRules();
    public ReadyBlocker ReadyBlockerFor(CardInfo card);
    public ReadyStatus GetReadyStatus(CardInfo card);
    public bool CanStart(IReadOnlyList<CardInfo> cards);
    public bool ConfirmEnabled(IReadOnlyList<CardInfo> cards);
    public bool ReadyIsBlocked(CardInfo card);
    public bool CanToggleReady(CardInfo card);
```

### `ProfileRules` — rules/transitions (§A3–A4, §B5)

```csharp
public sealed class ProfileRules
    public ProfileRules();
    public ProfileInfo[] ChoosableProfiles(CardInfo card);
    public ProfileInfo[] ChoosableBots(CardInfo card);
    public ProfileKey? DeviceJoinProfile(DeviceInfo device, ProfileInfo[] profiles, PlayerInfo[] players);
    public ProfileKey? SeatJoinProfile(ProfileInfo[] profiles, PlayerInfo[] holdingPlayers);
    public ProfilePick ProfilePickFor(CardInfo picker, IReadOnlyList<CardInfo> cards, ProfileKey target);
```

### `CardHandler` — card actions (§A4, §A7–A12)

```csharp
public sealed class CardHandler
    public CardHandler(CardState card, InstrumentRules instruments, ReadyRules ready, ProfileRules profileRules, ScreenBuilder builder, StripSession session);
    public CardState Card { get; }
    public bool HandleKey(KeyAction key);
    public bool HandleRowAction(RowAction action);
    public ScreenContent RebuildScreen();
    public void RefreshAfterExternalChange();
```

### `ScreenBuilder` — builders (§B3–B5)

```csharp
public sealed class ScreenBuilder
    public ScreenBuilder(Seating seats, InstrumentRules instruments, ReadyRules ready, ProfileRules profileRules);
    public ScreenContent Build(CardInfo card);
```

### `StripPresenter` — presenters (§B1, §B4, §B6)

```csharp
public sealed class StripPresenter : MonoBehaviour, IStripView
    public event Action<RowAction> RowActionRequested;
    public event Action<int> JoinSlotClicked;
    public event Action SlideOutFinished;
    public void Bind(StripSession session);
    public void Update();
    public void ShowSeats(SeatArrangement seats);
    public void RebuildCard(CardId card, ScreenContent content);
    public void RemoveCard(CardId card);
    public void SetFocus(CardId? card);
    public void SetFooterVisible(bool visible);
    public void SetActivity(CardActivity reading);
    public void SetMeterLevels(MeterLevel[] readings);
    public void BeginSongSlideOut();
    public void CancelSongSlideOut();
    public void ShutdownViews();
    public CardPresenter CreateCardPresenter(CardId card);
    public GameObject RentRowView(RowKind kind);
    public void ReturnRowView(GameObject view, RowKind kind);
```

### `CardPresenter` — presenters (§B4, §A10–A13)

```csharp
public sealed class CardPresenter : MonoBehaviour
    public event Action<RowAction> RowActionRequested;
    public event Action<CardId, int> HoverRequested;
    public event Action<CardId> HeaderAreaClicked;
    public CardId Card { get; }
    public Transform RowsRoot { get; }
    public void Bind(CardId card, StripPresenter stripPresenter);
    public void Update();
    public void ShowContent(ScreenContent content);
    public void ShowHeader(HeaderInfo header);
    public void BindRowView(GameObject view, RowInfo row);
    public void SetActivity(CardActivity reading);
    public void SetMeterLevels(MeterLevel[] readings);
    public void ScrollToRow(int rowId);
    public void FitCard(float stripHeight, bool collapsed);
    public void PlayArrival(SeatFrame frame, SeatTiming timing);
    public void PlaySeatShift(SeatFrame frame, SeatTiming timing);
    public void PlayCollapse(bool collapsing);
    public void PlaySongSlideOut();
    public void ResetForPool();
```

### `MicMeterService` — live-signal services (§A10, §B6)

```csharp
public sealed class MicMeterService
    public MicMeterService(MicrophoneDevices mics);
    public event Action<TapEvent> TapResolved;
    public event Action<MeterLevel[]> LevelsChanged;
    public bool IsListening { get; }
    public CardId? TapOwnerCardId { get; }
    public void Tick(float deltaSeconds, MicMetering metering);
    public void Resync(MicMetering metering);
    public void StopMetering();
```

### `InputRouter` — live-signal services (§A3, §A12–A13, §B8)

```csharp
public sealed class InputRouter
    public InputRouter();
    public event Action<DeviceKey> DeviceJoinPressed;
    public event Action<CardId, KeyAction> CardKeyRequested;
    public event Action<KeyAction> MenuKeyRequested;
    public event Action<CardActivity> ActivityChanged;
    public void Tick(RawInputFrame frame, InputInfo info);
    public void ClearHeldInput();
```

## C4 Leaf contracts and lifecycle

Vocabularies, in display/check order where A/B fix one: `StripMode` = MenuStrip, Song (§B1); `Phase` = Joining, PickingInstrument, SittingOut, Playing (§A6, §A12); `Screen` = ProfilePicker, BotPicker, Main, Difficulty, Instrument, Adjustments, Modifiers, Accessibility, OpenLane, SittingOut, Position, Settings, Highway, InputMode, EnginePreset, NoteTheme, HighwayPreset, Microphones (§B3); `GameMode` enum order = FiveFretGuitar, SixFretGuitar, EliteDrums, FourLaneDrums, FiveLaneDrums, ProGuitar, ProKeys, Vocals, PartyVocals, Menu, while the Input Mode screen displays FiveFretGuitar, SixFretGuitar, EliteDrums, FourLaneDrums, FiveLaneDrums, Vocals, ProKeys (§B7, §B5); `Instrument` = FiveFretGuitar, FiveFretBass, FiveFretRhythm, FiveFretCoopGuitar, Keys, SixFretGuitar, SixFretBass, SixFretRhythm, SixFretCoopGuitar, SixLaneKeys, FourLaneDrums, ProDrums, FiveLaneDrums, ProGuitar17, ProGuitar22, ProBass17, ProBass22, ProKeys, Vocals, Harmony, PartyVocals, Band (§B7, §B3); `Difficulty` = Beginner, Easy, Medium, Hard, Expert, ExpertPlus, Undefined (§B7, §B6); `VocalChart` = Solo, Harmony (§B7); `BorderHue` = Blue, Orange, Magenta, Lime, Violet, Yellow, Red, Mint (§B3); `OpenLane` = Never, IfChartContainsOpens, Always (§B3, §B6); `Modifier` = None, AllStrums, AllHopos, AllTaps, HoposToTaps, NoteShuffle, NoKicks, TapsToHopos, UnpitchedOnly, NoDynamics, NoVocalPercussion, RangeCompress, OpensToGreens (§B7); accessibility modifiers are exactly OpensToGreens, NoKicks, UnpitchedOnly, RangeCompress (§B3); `RowKind` = Button, TwoLine, ReadyButton, SmallButton, Instrument, Profile, Stepper, Meter, Toggle, Label (§B4); `SeatChange` = Opened, Added, Joined, Left, Moved, ProfileChanged (§B6); `ReadyStatus` = Ready, SittingOut, LockedSittingOut, Stuck, Undecided (§A8, §B10); `BlockerKind` check order = TopNoPlayable, NoVocalsPart, MissingMic, MicLimit, ChartUnavailable, each for non-replay song cards only (§A8); `BlockerReason` for the top label = NoParts, NoMicAssigned, NoController, NoBindings (§A8); `JoinOrigin` = Device, Seat (§A3–A4); `PickOutcome` = Free, Swap, HolderLeaves, SameProfile, Failed (§A4); `MicClaim` = FreeClaimed, HeldTaken, Suppressed, Deferred, Rejected (§A10); `KeyAction` = Up, Down, Left, Right, Confirm, Back, Start (§A12); `StepperKind` = BorderHue, NoteSpeed, TrackLength (§B5–B6); `RowActionKind` = None, PickProfile, PickBot, IgnoreDevice, DropOut, PushScreen, PopDone, Back, ToggleReady, ExpandCard, PickInstrument, PickVocalChart, PickDifficulty, ToggleModifier, PickOpenLane, MoveSeat, PickMode, PickPreset, StepperStep, ToggleSetting, RemoveMic, CancelRow (§B5); `MicMode` = Listening, Ambient, Closed (§A10).

Info leaves (fields pinned; keys are opaque): `SongChoice`{Mode, SongKeys[], CurrentSongKey, IsCareerRun, HasRingTemplate} (§B1–B2, §B9); `ProfileInfo`{Key, Name, IsBot, Mode, CurrentInstrument, PreferredInstrument, CurrentDifficulty, FallbackDifficulty, VocalChartPref, ActiveModifiers, RangeEnabled, OpenLane, NoteSpeed, TrackLength, LeftyFlip, CanControlMenus, CanControlOvershell, BorderHue, LastUsedTicks, AvatarToken} (§B2); `PlayerInfo`{Key, ProfileKey, ControllerKeys[], BindingModes[], IsReplay, IsSittingOutStamped, DroppedDeviceKey} (§B2); `MicrophoneInfo`{Bound[], Unresolved[]} (§A10, §B2); `DeviceInfo`{Key, DisplayName, AssociatedProfileKey, IsIgnored, IsConnected} (§A3); `MicrophoneDeviceInfo`{Key, DisplayName, BaseName, EndpointId, IsSoundServerInput, IsConnected} (§A10, §B6); `CardInfo`{Card, Player, Profile, Mics, Song, SongInstruments[], Catalog, DataVersion, CanMoveLeft, CanMoveRight, IsMicUser} — the single bound info object builders and rules read (§A7–A10, §B6); `CollectedOptions`{Difficulties[], Modifiers[], Excusable[], Version} (§B6); `InstrumentOption`{Instrument, Chart, SuffixKind (None/FiveFret/FiveLane), TierIntensity, TierName, ChartedEverySong, RingInstrument} (§A7, §B4); `InitialSetup`{Phase, Instrument?, VocalChart?, Options, IsLockedSittingOut, ForceVocals} (§A6, §A4); `VocalChartInfo`{LeaderCardId?, IsLeader, EffectiveChart, IsFallback, FollowingName, PlayableEverySong} (§A9, §B6); `ReadyBlocker`{Kind, Reason, TextArgs[]} (§A8); `ProfilePick`{Outcome, PickerOldProfile, HolderCardId?, HolderNewProfile} (§A4); `SeatArrangementInput`{Entries[] (CardId, PlayerKey, RememberedSeat?), ChangeKind, FocusCardId?, RemovedSeatIndex?} (§A5, §B6); `SeatArrangement`{Assignments[] (CardId, SeatIndex), EmptySeats[], SpareSeats[], SeatCount, FocusCardId?, Timing} (§B6); `SeatTiming`{ShiftDelay, SlotRiseDelay, MovedReusesSlots} (§B4, §B6); `SeatFrame`{CenterX, Width, Height} (§B4); `ScreenFrame`{Kind, OpenerRowId} (§A12); `ScreenContent`{Screen, Header, HeaderInfo, Rows[], DefaultRowId, ScrollToTop, IsCollapsed} (§B5); `HeaderInfo`{Heading, ShowAvatar, AvatarToken, IconMode, BorderHue, BorderBrightness, HeadingReadyCyan} (§B4); `RowInfo`{Id, Kind, Action, Header, Body, SecondLine, Accent, IsEnabled, IsSelectable, IsDefault, IsCurrent, IsWarning, WrapIfLong, BaseHeight, TargetProfile?, TargetInstrument?, TargetChart?, TargetDifficulty?, TargetMode?, TargetPreset?, TargetMic?, TargetModifier?, TargetScreen?, SeatDirection, StepperKind?, StepperValue, StepperMin, StepperMax, StepperStep, ToggleOn, MeterMic?} (§B4–B5); `RowAction`{CardId, RowId, Kind, Direction, TargetProfile?, TargetInstrument?, TargetChart?, TargetDifficulty?, TargetMode?, TargetPreset?, TargetMic?, TargetModifier?, TargetScreen?} (§A12, §B5); `MicMetering`{Mode, TapOwnerCardId?, WantedHeld[] (PlayerKey, MicKey), WantedFree[], SensitivityDb, MonitoringLevel} (§A10, §B6); `MeterLevel`{MicKey, HolderPlayerKey?, Level, PeakDb, NoiseFloorDb, RecentPeakDb, IsLoud} (§B6); `TapEvent`{MicKey, Claim, ClaimantCardId, PreviousHolderPlayerKey?, IsDoubleTap} (§A10); `RawInputFrame`{DeltaSeconds, DevicePresses[], ButtonEvents[], AxisEvents[]} with `RawButtonEvent`{PlayerKey?, DeviceKey, Action, IsPressed, IsKeyboard} and `RawAxisEvent`{DeviceKey, AxisId, Value} (§A12–A13, O4); `InputInfo`{Mode, IsBlocked, HasKeyboardProfile, AnyExpandedControllerCard, Entries[] (PlayerKey, CardId, CanControlOvershell, CanControlMenus, IsExpanded, Phase, TopScreen, IsReady)} (§A12); `CardActivity`{CardId, ButtonLit, MicLevel, Punch} (§A13, §B4); opaque keys `CardId`, `PlayerKey`, `ProfileKey`, `MicKey`, `DeviceKey`, `SongKey`, `PresetKey` each carry one `Id` (§B2).

External/leaf contracts (pinned here, implemented outside; † = provisional per O3/O6): `ProfileStore` — info reads for players/profiles/devices/settings/dialog/keyboard presence; writes: create/remove/replace temporary joining player†, assign controller/session-only/dropped device, set player order, remember/forget seat, claim profile, ignore device, stamp sitting-out, force mode, save profiles/border picks (§A3–A5, §B2). `SongCatalog` — `SongCatalogInfo`{Songs[] (Key, Charts[] (Instrument, Difficulties[], TierIntensity, TierName))}; `ResolveVocalChart(SongKey, VocalChart)`† → `VocalResolution`{ResolvedChart, SourceInstrument, Changed}; `StartLoadedSong()`; `ApplySessionVocalModifiers(PlayerKey, Modifier[])` (§A7–A9, §B6). `MicrophoneDevices` — connected devices, per-player `MicrophoneInfo`, `SensitivityDb`, `VocalMonitoring`, bind/unbind/save bindings, start/stop meter, set monitoring, read peak, display name (full/base) (§A10–A11, §B6). `IInputSource` — `GetFrame()` (§A12, O4). `IStripView` — exactly `StripPresenter`'s `ShowSeats/RebuildCard/RemoveCard/SetFocus/SetFooterVisible/SetActivity/SetMeterLevels/BeginSongSlideOut/CancelSongSlideOut/ShutdownViews` surface (§B4). `StripSession` — exactly `StripSession`'s `InfoFor/ApplyProfilePick/ApplyInstrumentPick/DropOut/MoveSeat/SaveCardProfile/AnnouncePartChange/FinishMicSetup/UnreadyBlockedVocalists` surface, returning outcomes directly to the calling card handler (§A4–A12). Profile field edits other than instrument picks (difficulty, modifiers, toggles, steppers, presets, border pick) go through `InfoFor` → edit the copy → `SaveCardProfile(copy)`, which writes and saves (§B2, §B6).

Card lifecycle (phase × event → next; side effects in the same step) (§A6, §A12, §B10):

| Current | Event | Next / effects |
|---|---|---|
| (none) | External player appears / seat restore | New `CardState`; `InstrumentRules.ChooseInitialSetup` sets phase (§A2, §A6) |
| (none) | Device join or seat click-join | Joining on Profile Picker; temp player created; no instrument/mics/ready (§A3) |
| Joining | Pick free / same profile | Player replaced (live controller kept if matching, else session-only or dropped remembered); `ChooseInitialSetup` re-runs; non-bot claim + profile save (§A4) |
| Joining | Pick held by staying holder | Swap: holder takes picker's old profile with its controller; both cards `ChooseInitialSetup` (§A4) |
| Joining | Pick held by bot/replay | Holder card/player removed; picker takes profile, then `ChooseInitialSetup` (§A4, §B10) |
| Joining | Pick failed | Stays Joining; Profile Picker rebuilt current (§A4) |
| Joining | `Ignore This Device` | Device ignored, card dropped, toast (§A4) |
| Any | Drop Out, or Back at home (Profile Picker / Instrument-as-home) | Card and player removed; seat freed; focus right-then-left (§A4, §A5, §A12) |
| PickingInstrument | Auto-select succeeds, or instrument/chart pick succeeds | Playing on Main; options (re)collected; part change announced (§A6–A7) |
| PickingInstrument | Instrument pick fails | Stays Picking (or stays pushed); picker rebuilt keeping selection (§A7, §B5) |
| Playing (pushed Instrument) | Instrument pick succeeds / fails | Playing home rebuilt fresh / stays pushed rebuilt in place (§B5) |
| SittingOut | Row pick or Back (unlocked) | Instrument pushed over Sitting Out; success → Playing; locked career bot: no-op (§A8, §B5) |
| Playing/Picking | Input Mode pick, same mode | Screen closes, nothing changes (§A7) |
| Playing/Picking | Input Mode pick, real switch | Profile defaults applied, preset reset if disallowed, announced; song mode: auto-select success → Playing recollected, else had-instrument → Picking home; menu-strip: no instrument logic (§A7) |
| Playing | Ready toggle allowed | `IsReady=true`; song Main shows header-only reading; band rechecked (§A8, §B5) |
| Playing | Ready toggle blocked | Stays unready; card rebuilt so blocker shows (§A8) |
| Playing ready | Back on Main / card click | `IsReady=false` (§A12) |
| Playing ready (vocal) | Any §B6 clearing trigger makes blocker non-null, or mic lost | `IsReady=false` silently; never set ready by clearing (§A8, §B6) |
| Any | Player removed externally | Card removed; seat memory forgotten (§A2, §A5) |

Screen-stack/selection rules: home screen is derived from phase, never stored (§A12); push stores the opener row id, pop/`GoHome` restores it (or the named row: Ready after difficulty, Microphones row after mic setup, opener after option screens) (§A12, §B5). Confirming a stepper enters edit (cyan body); steps apply immediately with rounding/clamp/save per step; Confirm/Back/moving away exits edit without leaving (§A12, §B6). Mic removal: first pick sets `PendingMicRemoval` and warning body; selection move, Back, or rebuild clears it; second pick removes and saves (§A10, §B5). Rebuild of the same screen keeps selection and stepper edit if the row exists, else default/first rule (§A12).

Session/host lifecycle (§A1, §A14, §B1):

| State | Event | Transition / effects |
|---|---|---|
| Closed | Menu-strip open (supporting top menu active) | Close current first; seat restore; focus first occupied; footer 54 (§B1, §B6) |
| Closed | Song open (difficulty screen enables) | Close current first; song instruments computed once; no seat-shift animation (§A7, §B4) |
| Menu-open | Settings/Filters panel opens | Hidden: joining disposed, expanded collapse, seats/players kept, mic mode Closed (§A1, §A14) |
| Hidden | Panel closes | Menu-open collapsed, same seats; cancelled joiners do not return (§A14) |
| Menu-open/Hidden/Song | Support lost, scene disabled, host close | Closed: joining disposed, focus/queue/listening forgotten, metering stopped, subscriptions off after presenters clear; seat memory survives (§A1, §A14) |
| Song-open | Band can start | SongStarting: ready frozen as a copy, input blocked, slide-out begins; outside system stamps/sharing deferred to completion (§A8, §A14) |
| SongStarting | Slide finishes | `CompleteSongStart`: stamps + session vocal sharing applied, song load invoked, then Closed (§A14) |
| SongStarting | Any close route | Slide and pending start cancelled; frozen copy discarded; no load (§A14) |
| Any | Host destroyed | Reverse unsubscribe/dispose; session not reusable (§A14, §B1) |

Freshness/write-order/re-entrancy: (1) Info is fetched at open, whenever the outside data changes, and again before every decision that reads external state — profile choosability at pick moment, pickable/playable at pick and at blocker computation, mic counts at claim (§A4, §A7–A10). (2) `CardInfo.DataVersion` increments on any outside system-visible change affecting that card; a builder or rule receiving a stale version discards its result and rebuilds from fresh card info (§B2, §B6). (3) Join presses captured in frame N are processed at frame N+1 start in press order, each fully revalidated (§A3). (4) Seating write order is fixed by §B6: compute arrangement → set player order → write seat memory → mutate card states → broadcast (§B6). (5) Profile-pick write order: validate fresh → apply swap/take/removal in `ProfileStore` → claim+save (non-bot success) → reset both cards via `ChooseInitialSetup` → rebuild (§A4). (6) Mic write order: validate limit/ready/sibling → bind/unbind through `MicrophoneDevices` → save bindings → refresh cards → unready if now missing a microphone (§A10). (7) Events raised while a session apply/broadcast is in progress are queued and dispatched only after it completes; presenters never call back into the session mid-rebuild (§A12). (8) Unreadying only ever unsets ready, and only for the §B6 triggers (§A8, §B10). (9) Collecting options writes the fallback-resolved current difficulty back through `ProfileStore` in the same step (§A7, §B6).

## C5 Sequence flows

Completions folded back while tracing (no floating fix list): join-queue processing point → C2 step (4) + `ProcessJoinQueue` (§A3); song-slide completion → `SlideOutFinished`/`CompleteSongStart` (C2/C3) (§A14); mic-claim final authority → `StripSession.ApplyMicTap` (C3) (§A10); builder card info → `CardInfo` (C4) (§B5); header-area/wheel/stepper-half presenter events → C3/C6 (§A12). Recorded pins where a rule is observable but its mechanism is not in A/B: O1–O6 (C2).

**Menu-strip open** (§A1, §B1): 1. Menu system calls `StripHost.OpenMenuStrip()` when the top menu supports the strip and is active. 2. Session closes any current session, sets `Mode=MenuStrip` with an empty `SongChoice`. 3. Session fetches players, calls `Seating.ArrangeSeats` (restore remembered seats first, then fill; `Opened`) and writes order/memory (§B6). 4. For each player a card is created and `ChooseInitialSetup` yields Playing/collapsed/Main — no instrument logic (§A6). 5. `ShowSeats` creates views with no seat shift; menu arrivals that are `Added` rise (§B4). 6. Footer shows; strip order is 107 only while a card is expanded/collapsing (§B1, §B6).

**Song open** (§B1, §A7): 1. Difficulty screen calls `OpenSong(SongChoice)` with its ring template present in the song choice. 2. Session computes the song instrument list once via `InstrumentRules.SongInstruments` (§A7). 3. Seats restore as above (`Opened`, no shift animation); every arrival rises from below in song mode (§B4). 4. Each card runs `ChooseInitialSetup`; focus is the first occupied seat (§A2, §A6, §B6).

**Join by device** (§A3): 1. `InputRouter` sees a press from an unowned, non-ignored device and raises `DeviceJoinPressed`; host wiring calls `EnqueueDeviceJoin`. 2. Next frame `ProcessJoinQueue` revalidates free device and room (<32). 3. `ProfileRules.DeviceJoinProfile` chooses the device-associated profile, else most-recent free non-bot; none → nobody joins. 4. ProfileStore creates the temporary player; a Joining card takes the first free/end seat; `SeatArrangement(Joined)` (slot rise delay 0.6s) updates layout (§B4, §B6).

**Seat click-join** (§A3, §B5): 1. `StripPresenter` raises `JoinSlotClicked(seat)` for a full seat or the spare add-tab. 2. Host calls `ClickSeatJoin(seat)`, which rejects when blocked/full/no profile. 3. `ProfileRules.SeatJoinProfile` prefers free non-bot, then bots, most-recent first. 4. A controllerless Joining card enters exactly that seat (§A3).

**Profile pick, including swap and steal outcomes** (§A4, §B5): 1. `CardHandler.HandleRowAction(PickProfile)` asks `ProfileRules.ProfilePickFor` over fresh card info. 2. Free/same: session `ApplyProfilePick` replaces the temporary player (controller kept if matching, else session-only, else dropped-device remembered), claims+saves for non-bot, and `ChooseInitialSetup` runs — forced Vocals first for a controllerless seat-joined non-bot (§A4). 3. Swap: ProfileStore moves the picker's old profile to the holder (holder keeps its controller), both cards reset via `ChooseInitialSetup` (§A4). 4. Holder-leaves (bot/replay holder only): holder removed, picker takes the profile (§A4, §B10). 5. Failed: picker rebuilt current; Bots row pushes the Bot Picker sorted by name then Cancel (§A4, §B5). 6. `Drop Out` on picker or Main, or Back at home, calls `DropOut` on the session (§A4, §A12).

**Instrument pick** (§A7, §B5): 1. Main Instrument row clears ready and pushes Instrument; home Picking cards start there. 2. `PickerOptions` lists pickable instruments native-mode first (stable), with 5-fret suffix and tier second line; Party Vocals yields chart rows (below). 3. Pick revalidates pickable; failure rebuilds in place keeping selection (§A7). 4. Success via session `ApplyInstrumentPick`: set current instrument, update preferred only if the old preference was also offered, reset a disallowed engine preset, announce part change, (re)collect options via `CollectOptions`, clear blocked ready vocalists except the picker, and land Playing on Main rebuilt fresh (§A7, §B5).

**Vocal-chart pick** (§A9, §B6): 1. `VocalLeader` finds the first eligible singer in seat order; each singer's leader is the first eligible singer strictly before them. 2. Only the leader's picker shows Solo then Harmony rows, each enabled only when playable on every song; followers see only the leader's chart row. 3. Leader pick saves the leader's chart preference; follower pick (their row) never overwrites their saved preference. 4. Instrument rows show the resolved chart with `(fallback)` / `(following {name})` suffixes from `VocalChartInfoFor` (§A9, §B6).

**Ready toggle to song start** (§A8): 1. Toggle calls `ReadyRules.CanToggleReady` on fresh card info; blocked → rebuild showing the blocker (top label, mic-row body, or instrument-row body per `BlockerKind`). 2. Allowed → `CardState.SetReady(true)`; a ready card shows no blocker (§A8, §B10). 3. Session recomputes `CanStart` (≥1 ready, none undecided; sitting-out never blocks, stuck/locked only gate Confirm) after every relevant action (§A8). 4. When true: frozen copy, block input, `BeginSongSlideOut` (0.3s hold, then slides) (§B4). 5. `SlideOutFinished` → `CompleteSongStart` stamps sitting-out, shares leader modifiers for the session, invokes the load, then closes (§A9, §A14).

**Microphone claim by tap** (§A10, §B6): 1. Only mic-using cards (Vocals mode, non-bot, non-replay) can push Microphones; its prompt follows the §A10 priority. 2. While any card shows it, session puts microphone metering in Listening: held mics of non-replay players plus free inputs are metered (sound-server inputs only if no other free input), held mics muted. 3. Tap owner = first listening card in seat order; a loud tap (≥ sensitivity and ≥15dB above floor) on a free mic, within 15dB of the loudest loud mic and not sibling-suppressed (sibling claims defer 0.05s), within the 7 limit → `TapResolved(FreeClaimed)`; held takes also need a double-tap (0.1–1.0s) and a non-ready holder. 4. `ApplyMicTap` revalidates, binds/saves through `MicrophoneDevices`, refreshes cards, and un-readies a vocalist now missing a mic (§A10, §B6).

**Microphone removal, two-step** (§A10, §B5): 1. First pick on a mic row → `RequestMicRemoval`; body becomes `Remove {name}?` in warning color. 2. Moving selection, Back, or rebuild clears the pending step and restores the name. 3. Second pick: bound → stop metering and unbind; saved-missing → remove saved binding; save bindings; refresh all cards. 4. Leaving (Done/second Back) runs `FinishMicSetup` — song-mode auto-select attempt for Vocals cards — and pops to Main focusing the Microphones row (§A10, §A7).

**Hide** (§A1, §A14): 1. Settings/Filters opens over menu-strip → host `Hide()`. 2. Session disposes joining cards/players, collapses expanded cards, keeps seats/players and seat memory; microphone metering becomes Closed; footer/order effects clear (§A10, §B1). 3. Panel closes → `Unhide()` shows the collapsed strip with the same seats; cancelled joiners stay gone.

**Close/reopen** (§A14, §B1): 1. Any close route calls `Close()` (song-start slide, if any, is cancelled first). 2. Joining players disposed, cards/focus/queue/listening forgotten, metering stopped, presenter views cleared (§A14). 3. Seat memory survives in `ProfileStore` (§A5). 4. Reopen rebuilds solely from current players, restores saved seats before filling, and re-runs `ChooseInitialSetup` per card — nothing else survives (§A2, §A6, §B10).

## C6 Presenter internals

Completions folded back from presenter needs: `ScreenContent.Header`/`HeaderInfo` and `SeatFrame` (C4) carry everything a view binds (§B4); `CardActivity`/`MeterLevel` (C4) are the only live read surfaces (§A10, §A13); `SongChoice.HasRingTemplate` gates ring rows (§B9); footer/order are presenter-owned methods (C2/C3) (§B1).

**View anatomy** (§B4): `StripPresenter` owns the footer bar (height 54), the centered seat row, and join slots; `CardPresenter` owns, top to bottom, border image, card background, header layout (avatar/icon + heading), and the rows viewport (mask, scroll rect, rows root, scrollbar). Join slots are presenter-created siblings, not cards: full slot shows the centered prompt, spare slot shows only the add-tab mark, both clickable (§A3, §B4–B5).

**Row-kind → template/binding mapping** (§B4–B5): Button→normal template (52, single-line); TwoLine→normal template forced 72 with header/body; ReadyButton→green template (52, green text on plain fill); SmallButton→small-red template (52, red text; `IgnoreDevice` accent override, white when selected); Instrument→instrument template (+ring row only in song mode with a template, height 72 + ring rows of 40/6/8 per §B4); Profile→profile template (64, avatar left, square-cropped/flipped per §B4); Stepper→stepper template (72, `<  value  >`, halves below); Meter→meter template with left-anchored fill `#2DD9FE59`; Toggle→modifier template with check graphic; Label→normal template as title (52, or given/wrapped height). Binding is total per row info: text/second line, enabled (alpha 0.3, non-raycast, unselectable when disabled), warning/current/edit cyan rules, wrap growth +20, divider on every row after the first (hidden above/below the selected row, thickness 1/canvas scale), and the row's action are all (re)set on every bind; no field carries over from a previous row info (§B4).

**Pooling** (§B4, §B6): owner is `StripPresenter` (shared by all cards; `CardPresenter` returns its rows through it). One pool per row kind. Ceiling per kind = 32 seats × the largest same-kind row count on any one §B5 screen (ReadyButton 32, Meter 224 = 32 × 7-microphone cap, plain-Button 192 = 32 × 6 difficulties, every other kind by its largest §B5 per-screen count; catalog-driven kinds — Profile, preset Option, Toggle, Instrument — instead use the current external list count × 32, since Parts A/B bound those lists only by the external catalog). Ceilings bound retention only — pools grow to actual simultaneous rentals. Return discipline: deactivate, detach to the pool root, clear row info/listeners/text/colors/check/fill/avatar/ring children, reset transform. Rent discipline: rebind every field from the new row info before activation. Reconciliation with §B4/§B6 rebuild semantics: row destruction/recreation is observable-logical — every rebuild returns all rows and rebinds fresh ones, so no state survives except the §A12 selection/stepper carry-over held in `CardState`; only inactive Unity objects are reused. Cards and join slots are *not* pooled: displaced slots slide off and are destroyed, new slots are created at their frames, and a card inheriting a seat destroys the replaced slot immediately (§B6).

**Rebuild vs refresh** (§A12, §B5): *Rebuild* (screen pushed/popped, options version changed, blocked-toggle or failed-pick rebuild) returns every row to its pool and binds the new `ScreenContent`. Selection restore priority, exactly: (1) the card's current row id if it still exists and is selectable (a stepper edit in progress on that row is likewise preserved); (2) the content's `DefaultRowId` (which already encodes current-value marking and screen defaults, §B4–B5); (3) the first selectable row; (4) none. Scroll: a newly opened screen scrolls to top; a same-screen rebuild keeps scroll except revealing the restored selection (§A12). *Refresh* (activity, meter levels, focus border, seat frame, header info) touches no row bindings. *Seat-arrangement application* keeps the `CardPresenter` for any surviving `CardId`, repositions/resizes it, creates views for new cards, and slides/destroys removed ones per `SeatTiming` (§B4, §B6).

**Presenter-local input** (§A12): hover over a row raises `HoverRequested` (session selects the row and, in the strip, focuses that card); row click raises the row's `RowAction`; header-area click raises `HeaderAreaClicked` and the session interprets it (collapse on pushed screens in menu-strip, drop out on Profile Picker, expand a collapsed card, un-ready a ready card, back on an expanded Main header) (§A12); wheel scrolls only that card's viewport and never changes selection (§A12); a stepper row's left half raises `StepperStep(-1)`, its right half `StepperStep(+1)` (§A12, §B6). Join-slot click raises `JoinSlotClicked(seat)` (§A3).

**Scrolling/fitting** (§B4): on every rebuild/resize the card presenter re-measures wrapped rows (+20 when wrap triggers), sets viewport preferred height to `min(content, max(52, stripHeight − (175 expanded / 157 collapsed)))`, sizes the scrollbar to `min(15, cardWidth × 0.08)` with matching right padding when content overflows, forces layout, sizes dividers, applies the 28-softness viewport mask pads (top/bottom within 0.5 of the edges), and reveals the selection. Header icon size/spacing, profile-avatar fitting, and seat-row geometry use the §B4 formulas verbatim (460 max width, 8 spacing, 72 spare tab, centered row).

**Motion/feedback ownership** (§B4, §B8): `StripPresenter` owns card rise/fall, collapse slide, seat shift, slot rise/slide-off, and the song-start slide (all 0.3s OutCubic except slide-offs InCubic; song start holds 0.3s before sliding; delays and the <0.5 snap from `SeatTiming`, §B6). `CardPresenter` owns the header punch (to 1.05 over 0.08s, back over 0.14s), combining button-lit state and mic level (0.25–0.9 → up to half punch share) from `CardActivity`, plus the 0.08s lit fade and 0.1s hold-lit delay (§A13, §B8). Meter fill is a direct clamped-level anchor set from `MeterLevel` (level smoothing itself belongs to `MicMeterService`, §B6). No presenter motion changes session state, except that the song slide's finish is the single trigger for `CompleteSongStart` (§A14).

*End of Part C draft.*



