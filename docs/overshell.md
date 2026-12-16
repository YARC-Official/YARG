# Overshell (Band Strip) — Refactor Spec

This document pins the behavior of the Overshell, the strip of player cards along the bottom of the screen, so it can be refactored in place without changing what players see or do. Parts A and B describe behavior and appearance only, not how the code is organized. Part C is a draft architecture worked out from Parts A and B, then adjusted only where a hard outside constraint (Unity serialization, menu navigation contracts, the player/profile model, existing callers) forces it.

Scope: refactor-in-place mode. Behavior is pinned for every flow the refactor touches (all of the Overshell's own logic). Visual values are listed where the presenter code owns them. Prefab-authored layout and art are not re-mined, because the refactor does not touch prefabs; they are listed by role. Measurements are Unity UI units (canvas reference pixels) unless marked as screen pixels. Times are seconds of unscaled time.

---

## Part A — Behavior Rules

### A1. When it appears

- The Overshell has two modes:
  - **Song mode**: shown on the Select Difficulty screen for one chosen song (or the current setlist). Players ready up, and the song starts when the band is ready.
  - **Menu-strip mode** ("everywhere"): shown on every menu screen that opts in. Players can join, drop out, change profiles and change settings, but there is no song and nobody readies up.
- Song mode opens when the Select Difficulty screen opens, and closes when that screen is disabled.
- Menu-strip mode opens when the top menu on the menu stack opts in and is active. It closes when the top menu does not opt in.
- While the Settings menu or the Filters menu is open, the menu strip is **hidden**, not closed. Hiding it:
  - collapses every expanded card;
  - removes every card that is still choosing a profile, and disposes that player;
  - clears any queued join presses.
  
  Unhiding shows the strip again with the cards as they were.
- Opening either mode first closes whatever was open.
- On open, every existing player gets a card. Seats are restored from memory: each player goes back to the seat they last sat in (for this run of the game) if that seat is free, and everyone else fills the first empty seats in order.
- Focus starts on the first occupied seat.
- There are always at least 4 seats, plus one spare seat once every seat would otherwise be taken (see B6.1).

### A2. Joining

- **Pressing a button on an unclaimed device** queues a join:
  - MIDI ports are mapped to their joinable device first.
  - Ignored devices and devices already in the queue never enter it.
  - The queue is drained once per frame in press order, and then always emptied. A press is skipped if joining is not allowed right now, or if that controller already belongs to a player.
- **Joining is allowed** only when the song is not starting, the strip is not hidden, no dialog is open, and the band is not full (fewer than 32 players).
- **Which profile a device join uses** (its best guess at who picked the controller up; only untaken profiles count):
  1. The profile that most recently dropped out while using that controller this session.
  2. The profile associated with that device, if nobody has dropped out this session or that profile has itself dropped out this session. A stale association to someone not playing tonight never beats a fresh drop-out.
  3. The profile that most recently dropped out this session.
  4. The most recently used profile that is not a bot.
  - If there is none, nothing happens.
  - The new player is created without auto-resolving devices, and creating it does not update the profile's last-used time. The pressed device is attached to the player.
  - A new card goes back to the seat its profile left when it dropped out, if that seat is empty. Otherwise it sits in the first empty seat (or a new seat at the end). It starts on the profile picker.
- **Clicking an empty seat** (its "Press to Join" slot, or the spare seat's add tab) joins a player into exactly that seat.
  - The profile is the untaken profile that most recently dropped out this session. Otherwise it is the best untaken one: non-bots beat bots, and then the most recently used wins.
  - The player is created with auto-resolved devices.
  - The card has no join device and starts on the profile picker.
  - Clicking does nothing while joining is not allowed.
- The first card to arrive takes focus if nobody has it.
- **Profile picker** rows, in order:
  1. The join device's name (label, only if the card was joined by a device).
  2. Every choosable non-bot profile, by name (case-insensitive, current culture). The order is fixed so players can learn where their name is; it never depends on who played last. The highlighted row is the card's own (guessed) profile.
     - Profile names on one card share one font size: the largest size (up to 28) at which every name fits on one line, but never below 14. A longer name is cut with an ellipsis. Avatars take at most 18% of the card width. Names are centered on the card (lined up with the other rows) when every name fits that way at 22 or larger; otherwise the whole card switches to centering names in the space beside the avatar. Sizes and alignment are matched again whenever the card's width changes. Avatars are drawn from one small square thumbnail (at most 128 pixels, cut from the center of the image) made once per avatar while the strip lives and shared by every card's rows and header, so a large avatar image never stalls a redraw.
  3. A **Bots** link "N available", if any choosable bots exist. It is the default row when the card's current profile is a bot.
  4. **Ignore This Device** (only if joined by a device).
  5. **Drop Out**.

  The row for the card's current profile is the default row.
- **Choosable**: a profile is choosable unless another seated card that is not itself joining holds it and has a controller assigned.
- The **Bots** screen lists choosable bots by name, then **Cancel** (which goes back).
- **Ignore This Device** adds the device to the ignored list, drops the card out, and shows the toast "Device ignored. You can see and restore ignored devices in Settings".
- Back on the profile picker drops the card out.

### A3. Picking a profile (the signature swap)

- **Confirming a disruptive take**: picking a profile held by another card that is playing (a person without a controller, a bot or a replay) only arms it the first time. The row turns into "Take NAME?" in the warning color, and picking it again does the take. Selecting any other row, or Back on the profile or bot picker, cancels it (Back then does not drop out). Taking from another joining card needs no confirmation.
- Picking a profile is usually a **swap, not a theft**:
  - **Same profile** as the card already has: accepted. The card restarts with it.
  - **Free profile**: this card's player is disposed and recreated for the picked profile. It keeps its live controller.
  - **Held by another card whose player is a person**: the two cards trade profiles. The picker gets the picked profile, and the holder gets the picker's old profile. Each keeps its own live controller. The holder goes back to the profile picker to choose again; it does not start with the traded profile.
  - **Held by a bot or a replay**: that card leaves the band (it is removed). The picker takes the profile.
  - **Not choosable, unknown, or taken outside the band**: refused. Joining cards refresh, and nothing else changes.
- **Live controller**:
  - For a card joined by a device: that device if the player still has a matching controller.
  - Otherwise: the player's first controller.
  - If no live controller survives, the old join device is remembered as "dropped" on the new player, so it can be re-claimed.
- After a successful pick:
  1. A non-bot profile is claimed (its last-used time updates).
  2. The picker restarts with the new profile (A4).
  3. Seat order is written to the game, and the seats settle.
  4. Profiles are saved.
- **Restarting with a chosen profile**:
  - If the player has a controller but no bindings for the profile's mode (and is not a vocalist with a mic), the profile switches to the first input mode in the catalog order (B3.4), skipping Vocals, that the controller has bindings for.
  - A **controllerless click-join** (card joined by click, profile not a bot, no controller assigned) is forced to Vocals. In song mode it then collects options and goes straight to playing. In menu-strip mode it initializes normally.
  - Otherwise the card initializes normally (A4).
  - In song mode, a restart also un-readies any other vocalist whose readiness is now blocked.

### A4. How a card starts

- **Menu-strip mode**: playing, collapsed.
- **Song mode**: the profile's saved modifiers are restored first, then:
  1. A bot in a career run is **locked sitting out**. Its card shows "Skipping This Song", disabled.
  2. Otherwise, the **auto-selected instrument** is tried: the preferred instrument, then the current one, the first that the song offers and the player can pick (B6.3). It becomes current, the card collects its options (B6.4), and the card starts playing, open.
  3. Otherwise, if any instrument is pickable, the card starts on the **instrument picker**.
  4. Otherwise, the card plays its current instrument with collected options. It shows as sitting out (A6) because nothing is pickable.

### A5. Card screens and actions (song mode main screen)

- **Main screen**, top to bottom:
  1. If the card is not ready and has a ready blocker placed at the top, that blocker's message appears in warning red.
  2. If the card has a ready blocker (wherever its message is placed), a **Sit Out** button takes the Ready button's place, in the same style with orange (#FF9F1A) text; while highlighted it uses the Ready button's highlighted text color, and it goes back to orange when the highlight leaves it. The blocker's message stays where it is, and the default row stays where it would be (Microphones when a mic is missing), so the fix comes before sitting out.
  3. If there is no blocker:
     - a missing-microphones warning (vocalists with saved mics that are not connected);
     - the **Ready / Unready** button.
  4. If any instrument is pickable:
     - the **Instrument** row (with instrument rings when the screen provides them);
     - the **Difficulty** row.
  5. **Adjustments** (summary of modifiers and accessibility).
  6. **Microphones** (vocalists who are not bots or replays).
  7. **Settings**.
  8. **Drop Out**.

  When the card is ready, every row except Ready and Drop Out is disabled.
- **Menu-strip main screen**: Microphones (vocalists only), Settings, Drop Out.
- A collapsed card has no rows, just its header.
- **Ready blockers** (song mode, card not a replay), first match wins:
  1. Not a vocalist and no playable instrument → the no-playable-instruments text (B6.6), at the top.
  2. Vocalist and the song has no vocals part → "No vocals part", at the top.
  3. Vocalist missing a microphone → "No microphone assigned", on the Microphones row.
  4. Vocalist over the 7-mic limit → "Vocals supports up to seven microphones per profile.", on the Microphones row.
  5. Vocalist whose leader's vocal chart is not playable on every song → "Selected vocal chart unavailable", on the Instrument row.
- **Ready** toggles readiness, but only if the card has no blocker (un-readying always works).
  - Readying plays the slide-down-and-collapse animation, and then the card redraws as a ready header.
  - Un-readying redraws from the top edge.
- **Sit Out** works only while the card is blocked. The player stays seated and connected but skips the song. Like readying, it plays the slide-down-and-collapse animation; the collapsed header reads "NAME · Sitting Out" in orange (#FF9F1A). Back on Main, or clicking the card, undoes it and redraws from the top edge, showing Ready if the blocker has cleared meanwhile. A sat-out card stays sat out if its blocker clears.
- **Picking an instrument**:
  1. Refused unless the instrument is pickable.
  2. For Party Vocals, a chart must be given and be playable on every song. A follower may only pick its leader's chart. Only the leader's pick writes the profile's chart preference.
  3. The instrument is set on the profile (B6.5). If the engine preset is not allowed for the new mode, it resets to Default.
  4. Part-change listeners are told, options are re-collected, and the card plays, open.
  5. Other vocalists whose readiness is now blocked are un-readied.
  6. A successful pick resets the card's screen. A refused pick just redraws.
- **Difficulty** picks set both the current and the fallback difficulty, save, and return to the main screen with Ready selected.
- **Back** by screen:
  - Profile picker: drop out.
  - Instrument picker as the card's home: drop out.
  - Main screen:
    - ready card: un-ready;
    - sat-out card: stop sitting out;
    - otherwise: collapse (menu-strip only; it does nothing in song mode).
  - Sitting-out screen: open the instrument picker (unless locked).
  - Microphones screen: cancel a pending remove question, else finish mic setup and go back.
  - Any other screen: go back to where it was opened from.
  
  If a stepper is being edited, Back only stops editing.
- **Start** toggles a card between expanded and collapsed. It is ignored while joining.
- **Confirm** on a collapsed card expands it. Otherwise:
  - on a stepper, Confirm toggles editing;
  - on anything else, Confirm picks the selected row.
- While a stepper is being edited, Up/Down step it (Up = +1, Down = −1). Left/Right step the selected stepper any time.
- **Clicking a card**:
  - On a screen other than Main, clicking the header area drops out (profile picker) or collapses the card. Clicks on the row area do nothing there.
  - On Main: a ready card un-readies, and a sat-out card stops sitting out. Otherwise a collapsed card expands. Otherwise, in menu-strip mode, a header click acts as Back.
  - Clicks are ignored while the song is starting, the strip is hidden, or a dialog is open.
- **Hovering** a row selects it. A mouse hover also focuses the card. Hovering a different row on the Microphones screen cancels a pending remove question.

### A6. Sitting out, stuck, and the start rule

- A card counts as **sitting out** when any of these is true:
  - it is on the sitting-out screen;
  - it chose Sit Out on Main;
  - it is on the instrument picker with nothing playable;
  - in song mode, it is on Main with nothing pickable.
- A card's **classification**:
  - **Locked sitting out**: sitting-out screen and a career bot.
  - **Sitting out**: sitting-out screen; or Sit Out chosen on Main; or nothing playable on its home instrument picker; or nothing pickable on Main (song mode).
  - **Stuck**: nothing playable on an instrument picker that was opened on top of another screen.
  - **Ready**: on Main, ready, and unblocked.
  - **Undecided**: anything else.
- **The song starts** as soon as every occupied card is decided (not Undecided) and at least one card is Ready. It is re-checked after every band change.
- **Confirm (the green action) is enabled** while at least one card is neither Stuck nor Locked sitting out.
- None of this applies in menu-strip mode.
- **Starting the song**:
  1. Input is blocked.
  2. Every card and join slot slides down off screen.
  3. When the slide ends, each player is marked sitting out or not, from their card.
  4. The first singer's modifiers are shared for this session with the other vocal players who are not sitting out.
  5. The screen's start action runs (gameplay loads).
  
  Closing the strip during the slide cancels the start and unblocks input.

### A7. Vocals, leaders and charts

- The **first singer** is the first seated card, in seat order, that has chosen an instrument, is not a replay, is in Vocals mode, and is not sitting out.
- A card's **leader** is the first singer seated before it, or the card itself if there is none.
- Followers sing their leader's chart. The instrument row shows:
  - the effective chart name;
  - on a second line, "(fallback)" when the song resolves the requested chart to a different one, then "(following NAME)" for a follower, separated by a space. The row grows by one wrapped line when this second line shows.
- The instrument picker offers Solo and Harmony charts to a leader, and only the leader's chart to a follower. A chart not playable on every song is disabled.

### A8. Microphones

- The **Microphones** screen, top to bottom:
  1. A prompt (B5).
  2. Every held mic as a live meter row.
  3. **Done**, which is the default row when the player has a mic assigned.
- Saved mics that are not connected are not listed.
- **Removing a mic takes two picks.** The first pick on a mic row asks "Remove NAME?" in warning red. Picking the same row again removes it and saves the bindings. The question also clears if that mic disappears.
- While any card shows its Microphones screen, that card **listens for taps**:
  - Tapping the top of a free connected mic claims it for that card's player.
  - Double-tapping a mic another player holds takes it, unless that holder is ready or the receiver is at the mic limit.
  - Claims save the bindings and refresh the cards.
  - A tapped mic belongs to the player only while they keep that profile. When the card drops out, switches profile or has its profile taken, every mic it tapped in (and has not removed) comes off the profile and the bindings are saved, so the next player can tap it. Mics bound on the Profiles screen are never tapped in, so they stay and open again on every join.
  - Tapping a mic the player has saved but that never opened opens it.
  - Held mics are muted while listening, so taps show on the meters but are not heard.
- When nobody is listening and the strip is showing cards, seated players' mics are metered with normal monitoring (ambient), with no claiming.
- A vocalist who loses their microphone while ready is un-readied.
- Microphone hot-plug refreshes cards.

### A9. Settings, position, presets

- **Settings** rows:
  - Input Mode;
  - Highway (not in Vocals mode);
  - Engine Preset (when the mode has it);
  - Color (border color stepper);
  - Menu Control toggle (when available, not for bots);
  - Position;
  - Done.
- **Highway** rows:
  - Note Speed and Track Length steppers;
  - Highway Preset and Note Theme (when available);
  - Lefty Flip (modes that support it);
  - Done.
- **Setting availability** is collected across the profile's current mode plus Vocals. Bots drop the bot-irrelevant settings (B3.6).
- **Input Mode** lists the catalog modes (B3.4). A person only sees modes they can currently play, plus their current mode. A bot sees every mode.
  - Picking a mode applies that mode's defaults and refreshes the player's device mode.
  - In song mode, the card then re-collects options if an instrument auto-selects, or reopens instrument choice if it had already chosen.
  - The card then returns.
- **Presets** list built-ins, then customs, each in container order. Engine presets are filtered to those allowed for the mode. Picking one saves and returns.
- **Position** has Move Left and Move Right (disabled at the row ends and against the spare seat), then Done.
  - Moving swaps the card with its neighbour seat, writes seat order, and saves.
  - Selection stays on the same-direction button while it can still move, otherwise it jumps to the other one.
- Any profile edit notifies profile listeners and saves profiles.
- Border color steps are saved per profile by the border-color store.

### A10. Leaving and input routing

- **Drop Out** disposes the player, removes the card, and settles the seats. The card slides down and is destroyed.
  - When a playing person (not joining, not a bot, not a replay) drops out, the profile's last-used time updates and profiles are saved. The band also remembers, for the rest of the session (seat memory), the seat it left and the controllers it was using, which drive the join guess and seat above.
- When a player is removed elsewhere in the game, its card is removed and its remembered seat is forgotten. When a player is added elsewhere, it gets a card. The Overshell ignores these notifications for players it is creating or disposing itself.
- **Song mode input** uses its own navigation scheme: Up, Down, Confirm, Back (shown in the help bar) and Left, Right (hidden). Restricted players are allowed. The scheme is pushed once no dialog is open.
  - Key presses are queued and handled on the next frame.
  - A press from a player whose profile cannot control the Overshell goes to the menu. So does a press with no card.
  - A keyboard/mouse press goes to the focused card.
  - Back at a card's top level (main screen not ready, or the sitting-out/instrument home) exits the screen, but only if the presser may control menus.
  - No presses are handled while the song is starting.
- **Menu-strip input** intercepts menu actions before the menu sees them. Nothing is intercepted while the strip is hidden or a dialog is open.
  - A press only reaches the presser's own card, and only if they may control the Overshell. Keyboard/mouse presses reach no card.
  - **Start** always goes to the card (toggling it).
  - An expanded card consumes the press if it uses it.
  - A collapsed card belonging to a player who cannot control menus expands on Confirm.
  - Otherwise, Confirm and Back are swallowed while any **controller card is open** (expanded, not sitting out, with a controller assigned), so they cannot leave the menu.
- **Correction — mouse focus moves**: a keyboard/mouse Left/Right press never moves focus between cards. It goes to the focused card (stepping a selected stepper), because a focused card always exists whenever any card does.

---

## Part B — Buildable Detail

### B1. Hosts, lifecycle, layout contracts

- **Strip host**: one object in the menu scene (serialized on the menu manager), shared by both modes.
- **Song host**: the Select Difficulty screen.
  - On enable it opens song mode with:
    - the song choice: the songs (the setlist's resolved songs, or just the song), the current song, and whether this is a career run;
    - an optional instrument-ring template;
    - a start action (load gameplay);
    - an exit action (pop the menu).
  - On disable it closes the strip.
- **Menu host**: the menu manager re-evaluates the strip whenever a menu is pushed, popped, enabled, disabled or reactivated, and whenever Settings or Filters open or close.
  - It opens menu-strip mode when the top menu supports it and is active, and closes it otherwise.
  - It then hides the strip if Settings or Filters is open, and unhides it if not.
- **Open/close/hide semantics**:
  - **Open**: close what was open, install input, show the strip, reserve its layout, create the cards, start activity feedback.
  - **Close**:
    1. cancel any song start;
    2. stop listening to players and devices;
    3. clear the join queue;
    4. dispose joining cards' players;
    5. destroy every view immediately;
    6. remove input;
    7. release the layout;
    8. stop activity feedback.
  - **Hide**: collapse cards, remove joining cards, deactivate the strip, release the layout. Players and seats stay.
  - **Unhide**: reactivate and re-reserve.
- **Layout reservation**:
  - The strip's footer background is 54 units tall.
  - While the strip is visible, the help bar is lifted by the strip's height in screen pixels (54 × the strip canvas scale factor).
  - Every bottom-inset surface re-applies its bottom offset: its authored margin, plus the help bar (unless it opts out), plus the strip, converted to its own canvas units.
  - The music library's help-bar spacer adds the 54-unit strip height.

### B2. Data consumed

- **Players and profiles** (the game's live roster). The Overshell creates and disposes players, writes seat order into the roster, claims profiles, and saves profiles.
  - Profile fields read or written:
    - name, bot flag, last-used time, avatar;
    - input mode, current instrument, preferred instrument;
    - current difficulty, difficulty fallback;
    - modifiers (active, saved, session);
    - party vocals chart preference;
    - note speed, highway length;
    - engine, theme and highway presets;
    - open-lane display type;
    - can-control-menus, can-control-overshell;
    - lefty flip.
  - Player fields: profile, device info, replay flag, sitting-out flag, missing-microphone flag.
- **Device info**: controllers, session controllers, held microphones, saved-but-missing microphones, mic count, controller/microphone-assigned flags, gameplay bindings per mode, dropped-device memory.
- **Devices**: ignored-device list, controller ownership, joinable-device mapping for MIDI ports, connected microphones.
- **Microphone bindings**: saved through the bindings store.
- **Border colors**: a per-profile choice index (0–7) with a change event.
- **Machine settings** (read live): microphone sensitivity (dB) and vocal monitoring level.
- **Song choice**: songs, current song, career flag. A song provides its instruments, the difficulties charted per instrument, and vocal chart resolution.
- **Seat memory**: each player's last seat index, held in memory for the run (not persisted). It is rewritten whenever seats settle, and forgotten for a player who leaves the game externally.

### B3. Reference tables

- **B3.1 Modes**: Song (song mode), Song starting, Menu strip, Menu strip hidden, Closed.
- **B3.2 Card phases**: Joining (home = profile picker), Picking instrument (home = instrument picker), Sitting out (home = sitting-out screen), Playing (home = main screen). Only a playing card can be **Open**, **Collapsed**, **Ready** or **Sat out**.
- **B3.3 Screens**: Profile picker, Bots, Main, Difficulty, Instrument, Adjustments, Modifiers, Accessibility, Open Note Lane, Sitting out, Position, Settings, Highway, Input Mode, Engine Preset, Note Theme, Highway Preset, Microphones.
- **B3.4 Input modes (catalog order)**: Five Fret Guitar, Six Fret Guitar, Elite Drums, Four Lane Drums, Five Lane Drums, Vocals, Pro Keys.
- **B3.5 Open-lane display types**: Never, If Chart Contains Opens, Always.
- **B3.6 Bot-irrelevant settings**: Controllers, Microphones, Input Calibration, Menu Control, Overshell Control.
- **B3.7 Border colors (index → name)**: 0 Blue, 1 Orange, 2 Magenta, 3 Lime, 4 Violet, 5 Yellow, 6 Red, 7 Mint. Any other index shows Blue.
- **B3.8 Party vocals chart preferences**: Solo, Harmony.
- **B3.9 Accessibility modifiers**: Opens To Greens, No Kicks, Unpitched Only, and Range Compress. Range Compress appears as the "No Range Shifts" toggle. The Modifiers screen lists the rest, plus Open Note Lane for Pro Keys.

### B4. Visual design (presenter-owned values)

- **Colors**:
  - ready / current / editing: #00D3FF;
  - warning text: #FB443F; a warning row that can be selected ("Take NAME?", "Remove NAME?") turns #FFE14D while highlighted, because the red is unreadable on the highlight;
  - Ignore This Device accent: #FF8C1A, selected text white.
- **Card border**: the player's border color (the default color for a joining card).
  - At rest it is that color × 0.75 when focused, or × 0.5 when unfocused (alpha kept).
  - In menu-strip mode every card counts as focused.
  - When a keyboard player is connected, song-mode focus is not shown.
- **Activity feedback** ("lit"):
  - When lit, the border shows the full player color and the name tints 60% toward it.
  - **Lit** means a recent control press (0.1 s hold), a control held down, or the player's mic level ≥ 0.25.
  - Unlighting fades over 0.08 s, out-cubic.
  - The header **punch** scales to 1.05: out over 0.08 s and back over 0.14 s (out-cubic). It stays out while a control is held.
  - The mic level also scales the header by up to half the punch, rising from 0.25 to 0.9 level.
- **Text sizes**: label 18, value 28, small text 20.
- **Rows**: row height 52; two-line row 72; a wrapped long row adds 20; each extra Adjustments line adds 34. The instrument row adds the ring row height for its ring count. Difficulty picker rows are plain 52-high rows; instrument and vocal chart picker rows are two-line rows.
- **Header**:
  - icon 38, scaled by min(1, card width × 0.25 ÷ 38), hidden on cards narrower than 110;
  - spacing 10 and margin 40, both scaled by that scale squared.
  - Avatars are center-cropped squares. A profile without an avatar shows its mode icon.
- **Profile rows**: avatar size = min(row height − 12, card width × 0.25). The edge (6 each side) and margin (6) scale with it.
- **Scrolling**:
  - The viewport shows at most the parent's height minus card padding, and never less than one row.
  - The scrollbar is min(15, card width × 0.08) wide and pads the rows only when content overflows.
  - Edge fades hide at the top and bottom ends (0.5 tolerance).
  - Keyboard selection scrolls the selected row into view. Mouse selection does not.
- **Dividers**: 1 screen pixel thick. They are hidden above and below the selected row, and the first row has none.
- **Collapsed card**: the card's bottom padding is trimmed by 18.
- **Strip layout**:
  - cards at most 460 wide, spare-seat add tab 72 wide, 8 between seats;
  - the row is centred: card width = min(460, (strip width − gaps − 72 × spares) ÷ card seats).
- **Motion** (all tweens use unscaled time):
  - Slides are 900 units over 0.3 s. Leaving or song start uses in-cubic; arriving or rising uses out-cubic.
  - Seat shifts move and resize over 0.3 s, out-cubic, skipped below 0.5 units of difference.
  - A screen change animates from the previous top edge: rising if the card grew, or the viewport shrinking from the old height if it got shorter.
  - Collapse slides the card down to its collapsed height over 0.3 s.
  - A card's rise and fall start one frame after the redraw that triggered them. Building a card's rows can make that frame long, and a long frame must not eat the animation.
  - A redraw that lands while the viewport is still shrinking (for example a saved mic finishing opening right after a profile pick) does not cut the shrink short: the viewport keeps shrinking from its current height to the new height, starting at once.
- **Sorting** (menu-strip mode only): the strip canvas sorts at 107 while any card is expanded, collapsing, or leaving, and at its authored order otherwise.
- **Stepper text**: "<  VALUE  >" (two spaces each side).

### B5. Screen-by-screen spec

| Screen | Header | Rows in order | Default / current |
|---|---|---|---|
| Profile picker | "Choose Profile" | device label? · non-bot profiles · Bots "N available"? · Ignore This Device? · Drop Out | card's own profile; Bots if card is a bot |
| Bots | "Bots" | bots by name · Cancel | card's own profile |
| Main (song) | profile ("NAME · Sitting Out" when sat out) | (blocker label? · Sit Out) or (missing-mic warning? · Ready/Unready) · Instrument? · Difficulty? · Adjustments · Microphones? · Settings · Drop Out | Microphones when a mic is missing |
| Main (menu) | profile | Microphones? · Settings · Drop Out | Microphones when a mic is missing |
| Sitting out | profile | "Skipping This Song" (disabled if locked) | — |
| Instrument | profile | per pickable instrument (native mode first, then enum order); Party Vocals expands to chart rows · or the no-playable text label | current instrument/chart, except on the home picker |
| Instrument (home, nothing pickable) | profile | no-playable label · Microphones? · Settings · Drop Out | — |
| Difficulty | profile | possible difficulties in enum order | current (marked) |
| Adjustments | profile | Modifiers summary · Accessibility summary? · Done | — |
| Modifiers | profile | non-accessibility modifier toggles · Open Note Lane (Pro Keys) · Done | — |
| Accessibility | profile | No Range Shifts (if supported) · accessibility toggles · Done | — |
| Open Note Lane | profile | the three display types | current (marked) |
| Settings / Highway | profile | see A9 | — |
| Input Mode / presets | profile | title label · options | current (marked) |
| Position | profile | Move Left · Move Right · Done | — |
| Microphones | profile | prompt? · held meters · Done | Done when a mic is assigned |

- **Microphones prompt**, first match wins:
  1. At the mic limit → "Vocals supports up to seven microphones per profile."
  2. No mics connected → "No microphones connected".
  3. Listening with a free mic available → "Tap the top of your mic to add it".
  4. Player has mics, or is the listener → no prompt.
  5. Otherwise → "Another player is adding mics".
- **Mic names**: a channel's full display name is shown when the same device has sibling channels. Otherwise the device's base name is shown.
- **Selection restore** after a redraw:
  1. the requested row (for example the opener row after going back, or Ready after a difficulty pick);
  2. otherwise the previous selection, if the screen did not change;
  3. otherwise the current/default row;
  4. otherwise the first row.
  
  Stepper editing survives a same-screen redraw. A new screen resets scroll to the top.

### B6. Algorithms and exact rules

1. **Seats**:
   - On open: seat count = max(4, players + 1). Remembered seats are restored first, then the first empty seats are filled in order.
   - Settling: seat count = max(4, occupied + spare), where spare = 0 while anyone is joining and 1 otherwise.
     - Shrinking removes the last empty seats.
     - When there are more than 4 seats, empty seats move to the end.
     - Every seated player's seat is remembered.
   - A **spare seat** is an empty seat when there are more than 4 seats. It shows an add tab.
   - A seated card can move into any seat in range that is not spare.
   - Removing the focused card moves focus to the nearest card to the right, else to the left.
2. **Difficulty fallback**: from the fallback difficulty, walk down to Beginner for the first possible one. If there is none, walk up to Expert+. Possible difficulties are those every song charts for the instrument:
   - vocals: anything but Expert+;
   - Pro Keys: never Beginner;
   - drums accept 5↔4-lane conversion.
3. **Pickable instrument**: the song (current song) offers it for the profile's mode.
   - Vocal instruments: only Party Vocals in Vocals mode, with a mic assigned, a bot, or a mic obtainable.
   - Others: the player is a bot, or has a controller with bindings for the mode.
   - **Obtainable mic**: the player is not a bot or replay, and at least one microphone is connected.
   - **Playable**: the same test without counting an obtainable mic.
   - **Song instruments**: those the current song offers (any mode except Menu and Pro Guitar, excluding Harmony and Vocals) that every song in the choice also has, in enum order.
4. **Options collected**: the modifiers possible for mode and instrument (active impossible ones are removed unless excusable), the excusable set, and the possible difficulties. The current difficulty moves to the fallback result.
5. **Instrument pick on a profile**: set the current instrument. The preferred instrument changes only if the old preference was among the song's instruments.
6. **No-playable text**:
   - bot: "No {mode} parts";
   - vocalist with no mic: "No microphone assigned";
   - no controller: "No controller assigned";
   - no bindings: "No bindings for {mode}";
   - otherwise: "No {mode} parts".
7. **Mic tap claims**:
   - **Loud**: above −160 dB, at or above the sensitivity, and at least 15 dB above a noise floor that follows quieter readings down instantly and rises 3 dB/s.
   - **Meter level**: (dB above the noise floor) ÷ 40, falling at 1.5/s.
   - **Taps**: a hit frame while loud. A tap 0.1–1 s after the previous one is a double tap.
   - **A tap counts** when it is within 15 dB of the loudest loud mic.
   - **Free mic with no sibling on the same device**: claimed at once.
   - **Free mic with a sibling**: claimed after 0.05 s, unless a sibling outranks it on the same mic.
     - Same mic: same device, and either one is silent or their recent peaks (falling 60 dB/s) are within 15 dB.
     - Outranks: a louder, lower-numbered channel; or a held mic over a free one; or one the listener already holds.
   - **Held mic**: needs a double tap and no outranking sibling. The holder must not be ready, and the receiver must not be at the limit.
   - Claimed and taken mics then save the bindings and refresh the cards.
8. **Sitting-out flags at song start**: each player's sitting-out flag = their card is Sitting out, Stuck, or Locked.
9. **Join-slot prompt**: "Full (32 of 32)" when the band is full, otherwise "Press to Join". Spare seats show the add tab instead.
10. **Activity**:
    - A button press on a seated player's controller pulses its card.
    - Holding any button keeps the card lit, and releasing the last button ends the hold. Releases never pulse.
    - Axis movement counts once it moves ≥ 0.2 from the last reported value (0.25 for 2-D and 3-D controls). Noisy controls are ignored.
    - Unplugging a device clears its holds.

### B7. Localization strings

| Key | English |
|---|---|
| Menu.DifficultySelect.Band.ChooseProfile | Choose Profile |
| Menu.ProfileList.Bots | Bots |
| Menu.DifficultySelect.Band.BotsAvailable | {0} available — {0} = number of choosable bots |
| Menu.DifficultySelect.Band.IgnoreDevice | Ignore This Device |
| Menu.DifficultySelect.Band.DeviceIgnored | Device ignored. You can see and restore ignored devices in Settings |
| Menu.DifficultySelect.Band.DropOut | Drop Out |
| Menu.Common.Cancel | Cancel |
| Menu.DifficultySelect.Band.Ready / .Unready | Ready / Unready |
| Menu.DifficultySelect.Band.SitOut | Sit Out |
| Menu.DifficultySelect.Band.SittingOutHeader | {0} · Sitting Out — profile name |
| Menu.DifficultySelect.Instrument | Instrument |
| Menu.DifficultySelect.Difficulty | Difficulty |
| Menu.DifficultySelect.Adjustments | Adjustments |
| Menu.DifficultySelect.Modifiers | Modifiers |
| Menu.DifficultySelect.Accessibility | Accessibility |
| Menu.DifficultySelect.NoRangeShifts | No Range Shifts |
| Menu.DifficultySelect.DedicatedOpenLane | Open Note Lane |
| Menu.DifficultySelect.Done | Done |
| Menu.DifficultySelect.Band.SittingOut | Skipping This Song |
| Menu.DifficultySelect.Band.Microphones | Microphones |
| Menu.DifficultySelect.Band.NoMicrophones | No microphones |
| Menu.DifficultySelect.Band.MicrophoneCount | {0} connected — {0} = held mics |
| Menu.DifficultySelect.Band.ConfirmRemoveMicrophone | Remove {0}? — {0} = mic name |
| Menu.DifficultySelect.Band.TapMicrophone | Tap the top of your mic to add it |
| Menu.DifficultySelect.Band.NoMicrophonesConnected | No microphones connected |
| Menu.DifficultySelect.Band.OtherPlayerAddingMicrophones | Another player is adding mics |
| Menu.DifficultySelect.PartyMicLimit | Vocals supports up to seven microphones per profile. |
| Menu.DifficultySelect.WarningMissingBoundMicrophones | {0} of {1} bound microphones are available. Missing: {2}. Reconnect them or remove their bindings in profile setup. — held, total, comma list of missing names |
| Menu.DifficultySelect.Band.NoVocalsPart | No vocals part |
| Menu.DifficultySelect.Band.NoMicrophone | No microphone assigned |
| Menu.DifficultySelect.Band.NoController | No controller assigned |
| Menu.DifficultySelect.Band.NoBindingsForMode | No bindings for {0} — mode name |
| Menu.DifficultySelect.Band.NoModeParts | No {0} parts — mode name |
| Menu.DifficultySelect.ChartUnavailable | Selected vocal chart unavailable |
| Menu.DifficultySelect.ChartFallback | (fallback) |
| Menu.DifficultySelect.ChartFollowing | (following {0}) — leader's profile name |
| Menu.DifficultySelect.Band.Settings | Settings |
| Menu.DifficultySelect.Band.Highway | Highway |
| Menu.DifficultySelect.Band.NoteSpeedSummary | {0} speed — formatted note speed |
| Menu.DifficultySelect.Band.HighwaySummary | {0}, {1} — speed summary, note theme name |
| Menu.DifficultySelect.Band.Position | Position |
| Menu.DifficultySelect.Band.MoveLeft / .MoveRight | Move Left / Move Right |
| Menu.DifficultySelect.LeftyFlip | Lefty Flip |
| Menu.ProfileList.Tooltip.Profiles.Settings.{InputMode, NoteSpeed, HighwayLength, BorderColor, MenuControl, EnginePreset, NoteTheme, HighwayPreset}.Title | Input Mode, Note Speed, Track Length, Color, Menu Control, Engine Preset, Note Theme, Highway Preset |
| Menu.ProfileList.BorderColors.{Blue…Mint} | Blue, Orange, Magenta, Lime, Violet, Yellow, Red, Mint |
| Menu.DifficultySelect.Band.JoinPrompt | Press to Join |
| Menu.DifficultySelect.Band.Full | Full ({0} of {0}) — max players |
| Menu.Common.Up/Down/Confirm/Back/Left/Right | Up, Down, Confirm, Back, Left, Right (song-mode help bar) |

Hard-coded: the stepper arrows "<" and ">". Instrument, difficulty, mode, modifier, chart and open-lane names come from their localized enum names. The tiered instrument and vocal-chart labels come from the shared instrument-label helper.

### B8. Numeric constants

| Constant | Value |
|---|---|
| Minimum seats | 4 |
| Max players | 32 |
| Max mics per profile | 7 |
| Strip height | 54 |
| Row / two-line / wrapped extra / adjustments extra line | 52 / 72 / 20 / 34 |
| Max card width / add-tab width / seat spacing | 460 / 72 / 8 |
| Slide distance / slide time | 900 / 0.3 s |
| Settle tolerance | 0.5 |
| Open-card sorting order | 107 |
| Border brightness focused / unfocused | 0.75 / 0.5 |
| Punch scale / out / back / hold / fade | 1.05 / 0.08 s / 0.14 s / 0.1 s / 0.08 s |
| Mic glow level / full-scale level / max punch share | 0.25 / 0.9 / 0.5 |
| Name tint | 0.6 |
| Note speed min / max / step | 0 / 100 / 0.5 |
| Track length step-min / max / step | 0.1 / 10 / 0.1 |
| Stepper rounding | 3 decimals; number format "0.0###" |
| Mic: silent / meter range / fall / loud above noise / noise rise / peak fall | −160 dB / 40 dB / 1.5 per s / 15 dB / 3 dB/s / 60 dB/s |
| Double tap window | 0.1–1 s |
| Bleed below loudest / same-mic range / sibling confirm | 15 dB / 15 dB / 0.05 s |
| Activity axis / vector thresholds | 0.2 / 0.25 |

### B9. Visual assets

- **Prefabs** (`Assets/Prefabs/Menu/Overshell/`):
  - `Overshell.prefab`: the strip, footer background, join slot template;
  - `OvershellColumn.prefab`: the card;
  - row templates `OvershellItem`, `OvershellItemGreen` (Ready), `OvershellItemSmallRed` (small buttons), `OvershellProfileItem`, `OvershellInstrumentItem`, `OvershellStepperItem` (click relay), `OvershellMeterItem` (level fill), `OvershellModifierItem` (toggle).
- **Card**: generic-profile and bot sprites (serialized on the card).
- **Mode icons**: loaded from the addressable `InstrumentIcons[<mode resource name>]` and cached per mode.
- **Instrument ring template**: supplied by the Select Difficulty screen.

Pixel-exact recreation needs these assets. Fonts, sprites, paddings and hierarchy live in the prefabs.

### B10. Invariants and acceptance scenarios

**Invariants**

1. A seat holds at most one card, and a card sits in exactly one seat.
2. Focus is null only when no seat has a card.
3. Seat count is ≥ 4. Spare seats exist only beyond 4, and always at the end after settling.
4. Only a playing card is collapsed or ready. A joining card is never collapsed.
5. Seat order in the game's roster equals seat order after every seating change while open.
6. Every player the Overshell creates or disposes is ignored by its own add/remove listeners.
7. Every card change redraws only that card. Band-wide changes refresh only the cards that care:
   - mics: vocalists or cards on Microphones;
   - listeners: cards on Microphones;
   - vocals: vocalists or cards on the instrument picker;
   - profiles: joining cards;
   - seats: cards on Position.
8. Nothing is handled or joined while the song is starting.
9. Every subscription the strip makes on open is removed on close or destroy.
10. Microphone and activity metering run only while the strip is showing cards.

**Scenarios**

1. Song mode, one player with an auto-selected instrument → the card opens on Main with Ready selected → Ready → the song starts.
2. Song mode, two players, one Ready and one Undecided → no start. The second readies → start.
3. A career bot plus a person → the bot is locked sitting out. Confirm is enabled because of the person. The bot alone → Confirm is disabled.
4. A card on the instrument picker opened over Main with nothing playable → Stuck. Confirm is disabled if it is the only card.
5. Device join → profile picker shows the device label and Ignore. Ignore → toast, card gone, device ignored.
6. Click-join on an empty seat with no controller → profile picker without a device label. Pick a person profile → forced to Vocals and playing (song mode).
7. Swap: A picks B's (person) profile → profiles trade and both restart. Steal from a bot → the bot's card leaves.
8. Seats restore across close and reopen for the same players.
9. Fifth player → a fifth seat plus a spare add tab. Moving into the spare seat is refused.
10. Menu-strip mode: Start expands and Back collapses. A restricted player's Confirm expands a collapsed card.
11. Menu-strip mode: an expanded controller card swallows Confirm/Back. A collapsed one does not.
12. Hide while a card is joining → the joining card is removed and others collapse. Unhide → cards stay collapsed.
13. Microphones: the first pick asks "Remove X?", hovering elsewhere cancels, a second pick removes.
14. Tap a free mic while listening → claimed. Double-tap another's mic → taken unless the holder is ready.
15. A vocal follower's instrument row shows "(following NAME)". Its picker offers only the leader's chart.
16. Difficulty pick → back on Main with Ready selected.
17. Move Left at the leftmost card → refused. A move selects the same-direction button while it can still move.
18. Song start, then the strip closes during the slide → input is unblocked and the start is cancelled.
19. An external player added or removed while open → a card appears or leaves, and its seat memory is forgotten on removal.
20. Keyboard Left/Right in song mode steps a selected stepper on the focused card and never moves focus.

**Unverified gaps**

- The prefab's strip canvas authored sorting order (the prefab has canvases at 102 and 107). Which one the open-card raise affects at runtime depends on scene overrides, which were not mined.
- The ring-row height formula and the shared item component's text fitting live in the shared Select Difficulty item code (unchanged, not re-mined).
- Exact prefab paddings and colors behind the "authored" values in B4.
- Runtime-only feel of tap detection with real hardware.

---

## Part C — Draft Architecture

Stage 1 note: this draft was written by the same session that mapped behavior, not by a fresh session. It is derived from Parts A/B and checked against them, and the existing internal structure was not used as a template. The audits below are the guard against carry-over.

### C1. Boundaries and responsibilities

Outside the feature (named functionally):
- **Hosts**: the Select Difficulty screen (song mode), the menu manager (menu-strip mode), and bottom-inset surfaces (B1).
- **Game systems**: the player/profile roster, devices and ignored devices, microphones and bindings, border colors, settings, the menu navigator and help bar, toasts, and dialogs (B2).

Inside, by role:
- **Host / lifecycle**: one strip host. It builds everything, runs the per-frame work, and opens, closes, hides and unhides (A1, B1).
- **Strip input**: installs song-mode navigation or the menu-strip interceptor, maps menu actions to strip keys, and toggles the Confirm action (A10).
- **Band session**: mode, the song being set up, card lifecycle (open, join, pick profile, drop out, external add/remove), band-wide rules (blockers, classification, leaders, the start rule), and band change fan-out (A2–A7, B6).
- **Seating**: seats, focus, spare seats, moves, and remembered seats (A1, B6.1).
- **Card**: one player's phase, readiness and screen stack, the pending mic removal question, its options, and every card action. It publishes how its screen should be redrawn (A5, A8, A9).
- **Option rules**: pickable/playable instruments, auto-selection, option collection, vocal chart playability (B6.2–B6.5).
- **Screen rows**: builds a card's current screen as immutable rows, with no writes (B5).
- **Live signals**: microphone metering and tap claims (A8, B6.7); controller activity (B6.10); the join queue (A2).
- **Presenters**: strip view (seats, card views, join slots, slides, sorting); card view (rows, selection, stepper editing, scrolling, motion, activity feedback, key presses); row views and pools; join slot; level fill; click relay; bottom inset (B4, B5).
- **Game access**: one object for reading and changing the game systems listed above.

### C2. Wiring and ownership edges

**Refinement table (Stage 2)**

| Item | Disposition | Constraint |
|---|---|---|
| Strip host, strip view, card view, join slot, level fill, click relay, bottom inset as MonoBehaviours | refined (kept as serialized components, names kept) | Prefab and scene GUID bindings on `OvershellStrip`, `StripView`, `CardView`, `JoinSlotView`, `LevelFill`, `PointerClickRelay`, `OvershellInset` |
| Strip host public surface (open song, open menu strip, close, hide, unhide, visibility, strip height, canvas scale, strip height constant) | keeps | Existing callers: menu manager, Select Difficulty screen, bottom inset, music library |
| Seat memory as process memory | refined (existing static store kept) | The strip view is rebuilt per menu scene; memory must outlive it (B2). Not a new static |
| Song-mode input as a navigation scheme; menu-strip input as an interceptor | refined | The menu navigator's scheme and interceptor contracts (A10) |
| Song start input blocker | keeps | The navigator's push-input-blocker contract |
| Band, seating, card, rules, screen rows, metering, activity, join queue as plain C# | keeps | Edit-mode tests construct the band from `(game access, rules)` via reflection; the test file is updated in step |
| Game access constructed parameterless | refined | Every game provider behind it is a static service |

**State-ownership table**

| State | Sole owner |
|---|---|
| Strip mode (closed / song / starting / menu / hidden), current song choice, song instruments | Band |
| Ring template available | Band (set on open) |
| Seats, focus | Seating |
| Remembered seats | Seat memory (static, existing) |
| Card phase + readiness, join device, locked flag | Card |
| Screen stack with opener rows | Card |
| Pending mic removal question | Card (stale questions are derived away on read) |
| Card options (difficulties, modifiers, excusable) | Card |
| Row selection, stepper editing, scroll | Card view |
| Card motion tweens, lit and punch state | Card view |
| Card views by card, join slots, dismissing views, song slide | Strip view |
| Song-mode scheme, menu interceptor | Strip input |
| Pending song keys, start callbacks, song-start input blocker | Strip host |
| Queued join devices | Join queue |
| Metered mic levels, ambient flag | Mic metering |
| Held buttons, last axis values, listening flag | Device activity |
| Own-player-change suppression count, mode icon cache | Game access |

**Assembly / lifetime sequence** (strip host `Awake`):
1. `game = new Game()`
2. `rules = new OptionRules(game)`
3. `band = new Band(game, rules)` (which makes its `Seating`)
4. `metering = new MicMetering(band, game)`
5. `activity = new DeviceActivity(band)`
6. `rows = new ScreenRows(game, band)`
7. `joins = new JoinQueue(game, band)`
8. `input = new StripInput()`
9. `stripView.Bind(band, game, metering, activity, rows, footer)`
10. Subscriptions: strip view join clicks and slide-out end; metering mic-taken → band; metering listeners-changed → band; band cards-changed → host.

Per frame (`Update`):
1. route queued song keys;
2. drain joins;
3. tick metering while open.

`OnDestroy` reverses everything:
1. release the help-bar lift;
2. unsubscribe the game listeners;
3. cancel the song start;
4. remove input;
5. unsubscribe metering, band and view events;
6. dispose cards;
7. stop metering;
8. stop activity.

Open subscribes the game listeners (unclaimed devices, player added/removed, microphones changed). Close unsubscribes them.

**Edges**

- Strip host:
  - calls `StripInput` to install and remove input and to toggle Confirm;
  - calls `Band` to open, close, hide, unhide, start the song, finalize, check the start rule, and find the card for a key;
  - calls `StripView` to show and hide, slide out, and deliver key presses (`Press(card, key)`);
  - drains `JoinQueue` and ticks `MicMetering` (A10, A6).
- Strip view:
  - subscribes to `Band` card added, card removed, seating changed and cards changed, and to `Seating.FocusChanged`;
  - creates one `CardView` per card;
  - owns the `RowPools` and join slots, and forwards join clicks;
  - subscribes to `DeviceActivity` press/hold events and the border-color change (B4).
- Card view:
  - subscribes to `Card.Changed(card, update)`;
  - reads `ScreenRows.For(card)`;
  - calls `Card` intents (`Pick`, `Back`, `ToggleExpanded`, `Expand`, `ClickCard`, `HoverRow`);
  - reads `MicMetering` levels per frame (A5, A8, B5).
- Card calls `Band` for band-wide operations (toggle ready, pick instrument, pick profile, change mode, move seat, drop out, ignore device, mic removal, profile edits) (A3–A9).
- Band:
  - owns `Seating`;
  - calls `Game` for the roster, devices, saves and text;
  - publishes card added, card removed, seating changed, cards changed and focus changed;
  - refreshes cards for band-wide changes (B10.7).
- Mic metering reads `Band` cards and `Game` mics. It publishes mic taken (→ the band saves and refreshes) and listeners changed (→ the band refreshes Microphones cards) (A8).
- Device activity reads `Band` cards and publishes button pressed, held and cleared (B6.10).
- Join queue reads `Game` ignored/taken devices and calls `Band.JoinDevice` when `Band.CanAcceptJoins` (A2).

**Open choices**

1. *Where controller keys land first.* The rules split key handling between selection-local work (move, step, confirm-selected) and card-state work (Back, Start, expand). **Decided**: keys go to the card view, which handles selection locally and calls card intents. This avoids a card → view → card round trip on Confirm (A5, B5 selection restore lives with the view).
2. *Whether band-wide rules get their own type.* They read band state (song, mode, seat order) with no state of their own. Splitting them would need either a back-reference or a re-passed read. **Decided**: they stay on `Band`; seating, the state cluster, splits out.
3. *Pooling type.* **Decided**: rows are not reused. Every redraw creates fresh rows from their templates and destroys the old ones, as the original strip did. Reused rows carried over height, font size, selection and accent handlers from their previous occupant.

### C3. Proposed core types

#### Host / lifecycle (§A1, §B1)

```csharp
public sealed class OvershellStrip : MonoBehaviour
{
    public const float JOIN_STRIP_HEIGHT = 54f;
    public bool IsEverywhere { get; }
    public bool IsStripVisible { get; }
    public float StripHeightPixels { get; }
    public static float CanvasScaleFactor(Canvas canvas);
    public void OpenSong(SongChoice songs, DifficultyRing ringTemplate, Action startSong, Action exitMenu);
    public void OpenMenuStrip();
    public void Hide();
    public void Unhide();
    public void CloseStrip();
}
```

#### Strip input (§A10)

```csharp
public sealed class StripInput
{
    public void InstallSongNavigation(Action<StripKey> onKey);
    public void InstallMenuInterceptor(Func<StripKey, bool> onKey);
    public void SetConfirmEnabled(bool enabled);
    public IDisposable BlockInput();
    public void Remove();
}
```

#### Band session (§A2–§A7, §B6)

```csharp
public sealed class Band
{
    public Band(Game game, OptionRules rules);
    public Game Game { get; }
    public OptionRules Rules { get; }
    public Seating Seating { get; }
    public SongChoice Songs { get; }
    public IReadOnlyList<Instrument> SongInstruments { get; }
    public bool RingTemplateAvailable { get; }
    public bool IsOpen { get; }
    public bool IsEverywhere { get; }
    public bool IsHidden { get; }
    public bool IsShowingCards { get; }
    public bool IsSongStarting { get; }
    public bool IsFull { get; }
    public bool CanClickCards { get; }
    public bool CanAcceptJoins { get; }
    public bool CanStart { get; }
    public bool ConfirmEnabled { get; }
    public Card TapOwner { get; }
    public event Action<SeatChange, bool> SeatingChanged;
    public event Action CardsChanged;
    public event Action<Card> CardAdded;
    public event Action<Card> CardRemoved;
    public void Open(SongChoice songs, bool ringTemplateAvailable);
    public void Close();
    public bool Hide();
    public bool Unhide();
    public void BeginSongStart();
    public void CancelSongStart();
    public void FinalizeSongStart();
    public Card CardFor(YargPlayer player);
    public Card AddPlayerCard(YargPlayer player, InputDevice joinDevice);
    public void AddExternalPlayer(YargPlayer player);
    public void RemoveExternalPlayer(YargPlayer player);
    public bool JoinDevice(InputDevice device);
    public bool ClickJoinSeat(int seatIndex);
    public ProfilePickResult PickProfile(Card picker, YargProfile target);
    public bool ToggleReady(Card card);
    public bool PickInstrument(Card card, Instrument instrument, PartyVocalsChartPreference? chart);
    public void ChangeInputMode(Card card, GameMode mode);
    public void SetDifficulty(Card card, Difficulty difficulty);
    public void EditProfile(Card card, Action<YargProfile> edit);
    public bool MoveSeat(Card card, int direction);
    public void FinishMicSetup(Card card);
    public void RemoveMicrophone(Card card, MicDevice mic);
    public void DropOut(Card card);
    public void IgnoreDevice(Card card);
    public void SaveTakenMicrophone();
    public void RefreshMicrophoneListeners();
    public void RefreshMicrophones();
    public void PublishCardsChanged();
    public Card LeaderFor(Card card);
    public VocalChartInfo VocalChartFor(Card card);
    public ReadyBlocker? BlockerFor(Card card);
    public CardClassification ClassificationOf(Card card);
    public bool IsSittingOut(Card card);
    public bool IsInstrumentLocked(Card card);
    public bool AnyControllerCardOpen();
    public IReadOnlyList<YargProfile> ChoosableProfiles(Card chooser);
    public void DisposeAllCards();
}
```

#### Seating (§A1, §B6.1)

```csharp
public sealed class Seating
{
    public const int MIN_SEATS = 4;
    public IReadOnlyList<Seat> Seats { get; }
    public IReadOnlyList<Card> CardsInSeatOrder { get; }
    public int OccupiedCount { get; }
    public Card FocusedCard { get; }
    public event Action FocusChanged;
    public void SeatAll(IReadOnlyList<Card> cards);
    public void SeatNew(Card card);
    public bool SeatAt(int seatIndex, Card card);
    public bool Remove(Card card);
    public bool Move(Card card, int direction);
    public bool CanMove(Card card, int direction);
    public bool IsEmptySeat(int seatIndex);
    public bool IsSpareSeat(int seatIndex);
    public void Settle(bool anyoneJoining);
    public bool Focus(Card card);
    public Card NearestCard(int startIndex, int step);
    public void Clear();
}
```

#### Card (§A3–§A9)

```csharp
public sealed class Card
{
    public Card(Band band, YargPlayer player, InputDevice joinDevice);
    public Band Band { get; }
    public YargPlayer Player { get; }
    public InputDevice JoinDevice { get; }
    public CardPhase Phase { get; }
    public CardReadiness Readiness { get; }
    public CardOptions Options { get; }
    public ScreenId HomeScreen { get; }
    public ScreenId Screen { get; }
    public RowKey? OpenerRow { get; }
    public MicDevice PendingMicRemoval { get; }
    public bool IsAtHome { get; }
    public bool IsJoining { get; }
    public bool HasChosenInstrument { get; }
    public bool IsReady { get; }
    public bool IsCollapsed { get; }
    public bool IsExpanded { get; }
    public bool IsOnMicrophonesScreen { get; }
    public bool IsControllerlessClickJoin { get; }
    public bool UsesMicrophones { get; }
    public bool IsAtTopLevel { get; }
    public event Action<Card, CardUpdate> Changed;
    public void Start(CardStart start);
    public void AttachToProfile(YargPlayer player, InputDevice joinDevice);
    public void ReplaceOptions(CardOptions options);
    public bool TryToggleReady(bool canReady);
    public void ClearReady();
    public void Pick(RowPick pick, int stepDirection, bool toggleOn);
    public void Back();
    public void ToggleExpanded();
    public bool Expand();
    public void Collapse();
    public void ClickCard(bool onHeader);
    public void HoverRow(RowKey? row, bool fromMouse);
    public void ShowScreen(ScreenId screen, RowKey? openerRow);
    public void PopScreen();
    public void ResetScreen();
    public void Refresh();
}
```

#### Option rules (§B6.2–§B6.5)

```csharp
public sealed class OptionRules
{
    public OptionRules(Game game);
    public IReadOnlyList<Instrument> SongInstruments(SongChoice songs);
    public CardOptions Collect(Card card);
    public bool IsPickable(Card card, Instrument instrument, bool playableOnly);
    public bool HasPickableInstrument(Card card);
    public bool HasPlayableInstrument(Card card);
    public IReadOnlyList<Instrument> PickerOptions(Card card);
    public Instrument? AutoSelectedInstrument(Card card);
    public bool CanGetMicrophone(Card card);
    public bool CanPlayChartEverySong(PartyVocalsChartPreference preference, SongChoice songs);
}
```

#### Screen rows (§B5)

```csharp
public sealed class ScreenRows
{
    public ScreenRows(Game game, Band band);
    public ShownScreen For(Card card);
}
```

#### Live signals (§A8, §B6.7, §B6.10, §A2)

```csharp
public sealed class MicMetering
{
    public MicMetering(Band band, Game game);
    public event Action MicTaken;
    public event Action ListeningChanged;
    public float LevelOf(MicDevice mic);
    public float LevelOfPlayer(YargPlayer player);
    public void SetStripShowingCards(bool showing);
    public void SyncListening();
    public void UpdateMetering(float deltaSeconds);
    public void StopAll();
}

public sealed class DeviceActivity
{
    public DeviceActivity(Band band);
    public event Action<Card> ButtonPressed;
    public event Action<Card> ButtonHeld;
    public event Action<Card> HeldCleared;
    public void SetListening(bool listening);
}

public sealed class JoinQueue
{
    public JoinQueue(Game game, Band band);
    public void EnqueueDevice(InputDevice device);
    public void Drain();
    public void Clear();
}
```

#### Presenters (§B4, §B5)

```csharp
public sealed class StripView : MonoBehaviour
{
    public event Action SlideOutFinished;
    public event Action<int> JoinClicked;
    public void Bind(Band band, Game game, MicMetering metering, DeviceActivity activity, ScreenRows rows, RectTransform footer);
    public void Show(DifficultyRing ringTemplate);
    public void SetVisible(bool visible);
    public void SetFooterVisible(bool visible);
    public bool Press(Card card, StripKey key);
    public void BeginSongSlideOut();
    public void CancelSongSlideOut();
    public void ShutdownViews();
}

public sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
{
    public Card Card { get; }
    public bool IsCollapsing { get; }
    public void BindCard(Card card, MicMetering metering, RowPools pools, ScreenRows rows, DifficultyRing ringTemplate);
    public void DisposeView();
    public bool Press(StripKey key);
    public void Fit();
    public void SetFocused(bool focused, bool keyboardSuppressesFocus);
    public void SetControlHeld(bool isHeld);
    public void Punch();
    public void RiseFromBelowScreen();
    public void AnimateFromTopEdge(float topEdge);
    public Tween SlideOut();
    public void DismissAndDestroy(Action onComplete);
}
```

#### Game access (§B2)

```csharp
public sealed class Game
{
    public IReadOnlyList<YargProfile> Profiles { get; }
    public IReadOnlyList<YargPlayer> Players { get; }
    public IReadOnlyList<InputDeviceInfo> ConnectedMicrophones { get; }
    public bool DialogShowing { get; }
    public bool KeyboardPlayerConnected { get; }
    public bool SuppressingOwnPlayerChanges { get; }
    public YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices);
    public void DisposePlayer(YargPlayer player);
    public void SaveProfiles();
    public void SaveMicBindings();
    public string Text(string key, params object[] args);
}
```

(`Game` keeps the rest of its read/write surface: devices, mics, presets, labels, selection-rule wrappers and help bar. Each member wraps exactly one game operation, cited in the refactor doc's feasibility table.)

### C4. Leaf contracts and lifecycle

**Leaves**

| Leaf | Fields | Source |
|---|---|---|
| `CardUpdate` (readonly struct) | `NewScreen` (bool), `SelectRow` (RowKey?), `Motion` (CardMotion) | B5 restore rule, B4 motion |
| `CardMotion` (enum) | `None`, `FromTopEdge`, `SlideDownThenShow` | B4 |
| `CardStart` (readonly struct, one factory per start) | `Phase`, `Readiness`, `Options` (nullable). Factories: `Collapsed()`, `Locked()`, `Playing(options)`, `PickingInstrument()` | A4 |
| `RowPick` (immutable class, one factory per pick) | `Kind` (RowPickKind), plus exactly the payload its factory sets: `Profile`, `Instrument`, `Chart`, `Difficulty`, `Modifier`, `Setting`, `OpenLane`, `Direction`, `Mode`, `Preset` (+ preset screen), `Stepper`, `Mic`, `Screen` | A5, A8, A9 |
| `RowPickKind` (enum, display order irrelevant) | `None`, `Profile`, `IgnoreDevice`, `DropOut`, `OpenScreen`, `Done`, `Ready`, `Instrument`, `VocalChart`, `Difficulty`, `Modifier`, `Setting`, `OpenLane`, `MoveSeat`, `Mode`, `Preset`, `Stepper`, `Mic` | A5 |
| `ShownRow` (immutable; named factory per kind) | `Key`, `Kind`, `Pick`, `Header`, `Body`, `BodyColor`, `AccentColor`, `SelectedAccentColor`, `IsEnabled`, `IsDefault`, `IsCurrent`, `WrapIfLong`, `BaseHeight`, `AllowTinyText`, `StepperText`, `ToggleOn`, `RingInstruments`, `RingSelected`, `RingSong` | B4, B5 |
| `ShownScreen` / `ShownHeader` (immutable) | screen, header (heading or profile + ready), rows, default row, is collapsed | B5 |
| `RowKey` | `Id` (RowId), `Item` (object, value or reference equality) | B5 restore |
| `ReadyBlocker` | `Text`, `Place` (TopLabel, InstrumentRow, MicrophonesRow) | A5 |
| `VocalChartInfo` | `Leader`, `IsLeader`, `EffectiveChart`, `IsFallback`, `FollowingName` | A7 |
| `CardClassification` | Ready, SittingOut, LockedSittingOut, Stuck, Undecided | A6 |
| `SeatChange` | Opened, Joined, Added, Left, Moved, ProfileChanged | B4 motion timing |
| `StripKey` / `KeyAction` | kind (Up, Down, Left, Right, Confirm, Back, Start), player, held repeat | A10 |

**Card lifecycle**

| From | Event | To | Side effects |
|---|---|---|---|
| (new) | device join / click join | Joining | none |
| (new) | open / external add | Start(A4) | none |
| Joining | profile pick ok | Start(A4) / forced vocals Playing Open | claim, settle, save |
| Playing Open | Ready ok | Playing Ready | publish cards changed; motion slide-down |
| Playing Ready | Ready / Back / header click | Playing Open | publish; motion from top |
| Playing Open | Back on Main (menu strip) | Playing Collapsed | publish; slide-down then a new screen |
| Playing Collapsed | Confirm / Start / header click | Playing Open | motion from top |
| any expanded (menu) | Hide | Playing Collapsed (joining cards removed) | screen reset |
| any | drop out / ignore | removed | dispose player, settle |
| Playing Ready (vocalist) | mic lost or leader blocked | Playing Open | refresh |

**Strip lifecycle**: Closed →open→ Song or Menu strip; Song →start→ Song starting →slide end→ finalize (stays until the host closes); Song starting →close→ Closed (cancelled); Menu strip ↔ Menu strip hidden.

**Ordering and re-entrancy rules**

- **Mutate → save → publish.** A band operation finishes all card and seat changes, then saves, then publishes `CardsChanged` once.
- Card redraws (`Changed`) may fire mid-operation; handlers only redraw their own card.
- `CardsChanged` handlers may start the song. Starting only changes the mode and starts a tween, so it never re-enters the band.
- Song keys are queued and handled in `Update`, never inside the navigator callback (A10).
- The pending mic removal question is a stored choice, but the read property returns it only while that mic is still held or missing. Builders never clear it.

### C5. Sequence flows

**Completions**: `StripView.Press` and `CardView.Press` added (from Open choice 1). `CardUpdate.SelectRow` covers the move-seat re-selection and the difficulty "back to Ready".

1. **Open (song)**:
   1. The host closes, installs song navigation and shows the view.
   2. `Band.Open(songs, ringAvailable)` creates cards, then `Seating.SeatAll`.
   3. Each card is started (A4), then `CardAdded` fires and the strip view creates its card view, which draws immediately.
   4. `SeatingChanged(Opened)` → the view lays out seats and join slots, then `CardsChanged`.
   5. The host subscribes the game listeners and starts activity feedback.
2. **Device join**:
   1. Unclaimed device → `JoinQueue.EnqueueDevice`.
   2. `Update` → `JoinQueue.Drain` → `Band.JoinDevice`: profile choice (B6) → `Game.CreatePlayer` (suppressed) → attach device → `AddPlayerCard` → `Seating.SeatNew` → `CardAdded` → `SeatingChanged(Joined)` → `CardsChanged`.
3. **Profile pick** (hop table):

| Hop | Consumes | Produces | Consumed by |
|---|---|---|---|
| `CardView` Confirm on a profile row → `Card.Pick(Profile)` | row pick | target profile | `Band.PickProfile` |
| `Band` outcome | picker, target, seats | Free / Swap / HolderLeaves / Same / Failed | branch below; `hadRemoval` for seating |
| Failed exit | — | joining cards refreshed | return Failed → card does nothing |
| Swap | picker and holder players | disposes both, recreates, `holder.AttachToProfile` | holder back on the profile picker via `ResetScreen` |
| HolderLeaves | holder | `Seating.Remove(holder)` → `CardRemoved` | strip view dismisses the view |
| Restart picker | picker | `Card.Start` or forced vocals | `SeatingChanged(ProfileChanged)` |
| Save | — | profiles saved, `CardsChanged` | host start check |
| Back in card | result ≠ Failed | `Changed(new screen, from top)` | card view redraws |

   Order pin: dispose the holder, then the picker, then recreate the picker, then the holder. Recreating before disposing would leave a profile looking taken and fail the create.
4. **Confirm on a row**: host → `StripView.Press(card, Confirm)` → `CardView.Press`:
   - collapsed → `Card.Expand()`;
   - stepper → toggle editing locally;
   - otherwise → pick the selected row → `Card.Pick(row.Pick, 0, false)` → the band operation → `Card.Changed` → the card view redraws.
5. **Ready / start**: `Card.Pick(Ready)` → `Band.ToggleReady` → `Card.TryToggleReady` → `CardsChanged` → host `CheckSongStart` → `Band.CanStart` → `StripInput.BlockInput` + `StripView.BeginSongSlideOut` → `SlideOutFinished` → `Band.FinalizeSongStart` → start action.
6. **Mic tap claim**: `Update` → `MicMetering.UpdateMetering` → claim (B6.7) → `MicTaken` → `Band.SaveTakenMicrophone` (save bindings, un-ready lost mics, refresh mic cards, `CardsChanged`).
7. **Hide / close**:
   - `Band.Hide` collapses expanded cards, removes joining ones (`SeatingChanged(Left)`), and resets collapsed screens.
   - `Close` disposes joining players, clears seating, `StripView.ShutdownViews` destroys everything immediately, then input is removed.

### C6. Presenter internals

**Completions**: `CardView.Press` and the selection restore move to the view. `CardDisplay` is deleted.

- **Card view anatomy**: root → card (border, background, header gradient → header content with icon/avatar and name) → scroll rect (viewport mask, rows).
- **Row kind → template**:
  - Button/TwoLine → item;
  - Ready → green item;
  - Small → small red item;
  - Profile → profile item (avatar fitted per B4);
  - Instrument → instrument item with rings;
  - Stepper → stepper item (click left/right half to step);
  - Meter → meter item (level fill from `MicMetering.LevelOf` each frame);
  - Toggle → modifier item (centred when all toggles fit);
  - Label → item as title at small size.
  
  Disabled rows are not navigable. Current rows are tinted #00D3FF and become the default.
- **Row creation**: the strip view owns `RowPools`, which creates each row from its template and destroys it on return. The card view borrows on every redraw and returns everything before the next one. Nothing is reused, so no row state carries over.
- **Redraw on `Changed(update)`**:
  1. If `Motion == FromTopEdge`, read the top edge.
  2. If `Motion == SlideDownThenShow`, play the collapse slide and redraw when it ends. A redraw that arrives meanwhile cancels the slide and redraws at once.
  3. Rebuild the rows.
  4. Restore selection per B5 (kept only when `!NewScreen`). Restore stepper editing only when `!NewScreen`.
  5. Fit, then animate from the top edge.
- **Key presses** (`Press`):
  - While a stepper is being edited, Confirm, Back and Start only end the editing. This is checked once, before the keys below.
  - Up/Down: step while editing, else move the selection.
  - Left/Right: step the selected stepper, otherwise not handled.
  - Confirm: see C5 flow 4.
  - Back: `Card.Back()`.
  - Start: `Card.ToggleExpanded()`.
- **Mouse**: hover selects and calls `Card.HoverRow`. A click calls `Card.ClickCard(onHeader)`. The wheel scrolls the rows.
- **Motion and feedback**: the card view owns rise, fall, collapse, slide-out and dismiss (B4), plus lit/punch from `DeviceActivity` (via the strip view) and its own per-frame mic level. The strip view owns seat shifts, join-slot rises and the song slide.
