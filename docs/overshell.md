# Overshell — Recreation Spec

This document describes one feature, the **Overshell** (the band strip of player cards shown at the bottom of menus and on the song-setup screen), completely enough that a fresh developer can rebuild it exactly in behavior and appearance without seeing the code.

- **Parts A and B describe behavior and appearance only** — what the user sees, what every input does, every rule, number, string, and color. They never describe code organization, class structure, or how the existing code is laid out.
- **Part C is a clean-room architecture draft** derived only from the finished Parts A and B (boundaries and responsibilities first, then wiring/ownership, proposed types/signatures, leaf contracts and lifecycle, sequence flows, presenter internals), then refined only against hard external integration constraints so it assembles in the real host framework. It is a recreation design, not a description of the existing code; existing internal class/file/member names must never be copied into it.
- **Units:** distances, sizes, and font sizes are in Unity canvas/UI units (the units the prefabs are authored in) unless a row says screen pixels, seconds, or decibels (dB). Colors are hex (`#RRGGBB`, alpha appended when it is not opaque).

The Overshell has **two modes** that share the same cards:

1. **Menu-strip mode** (called *everywhere mode* in the rules below): a strip of collapsed player cards along the bottom of most main menus. A resistive player can open their own card from any menu; the strip stays alive between menus.
2. **Song mode**: the dedicated song-setup screen after a song is picked. Cards decide instrument, difficulty, adjustments, microphones, and readiness; when every card has decided and at least one is ready, the song starts.

---

## Part A — Behavior Rules

### A1. When it appears

- In menu-strip mode the strip appears whenever the top-most open menu screen is one that hosts it (see §B1 for the list). It stays on screen while moving between hosting menus. On a non-hosting menu, and while the global Settings or Filters panels are open, the strip is hidden (it is not closed; see A5).
- In song mode the strip replaces the song-setup screen content as soon as that screen opens, and stays until the song starts or the player backs out to the previous menu.
- Each seated player gets exactly one card. A seat is either occupied by a card or empty; empty seats show a join slot ("Press to Join", or an add tab for the spare seat). The row always shows at least 4 seats, and exactly one spare empty seat at the end unless someone is mid-join or the band is full (see §B6 seating).

### A2. Main actions

**Joining (both modes).**
- Pressing a game button on an unclaimed controller joins that device: a new card appears on the profile immediately associated with the device, or on the most-recently-used untaken non-bot profile if the device has none. Joining starts on the profile-picker screen, unless the seat was filled by clicking (then the card is controllerless; see the vocals rule in §B6).
- Clicking an empty seat's join slot joins the seat with no controller: the first untaken profile (non-bots first, then most recently used) is used, and the card starts on the profile picker with no device label (it is still a joining card). Picking a profile there then applies the forced-vocals rule in song mode — see §B6.
- On the profile picker, picking a profile either takes a free profile, swaps profiles with a holder who has no controller of their own, or steals the profile from a holder with a controller, who then takes the picker's old profile (a true swap). Picking a bot or replay holder's profile makes that holder leave instead. Picking a profile held by another seated card *with a controller* is not offered at all. A joining card can also drop out, or ignore its join device (which removes the card and permanently ignores that device for joining; it can be restored in Settings).
- A joining card on the profile picker, or on the instrument screen at home (its first screen), drops out when the player presses Back.

**Playing cards (the main screen).**
- In song mode the main screen shows, top to bottom: a blocking reason instead of the ready button when the card cannot ready (see A4); otherwise an optional missing-microphone warning label, then the Ready/Unready button; then the Instrument row (if the card has any pickable instrument); then the Difficulty row; then the Adjustments row. Below those (both modes) come the Microphones row (vocals profiles only), the Settings row, and Drop Out.
- Instrument, Difficulty, Adjustments, Microphones, and Settings are links to sub-screens. Picking an instrument or difficulty in song mode returns the card to its main screen; picking a difficulty focuses the Ready row; picking a vocal chart returns to a reset main screen.
- Ready toggles readiness. Becoming ready collapses the card (in both modes the ready card folds down). Unreadying expands it again. A ready card cannot be edited: instrument/difficulty/adjustment/settings/microphone rows are disabled while ready, and opening the instrument picker while ready first clears readiness.
- In menu-strip mode there is no Ready button and no instrument/difficulty/adjustments rows; the card shows only Microphones (if vocals), Settings, and Drop Out. Settings still edits the profile (input mode, highway, engine/notes presets, border color, menu control, seat position).

**Sub-screens.** Difficulty lists the difficulties the current instrument actually charts in every song of the set; modifiers and accessibility are toggle lists that apply immediately (and save) as they are flipped; highway steppers change note speed/track length in fixed steps; preset lists (engine, note theme, highway) pick a preset and return; the Position screen moves the card one seat left/right; the Microphones screen lists held and missing microphones and listens for tapped mics (see A4).

**Starting the song (song mode only).** When every occupied card has decided (ready, sitting out, or stuck/sitting-out — see §B6) and at least one card is ready, the song starts automatically: input blocks, the whole strip slides down off screen, then the host's start action runs. There is no separate "press confirm to start" step — readiness *is* the start signal. The green Confirm prompt in the footer help bar is enabled exactly when some card can still confirm (not stuck and not locked sitting out).

### A3. Leaving, hiding, closing, reopening

- **Back at a card's top level** (home screen, and the card is expanded and not ready) collapses the card in menu-strip mode; in song mode it exits the song-setup screen to the previous menu (only if that player may control menus — see A6).
- **Back on a sub-screen** pops back to the previous screen, refocusing the row that opened it. Back on the Sitting Out screen reopens the instrument picker. Back on the Microphones screen first cancels a pending mic removal, otherwise finishes mic setup (which may auto-select an instrument) and pops.
- **Start** toggles the card: expanded cards go through the Back path; collapsed cards expand. Joining cards ignore Start.
- **Hiding** (menu-strip mode only, when a non-hosting menu opens or Settings/Filters open): pending joins are dropped, joining cards are cancelled and disposed, and every expanded non-joining card collapses. Hidden cards keep their seats and profiles.
- **Closing** (song mode ends, or the menu scene disables): all cards are discarded; joining players are disposed; seats are forgotten in the strip (but each player's last seat is remembered for the next opening, §B6). A player who leaves the game externally also loses their card and saved seat immediately.
- **Reopening** rebuilds cards from the current player list, in each player's remembered seat when free, initializing each card per §B6 (collapsed in menu-strip mode; in song mode: locked sitting out, auto-selected instrument playing, picking an instrument, or playing with the saved instrument).

### A4. The tricky interactions (read these before building)

- **Stealing a profile is usually a swap, not a theft.** If the holder has a controller, the two players trade profiles (each keeps their own live controller where possible; a controller that cannot be re-attached is remembered as a dropped session controller). If the holder is a bot or a replay, the holder simply leaves the band.
- **Readiness is blocked, not just disabled.** A card that cannot ready shows *why* in red, in one of three places (top warning label, instrument row, or microphones row), and the Ready button is replaced by that label when the blocker belongs on top. Blockers, in priority order: no pickable instrument without mic help (non-vocals); a vocals card on a song with no vocals part; a vocals card missing a microphone; a vocals card over the 7-microphone limit; a vocals card whose leader's chart cannot be played on every song. When a band change makes a *ready* vocalist blocked, that vocalist is automatically un-readied (in song mode only).
- **All singers follow the first singer's vocal chart.** The leader is the first card in seat order that has chosen vocals and is not sitting out. Followers cannot pick a different chart (only the leader's preference is listed for them), their saved preference is not overwritten, and picking vocals as a follower applies the leader's chart for the session. The instrument row shows the *effective* chart, with "(fallback)" when resolution fell back to the other chart and "(following \<leader name\>)" for followers. At song start, the leader's modifiers are copied (session-only) to every other non-sitting-out vocalist.
- **Tapping a microphone claims it — but only the first listener listens.** While any card shows its Microphones screen, that card (the first such card in seat order) is the tap owner: tapping the top of a free mic loud enough claims it for the tap owner; double-tapping someone else's held mic takes it, unless its owner is ready or the tapper is at the mic limit. Sibling channels of one physical device within 15 dB (or silent) count as the same mic and are suppressed/deferred (see §B6). Held mics are muted while listening so taps are seen on meters but not heard.
- **A controllerless click-join is forced to vocals when it picks a profile.** A card with no controller, no bot, and no assigned controller that joined by clicking a seat first shows the profile picker like any joining card; when it picks a profile, it is switched to the Vocals input mode and plays vocals in song mode, collecting its options from there — it never sees the instrument picker after picking. In menu-strip mode a pick simply initializes it collapsed like everyone else.
- **Career bots are locked out.** In a career song, a bot card cannot pick an instrument (the picker refuses to open) and starts locked sitting out; its Sitting Out row is disabled. It still occupies a seat and counts as decided, but a band of only locked bots can never start and green Confirm stays disabled.
- **"Sitting out" is a classification, not a button.** A card counts as sitting out when it is on the Sitting Out screen, stuck on the instrument screen with nothing playable, (song mode) on the main screen with nothing pickable, or locked as a career bot. There is no "skip this song" action a playing card can press; the Sitting Out screen itself is only a home screen for cards that start there.
- **Seat moving is a swap with the neighbor, not a jump.** Moving left/right swaps the card with the adjacent seat (which may be empty), the player order follows seat order, and the new seat is saved. You cannot move into a spare seat or off either end of the row.
- **Stepper editing traps Up/Down.** Confirm on a stepper row starts editing it in place (its text turns ready-cyan); while editing, Up steps the value up and Down steps it down (the vertical navigation direction is negated before stepping), Left/Right step it down/up respectively, Confirm exits editing, and Back exits editing instead of leaving the screen. Changing selection to another row also exits editing.
- **Done on the Microphones screen is not the same as Done elsewhere.** The Done row (and Back) on the Microphones screen finishes mic setup — auto-selecting an instrument if one is now pickable — before popping. Elsewhere Done simply pops one screen.

### A5. Input routing and permissions (who may drive what)

- **Song mode** plays through the menu navigation scheme (Up/Down/Left/Right/Green=Confirm/Red=Back, plus hidden Left/Right help entries). A player's key goes to their own card; a mouse/keyboard press with no player goes to the focused card. Back at a card's top level exits the song-setup screen instead of reaching the card. **Menu-strip mode** instead intercepts menu input before the menus: an expanded card consumes its driver's keys; a collapsed card owned by a player who cannot control menus expands on Green; Green/Red are blocked from driving the underlying menu while any controller card is open. Both modes share the same per-card key handling once a key reaches a card.
- **CanControlOvershell** (per profile, default on): when off, that player's controllers cannot drive their card by game input (mouse still works), and cannot open it by Green. They can still join by pressing a button on an unclaimed device.
- **CanControlMenus** (per profile, default on): when off, that player's input never drives the underlying menus and cannot exit the song-setup screen; in menu-strip mode Green opens their own card instead. Mouse/keyboard (no player) always counts as allowed.
- **Modal blocks:** while a dialog is showing, while the strip is hidden, or while the song is starting, card input, join-slot clicks, and seat clicks are all ignored. In song mode, a focused-card keyboard profile suppresses the focused-card border highlight (only in the sense that no card is highlighted when a keyboard profile is connected).

---

---

## Part B — Buildable Detail

### B1. Hosts, lifecycle, layout contracts

**Menu-strip hosts.** The strip is hosted by the menu manager: it opens menu-strip mode when the top-most open menu both supports the overshell and is active in the hierarchy, and closes when the top menu stops qualifying. Moving between two hosting menus does not reopen the strip (cards, seats, and any open card survive the move). Re-evaluation is triggered on menu push/pop, menu enable, scene disable, settings/filters open-state changes, and a deferred menu reactivation.

Hosting menus (serialized opt-in): Main Menu, Music Library, History, Store (Content), Career List, Career, Game Modes, Venue Select, Instrument Select. Explicitly non-hosting: Difficulty Select (song mode replaces it, below), Profile List. No opt-in serialized (defaults off): Credits, Profile Info.

**Hidden state.** While the global Settings or the Filters panel is open, the strip hides (see §A3) but stays open; closing those panels unhides it. Hide is also what happens on `DisableCurrentMenu` paths only insofar as the host becomes null, which *closes* rather than hides.

**Song-mode host.** Exactly one host opens song mode: the difficulty-select (song setup) screen, when it becomes enabled. It passes the song choice (current song; the full song list — more than one for a setlist/show; career flag), a difficulty-ring template for instrument rows, a start-song action (loads gameplay with the typed song-speed percent clamped to 10–5000 %), and an exit action (pops back to the previous menu). When that screen disables, the strip closes. Because the difficulty-select menu does not opt into menu-strip hosting, the menu manager closing the everywhere strip and the song screen opening song mode are two halves of the same handoff on one shared strip instance.

**Bottom chrome contract.** The strip's footer is forced to 54 units high. While the strip is visible, the footer help bar is pushed up by the strip's on-screen pixel height, and every surface carrying a bottom inset reserves `margin + (help bar pixels if reserved + visible strip pixels) / canvas scale factor` below its content (margin is the surface's authored bottom offset; all six current inset instances use margin 0; the Music Library sidebar does not reserve the help bar). Disabling an inset restores its authored margin. The help bar's Confirm (green) action is enabled/disabled live from the band's confirm rule (§B6), and its disabled state refreshes when that flips.

**Navigator contracts.** Song mode pushes a navigation scheme that owns the screen (Up/Down/Green/Red visible in the help bar; Left/Right hidden), allows restricted (non-menu-controlling) players, and forbids the music player. Menu-strip mode instead registers an input interceptor ahead of the menus. Popping/exiting removes whichever contract was installed; a dying strip removes both defensively. Song start pushes an input blocker for the duration of the slide-out.

**Dialogs and song-start block input.** A showing dialog, a hidden strip, or a starting song blocks card keys, join clicks, and seat clicks (§A5).

### B2. Data consumed

**The song choice (song mode).** The list of songs being set up (the current song plus, for setlists, every song in the set), the current song, and whether this is a career run. Menu-strip mode uses an empty choice (no songs, not career). From the song set the strip derives the pickable instrument list once at open (§B6).

**Players and profiles.** One live player per card. Each player has a persisted profile and live device info. Profile fields the cards read or write (defaults in parentheses):

| Field | Meaning | Overshell use |
|---|---|---|
| Identity, name, bot flag | Who this is; bots need no controller/mic | Header name; bot rules throughout |
| Game mode (input mode) | Guitar/drums/keys/vocals family; determines instruments, settings, modifiers | Everywhere; changed from the Input Mode screen |
| Current instrument / preferred instrument | Instrument played now / the user's standing preference | Instrument row, auto-select, picker defaults |
| Current difficulty / difficulty fallback (Easy) | Difficulty for this chart / saved explicit choice that survives songs lacking it | Difficulty row and picker; both written on an explicit pick |
| Party-vocals chart preference (Solo/Harmony) | Which vocal chart this singer wants | Written only by the vocal leader; all singers follow it |
| Current modifiers | Flag set of active modifiers; the saved selection is restored when a card (re)starts | Toggle screens; some collected modifiers are silently cleared (§B6) |
| Note speed (6), highway length (1), lefty flip (off), range enabled (on), open-lane display (Never) | Highway/accessibility settings | Steppers and toggles on Settings/Highway/Accessibility screens |
| Engine/Theme/Highway preset ids | Custom-content preset choices | Preset picker screens; engine presets are filtered per game mode |
| Can control menus (on), can control overshell (on) | Input permissions (§A5) | Menu-control is toggleable inside the overshell; overshell-control is only read there (set in the profile editor) |
| Last used | Recency timestamp | Ordering ties for auto-chosen profiles and the profile picker |
| Avatar (image file named by profile id, not in the profile data) | Profile picture | Card header and profile-row avatars; missing/invalid falls back to the game-mode instrument icon |

**Live device info per player.** Assigned controllers; bound microphones; saved microphone bindings that are not currently connected ("missing" mics, with names); whether a controller/microphone is assigned; whether gameplay bindings exist for a mode; session-only controllers (attached for this session, never saved).

**External state read live (never copied into cards).** The profile list (for picking and for "taken" checks); the player list and its order (seat order is written back on every seating change); which controllers are taken and by whom; connected microphones and who holds each; ignored devices (a computer-level list — name/layout/hash per device, saved immediately, restored from Settings); machine settings consumed: microphone sensitivity (default 2 dB, range −50…50), vocal monitoring level (default 0.7, max 1), and wrap-around navigation (default on); dialog-showing state; whether a keyboard profile is connected; custom-content containers (engine/note-theme/highway presets: built-in defaults first, then customs); song charts (which instruments/difficulties each song charts, vocal-chart availability and tier intensity).

**Persistence.** Profile edits made through card screens (difficulty, modifiers, toggles, steppers, presets, open-lane, range shifts) save the profiles file immediately (atomic write with backup, which also saves bindings). Seat moves and profile picks also save profiles immediately. Instrument picks, input-mode switches, and the leader's chart-preference write are **not** saved immediately — they persist at application shutdown or at the next profile save. Border-color picks save immediately to a sidecar file beside the profiles file (`border_colors.json`, keyed by profile id). Microphone changes save the bindings file immediately. Seat positions are memory-only (a static per-player seat memory for the process lifetime, forgotten when a player leaves the game externally); they are never written to disk.

### B3. Reference tables

**Strip modes:** Menu-strip (everywhere) · Song · (plus internal Closed / SongStarting / EverywhereHidden states that only gate input and visibility).

**Card phases and home screens:** Joining → Profile Picker · Picking an instrument → Instrument · Sitting out → Sitting Out · Playing → Main. Readiness (Open / Collapsed / Ready) only varies while Playing; every other phase reads as Open. Collapsed means: on Main, not Open (i.e. collapsed or ready folded). Expanded is simply "not collapsed", so joining cards and sub-screen cards count as expanded.

**Screens (18), in enum order:** Profile Picker, Bot Picker, Main, Difficulty, Instrument, Adjustments, Modifiers, Accessibility, Open Lane, Sitting Out, Position, Settings, Highway, Input Mode, Engine Preset, Note Theme, Highway Preset, Microphones.

**Input modes offered on the Input Mode screen, in order** (localized names): Guitar (5-Fret) · Guitar (6-Fret) · MIDI Drumkit · Drumkit (4-Lane, Pro) · Drumkit (5-Lane) · Vocals · Pro Keys. (Pro Guitar and Menu are never offered.) Bots are offered all seven; humans only modes they can currently play plus their current mode (§B6).

**Difficulties, in display order:** Beginner · Easy · Medium · Hard · Expert · Expert+. A difficulty row is listed only if every song in the set charts it for the card's instrument (vocals: all but Expert+; Pro Keys: never Beginner; drum lane conversions count, §B6).

**Instruments by game mode** (the picker's universe; a song-mode instrument is pickable only if every song in the set charts it, counting conversions):

- 5-Fret Guitar: Guitar, Bass, Rhythm, Co-op, Keys
- 6-Fret Guitar: Guitar (6-Fret), Bass (6-Fret), Rhythm (6-Fret), Co-op (6-Fret), Keys (6-Lane), plus the five 5-fret instruments
- 4-Lane Drums: 4-Lane Drums, Pro Drums · 5-Lane Drums: 5-Lane Drums · Elite (MIDI) Drums: 5-Lane Drums if charted, else 4-Lane Drums + Pro Drums
- Pro Keys: Pro Keys, Keys, plus the four 5-fret guitar instruments
- Vocals: Party Vocals only as a pick (Solo/Harmony charts); the solo Vocals and Harmony instruments are never pickable directly
- Pro Guitar: never offered by the overshell (excluded from the song instrument collection)

**Party-vocals chart preferences:** Solo (`Solo`) · Harmony (`Harmonies`). Solo resolves only to the solo chart; Harmony resolves to the harmony chart, falling back to solo when the song has solo content but no harmony part.

**Open-lane display types, in order:** Never · If chart contains open notes · Always. Shown only for Pro Keys (on the Modifiers screen).

**Modifiers** (full vocabulary): None, All Strums, All HOPOs, All Taps, HOPOs To Taps, Taps to HOPOs, Note Shuffle, No Kicks, Unpitched Only, No Dynamics, No Percussion, No Range Shifts (RangeCompress), Opens To Greens. Possible sets per game mode are in §B6; the Accessibility screen relocates Opens To Greens, No Kicks, Unpitched Only, and RangeCompress (the last as the No Range Shifts toggle).

**Border colors, in stepper order** (default first): Blue `#007AB8` · Orange `#FF8A1F` · Magenta `#FF3DA5` · Lime `#8FE33B` · Violet `#A070FF` · Yellow `#FFD23F` · Red `#FF4D4D` · Mint `#3DFFB0`. Stepping wraps around the ends.

### B4. Visual design

**Shared assets.** All text uses the RedHatDisplay-Bold font asset. All images use the default UI material. Item rows are variants of one shared difficulty-item design (background + selected background + header label + body label); modifier/toggle rows are variants of one shared modifier-item design (background + selected background + title + checked/unchecked switch images).

**The strip.** Root canvas: Screen Space Overlay, sorting order 1, CanvasScaler reference resolution 1920×1080, MatchWidthOrHeight = Width. Children: the footer background and the strip.

- *Footer Background:* anchored full-width at the bottom, pivot bottom-center, height forced to **54** at runtime (authored 195), solid black `#000000`, no sprite, raycast off; own canvas sorting order **102**.
- *OvershellStrip:* owns canvas sorting order **107** (the runtime base order), a RectMask2D with bottom padding **103** and no softness, and a graphic raycaster. Exposed height is the strip minus a bottom offset of 86 and vertical insets totaling 177 in the authored prefab — in practice the strip occupies the area above the footer and cards rise from the bottom edge. (Pixel-exact recreation needs the prefab itself; see §B9.)
- *Join slot (empty seat):* a card 157 units tall, anchored to the bottom, full seat width. Anatomy top-to-bottom as drawn: a blue border image (`#007AB8`, rounded-square sprite, sliced), inset 2 units on each side by a background (`#000000` at 98 % alpha, same sprite, with a mask showing the graphic) — note the background is inset 2 per side against the border. Center text: the join prompt (18 units, color `#7B7F9A`, centered, 10-unit side margins) **or**, for a spare seat, a "+" glyph at 36 units in the same color. The whole card is a button with no transition coloring. Spare seats are 72 units wide; occupied seats share the rest (below).

**Seat layout formula.** For strip width W, S seats of which P are spare: gaps = 8 × (S−1); space for cards = W − gaps − 72×P; card width = min(460, spaceForCards / (S−P)); spare seats are 72 wide. Seats are laid left-to-right with 8-unit spacing and centered as a group. Heights are not part of seat measurement; each card fits its own height (§B4 card fitting).

**The card (column).** Anchored bottom-center of its seat, pivot bottom-center. Anatomy, top to bottom:

1. *Border:* full-card image, rounded-square sprite, base color the player's border color (default `#007AB8`), raycast on.
2. *Background:* inset 3 units per side from the border, color `#13253D`, rounded-square sprite, masked (shows its own graphic).
3. *Header Gradient:* a 93-unit-tall header backdrop image (MenuHeader sprite) at the top of the background.
4. *Header Content:* centered horizontal row of instrument icon (or avatar) + heading text, spacing fit to card width (formula below). Heading: authored 32.7 units, auto-sizing between minimum 6 and maximum 26, centered, white; turns ready-cyan `#00D3FF` while the card is ready. Empty heading text hides the heading object.
   - Icon: 38 units at full size, scaled by `clamp01(cardWidth × 0.25 / 38)`, hidden below card width 110. Header spacing = 10 × scale²; heading side margin = 40 × scale².
   - Avatar (valid profile picture): center-cropped square sprite in a circular mask, vertically flipped; otherwise the game-mode instrument icon from the InstrumentIcons sprite sheet; when neither, no image.
5. *Viewport:* the scrolling row area, with a RectMask2D whose softness is 28 units vertically; scroll fades are applied by padding the mask (below). Inside: the *Options* content column (vertical layout, spacing 2, full width) holding the rows, and a vertical scrollbar at the right edge.
6. *Scrollbar:* track 15 units wide (runtime width = min(15, cardWidth × 0.08)), ScrollbarBackground sprite sliced; handle is an Input_Button sprite inset 6 with ScrollBarDots (5.67 × 11.33) on top. The row content gets right padding equal to the scrollbar width (rounded up) only while content overflows. ScrollRect: vertical only, elastic movement (elasticity 0.1), no inertia (deceleration 0.135), scroll sensitivity 30.

**Card layout and fitting.** The card's root layout is a vertical layout group with padding L2 R2 T54 B121 and a content-size fitter (vertical preferred-size). The bottom padding 121 is captured as the *expanded* padding; collapsed bottom padding = 121 − 18 = **103**, so collapsed card height = 54 + 103 = **157** (exactly the join-slot height). Fitting a card: set bottom padding by collapsed state; wrap long rows (below); rebuild rows layout; content height = rows preferred height; max height = max(52, parent height − vertical padding); viewport preferred height = min(content height, max height); fit scrollbar; rebuild card; center toggles; scroll selection into view; update scroll fade. All sizes recomputed on strip resize.

**Rows.** Row kinds and their templates: Label → plain item as title; Button (default) → plain item; ReadyButton → green item; SmallButton → small-red item; Instrument → instrument item (plain item + difficulty rings); Profile → profile item; Stepper → stepper item (plain item, preferred height **72**); Meter → meter item (plain item + level fill); Toggle → modifier item. Row kinds Label and Toggle come from the plain-item and modifier designs respectively; every other kind is a difficulty-item variant.

- *Heights:* plain rows are 52 units preferred height (the item's authored layout element); two-line rows are **72**; the wrapped extra line is **+20** (72−52); the stepper row is 72; profile rows are 64; toggle rows are 60; small-red rows are 52 (authored 50, layout element 52 governs). Adjustments rows grow by 34 per extra summary line (see §B5). Rows where the builder supplies a base height override it.
- *Text:* header labels are white at 50 % alpha (`#FFFFFF80`) in the shared design, but headered rows are restyled at build time to header 18 (minimum 9) / body 28 (minimum 14) auto-sizing, no-wrap, ellipsis. Body-only rows keep the shared body style (25 authored, min 18, max 72) unless restyled. Label rows use 20 (minimum 10) with ellipsis, or wrapped text (minimum 4) when flagged. The instrument/meter/stepper/tier secondary line is 18 units at `#FFFFFF80`.
- *Wrap-if-long:* only on rows flagged for it and only when the item is single-line at build: if the one-line preferred width exceeds the label width, wrapping is enabled and the row grows by 20; otherwise it stays single-line. A wrapped row's height is base + 20.
- *Tiny text:* flagged rows, profile rows, and toggle rows allow shrinking to a 4-unit minimum font size.
- *Dividers:* every row after the first has a divider child (a 1-unit design element, color `#007AB8` at 30 % alpha, no sprite). At runtime its thickness is set to 1/canvas-scale (one screen pixel) and it is hidden when it sits directly above or below the selected row (i.e. the dividers adjacent to the selection are hidden).
- *Instrument rows (song mode):* height = 72 + the difficulty-ring row height for the number of instruments shown (the host's ring template measures its own rings; each ring shows the instrument's tier segments for the current song with the selected instrument ringed). The instrument row's ring list mirrors the picker options, with Party Vocals' ring replaced by the effective chart's source instrument when the card is on party vocals.
- *Profile rows:* avatar at the left (circle mask, square-cropped real avatar flipped vertically; generic person sprite for humans without an avatar, bot sprite for bots, unflipped). Avatar size = min(rowHeight − 12, cardWidth × 0.25), with edge inset 12×scale and gap 6×scale (scale = size/(rowHeight−12)); the row's horizontal padding becomes ceil(edge + size + gap) on both sides so text clears the avatar. Avatar is refit on card resize.
- *Stepper rows:* value text is `<  value  >` (angle brackets with two spaces each side, brackets not parsed as rich text). Clicking the left/right half of the row steps down/up.
- *Toggle rows:* switch image at the right (75×30 authored, scaled by `min(1, width × 0.3 / 75)`, right inset from the edge = 25×scale, title right inset = 108×scale). Titles are centered by default; if **every** toggle on the screen fits centered (title width at max font ≤ row width − 2×right inset), all toggles center across the whole row, otherwise titles start 25×scale from the left. Checked/unchecked switch sprites swap by state. Toggle font: max = authored 25, min 4, auto-sizing.

**Row and card states.**

| State | Appearance |
|---|---|
| Normal row | White text (header at 50 % white), transparent background in overshell variants; selected background hidden |
| Selected row | Selected background sprite shown (shared SelectedItem sprite; green rows use the green sprite with dark-green `#014829` text; small-red rows use the red sprite with white text — or the caller's selected accent color when the row supplies one, e.g. Ignore Device selects to white). Adjacent dividers hidden |
| Disabled row | Whole row at 30 % opacity, non-interactable, excluded from navigation |
| Label (non-interactable) | Title text only, pointer passes through, full opacity |
| Current row (difficulty, input mode, presets, open lane) | Header + body text both ready-cyan `#00D3FF` |
| Editing stepper | Body text ready-cyan `#00D3FF`; restored when editing stops |
| Ready card header | Profile name ready-cyan `#00D3FF` |
| Ready button (green row) | Unselected text `#17E289` (header at 75 % of that alpha); selected text `#014829` over the green selected sprite |
| Small button (red row) | Unselected text `#F32B37`; selected white over the red selected sprite (unless it carries caller accent colors) |
| Ignore Device (small) | Unselected text `#FF8C1A`; selected text white |
| Warning body text | `#FB443F` (top blocker label, missing-mic warning, blocker-in-row bodies, armed mic-removal rows) |
| Card border, focused, at rest | Player color × 0.75 brightness (alpha preserved) |
| Card border, unfocused, at rest | Player color × 0.5 brightness |
| Card border while activity-lit | Full player color; name tinted 60 % toward the player color |
| Joining card border | Default blue `#007AB8` scaled as above |
| Mic meter fill | Cyan `#2DD9FE` at ~35 % alpha filling from the left edge; fill width fraction = clamped level 0–1 |
| Keyboard profile connected | No card gets the focused border brightness (all use the unfocused rest color) — except menu-strip mode, where every card uses focused brightness |

**Animations and live feedback.** All tweens run on unscaled time and are killed when their card starts a new tween or leaves.

- *Card rise/fall:* 0.3 s, Ease.OutCubic. Rise starts the card below its rest position by the needed offset and animates to 0. Fall (when new content is shorter than the previous top edge) temporarily extends the viewport height by the offset and tweens it back, rebuilding layout each step, then scrolls the selection into view.
- *Collapse:* 0.3 s OutCubic to `collapsedHeight − cardHeight`, then the collapsed screen shows.
- *Slide off screen:* 0.3 s Ease.InCubic to y = −900 (used for leaving cards and the song-start slide-out).
- *Seat shifts:* move + resize in parallel over 0.3 s OutCubic after the seat-change delay (§B6); movements under 0.5 units in both position and width snap instantly. New join slots rise from y=−900 to 0 over 0.3 s OutCubic after their rise delay.
- *Arrivals:* a card joining by device starts from the join slot's height via the top-edge animation; other arrivals rise from below the screen (y=−900) in song mode or on external add, and simply appear in menu-strip mode.
- *Song start:* 0.3 s wait, then every card and join-slot card slides off screen (above); the start action fires when the sequence completes (0.6 s total).
- *Control activity (per card):* a button press punches the header: scale to 1.05 over 0.08 s OutCubic, back over 0.14 s OutCubic once the control is released (a press also holds the lit state for 0.1 s). While any button is held, or within that 0.1 s hold, the border snaps to full player color and the name snaps 60 % toward it; when lit ends, both fade back over 0.08 s OutCubic. Header scale is `max(punch, micAmount)` mapped 1 → 1.05.
- *Microphone activity:* mic level ≥ 0.25 lights the card the same way (border/name); header scale adds up to half a punch: amount = inverseLerp(0.25, 0.9, level) × 0.5, so a full punch needs level ≥ 0.9 from the mic alone. Level changes only re-light on crossing the 0.25 threshold.
- *Meter fills:* the fill's right anchor is set directly to the clamped level each frame (no smoothing in the fill itself; smoothing is in the level source, §B6); unchanged values are not rewritten.

**Scrolling and fitting.** Content that exceeds the max height scrolls vertically (elastic, sensitivity 30). Keyboard selection scrolls the minimal amount needed to bring the selected row fully into view, clamped to the scrollable range; mouse selection does not force scrolling. The viewport mask fades: softness 28; when scrolled to within 0.5 units of the very top (or bottom), the top (or bottom) mask padding becomes −28 (fading that edge), and mid-scroll both edges are unfaded. New screens reset scroll to the top; same-screen rebuilds keep the scroll position subject to the selection-scroll rule.

**Rebuild vs refresh.** Every screen show is a full rebuild: all row views return to pools (or are destroyed), navigation clears, then rows are re-created from the screen data. Selection and stepper-editing are restored by row key (§B5 priority) so a same-screen rebuild (e.g. after a toggle) keeps the user's place; a new screen starts at its default. External band changes rebuild only the cards §B6 says react. Avatar textures created for rows are destroyed at each rebuild.

**Pooling.** Row views are pooled per row kind under a runtime pool root, with caps: Button 192, ReadyButton 32, Meter 224, all other pooled kinds 256. Instrument and SmallButton rows are **never pooled** (always created, destroyed on return). Returning a row kills its tweens, restores its original body color, resets its preferred height to automatic, deactivates it, and reparents it to the pool; overflow beyond the cap destroys it.

**Sorting.** In menu-strip mode the strip canvas order is the open-card order **107** while any card is expanded, collapsing, or dismissing, and the base order (107 as authored on the strip canvas — the footer canvas is 102) otherwise; effectively the strip sits above most content with cards above the footer. In song mode the order never changes.

### B5. Screen-by-screen spec

**Conventions for every screen.** Header: Profile Picker shows the heading "Choose Profile", Bot Picker shows "Bots"; every other screen shows the player's profile header (avatar or game-mode icon + name; the name turns ready-cyan while the card is ready). Rows are listed top-to-bottom in the order given. "Default" below means the row is the screen's default selection candidate; the *first* row marked current-or-default in list order is the default (current marks are described per screen). Selection restore priority on every rebuild: the selection the card had (for a same-screen rebuild) or the opener row (for a popped-to screen) wins; if that row is gone next, the default row; if there is no default, the first navigatable row. A newly opened screen always scrolls to the top; a same-screen rebuild keeps scroll position only insofar as the selection scrolls into view. Disabled rows are dimmed to 30 % opacity and are not navigatable. Labels are never navigatable. Back/Start/Confirm/mouse semantics per screen are in the header-click and key rules after the table; where a screen has its own Back rule it is stated in its row.

| Screen | Rows in order (label — notes) |
|---|---|
| **Profile Picker** (home while Joining) | 1. Join device's display name (label, only when a device joined). 2. One profile row per choosable non-bot profile — most recently used first, then name A–Z (case-insensitive); the card's current profile is the default. 3. "N available" bots link (header "Bots", two-line; only if at least one bot is choosable; default when the current profile is a bot) → Bot Picker. 4. "Ignore This Device" small button (only with a join device; rest-state text orange `#FF8C1A`, selected text white). 5. "Drop Out" small button. Picking a profile runs §B6 profile-pick. Back drops out. |
| **Bot Picker** | 1. One profile row per choosable bot, name A–Z; current profile is default. 2. "Cancel" small button. Picking runs the same profile-pick as above. Done/Cancel pops. |
| **Main** (home while Playing; no rows at all while collapsed) | Song mode only, in order: 1. Blocker label (only when the card cannot ready *and* the blocker belongs on top: red `#FB443F`, wrapped) — replaces the ready row. 2. Otherwise (no blocker): missing-mic warning label if applicable (red, not wrapped), then Ready/Unready button ("Ready" when open, "Unready" when ready). 3. Instrument link (only if any instrument is pickable): header "Instrument", body = instrument display name (or effective vocal chart + suffixes, §B6), disabled while ready; in song mode this row also stretches to show difficulty rings (§B4). 4. Difficulty link (only inside the same pickable condition): header "Difficulty", body = current difficulty name, disabled while ready or when the difficulty list is empty. 5. Adjustments link: header "Adjustments", body = multi-line summary (§B6), disabled while ready; row grows 34 units per extra summary line beyond the first. Both modes: 6. Microphones link (vocals-and-not-bot-and-not-replay profiles only): header "Microphones", body = "No microphones" or "N connected" — or the blocker text in red when the blocker belongs here; disabled while ready; default when a microphone is missing. 7. Settings link: body "Settings", disabled while ready. 8. "Drop Out" small button. Menu-strip mode shows only rows 6–8 and never a blocker. |
| **Difficulty** | One two-line row per charted difficulty (§B3 order), current difficulty marked *current* (cyan text, and the default). Picking writes both difficulty fields, saves, and returns home focusing Ready. No Done row. |
| **Instrument** (home while Picking; pushed otherwise) | One two-line row per pickable instrument (native-mode instruments first, §B6), each with a dimmed second tier line ("intensity − tier name"; "?" tier when uncharted; white at 80 % alpha, 18 units; intensity ≥6 in `#FB443F`, =5 in `#FF8400`). Party Vocals becomes chart rows instead: "Solo" then "Harmonies", each with its tier line or "Selected vocal chart unavailable" (18 units, dimmed) and disabled when that chart cannot be played on every song; a follower sees only the leader's chart row. Current instrument/chart row is default (only when this screen was pushed, not when it is the home screen). If nothing is pickable: one wrapped label with the no-playable-instruments text (§B6), and — only when this is the home screen — the band rows (Microphones if any, Settings, Drop Out) appended below it. Picking a chart/instrument that succeeds resets the card to a playing Main; a failed pick just refreshes in place. |
| **Sitting Out** (home while SittingOut) | One button "Skipping This Song", disabled when locked (career bot); pressing it opens the instrument picker (refused when locked). |
| **Adjustments** | 1. Modifiers link: header "Modifiers", body = modifier summary (§B6). 2. Accessibility link (only if the mode supports range shifts or any possible modifier is an accessibility modifier): header "Accessibility", body = accessibility summary. 3. "Done". |
| **Modifiers** | One toggle row per possible non-accessibility modifier (in modifier-enum order), showing its on state; then, for Pro Keys only, the Open Note Lane link (header "Open Note Lane", body = current open-lane display name); then "Done". Toggling applies and saves immediately and refreshes in place. |
| **Accessibility** | 1. "No Range Shifts" toggle (only for 5-Fret Guitar / Pro Keys), on when range shifts are off by either mechanism (§B6). 2. One toggle per possible accessibility modifier except RangeCompress. 3. "Done". |
| **Open Lane** | One button per display type (§B3 order), current marked *current*. Picking saves and pops. No Done/title row. |
| **Position** | "Move Left", "Move Right" (each disabled when that move is impossible), "Done". After a successful move the same-direction row keeps focus if still movable, else the other direction's row. |
| **Settings** | 1. Input Mode link (header "Input Mode", body = current mode name). 2. Highway link (header "Highway", body = wrapped "N speed" or "N speed, \<theme\>" summary; only for non-Vocals modes). 3. Engine Preset link (only if the mode offers engine presets). 4. Border-color stepper (header "Color", value shown in stepper format `\< color name \>`). 5. Menu Control toggle (only if the mode offers it and the profile is not a bot). 6. "Position" link. 7. "Done". |
| **Highway** | 1. Note Speed stepper. 2. Track Length stepper. 3. Highway Preset link (if offered). 4. Note Theme link (if offered). 5. "Lefty Flip" toggle (only for FiveFretGuitar, SixFretGuitar, FourLaneDrums, FiveLaneDrums, EliteDrums). 6. "Done". |
| **Input Mode** | Title label ("Input Mode"), then one button per offered mode (§B3; current marked *current*). Picking switches mode (§B6) and pops one screen (or lands on the instrument picker if the switch left the card needing one). |
| **Engine Preset / Note Theme / Highway Preset** | Title label (setting name), then one button per allowed preset — built-in presets first, then custom presets, in container order; current marked *current*. Engine presets are filtered by game mode (§B6); themes/highways are unfiltered. Picking saves and pops. No Done row. |
| **Microphones** | 1. Optional prompt label (wrapped) chosen by priority in §B6. 2. One meter row per held microphone (live level fill, §B4), in held order. 3. One row per missing (saved, unconnected) microphone, header "Missing". A mic row in its asking state shows "Remove \<name\>?" in red and counts as a warning; first pick arms it, second pick removes it (§B6). 4. "Done" (default when any microphone is assigned). Done/Back without an armed removal finishes mic setup (§B6) and pops. |

**Keys on a card (after routing delivers them).** Up/Down move selection (wrapping only when the wrap-around navigation setting is on and the press is not a held repeat; a deselected card selects first/last). Left/Right: on a selected stepper row, step the value (Left = −1 step, Right = +1) and are consumed; elsewhere they do nothing. Confirm: first, a collapsed card (on Main, collapsed readiness) expands and consumes the press; otherwise a selected stepper toggles in-place editing (and a non-stepper confirms the selected row's action). While editing a stepper: Up steps +1, Down −1 (in the stepper's own step units), Left/Right step −1/+1, Confirm exits editing, Back exits editing (nothing else happens). Back (not editing): Profile Picker or home-Instrument → drop out; Main → if ready, unready; else collapse (menu-strip mode only; in song mode a top-level Back normally exits before reaching the card); Sitting Out → open instrument picker; Microphones → cancel armed removal, else finish mic setup and pop; any other screen → pop, refocusing the opener row. Start: joining cards ignore it; expanded cards take the Back path; collapsed cards expand.

**Mouse.** Hovering selects a row (and focuses its card). Clicking a row activates it (stepper rows: click left half steps −1, right half +1; toggle rows flip on pointer-down). Clicking a card's header/body outside its rows: on Main — ready card un-readies; collapsed card expands; expanded card in menu-strip mode collapses (via the Back path, but only from the header area). On a sub-screen — header click drops out from the Profile Picker, otherwise collapses (menu-strip mode; no-op in song mode); clicks on rows themselves don't trigger this. Clicking an empty seat's join slot joins (§B6). Mouse Left/Right with no player moves card focus (menu-strip mode), and a null-player key in song mode goes to the focused card (or null in menu-strip mode).

### B6. Algorithms and exact rules

**Seating.** At least 4 seats. After every seating change the row settles to `max(4, occupied + (0 if anyone is joining else 1))` seats, with all empty seats moved to the end; every occupied player's current seat index is remembered (process-lifetime memory, no disk). At open, each player is first placed in their remembered seat if it is still free (in player order), then the rest fill the earliest empty seats in order; focus goes to the first occupied seat. Removing the focused card moves focus to the next occupied seat to the right, else the nearest to the left. Seat focus movement skips empty seats and stops at the ends (no wrap). Moving a card swaps it with the adjacent seat; the destination must be inside the row and must not be a *spare* seat (an empty seat beyond the minimum count while the row exceeds 4 and nobody is joining — spare seats are exactly the trailing empty seats when seat count > 4). Player order everywhere (gameplay order, vocal leader, tap owner, seat-change saves) is seat order.

**Seat-change animation timing** (drives slot/card slides; slide duration 0.3 s): existing seats wait before shifting — 0.3 s after a removal or a leave, else 0 s. New join slots rise from below after — 0.6 s on Join, 0.3 s on Leave or Profile-changed or any removal, otherwise they appear in place. A Move reuses displaced join slots instead of destroying/creating (when a seat empties and another appears empty), otherwise displaced slots slide off and are destroyed.

**Initial card setup** (at open, on external player add, and after a profile pick). Decision order, given song mode or menu-strip mode:
1. Menu-strip mode → Playing, Collapsed, no instrument forced, no options collected.
2. Song mode, career run and bot profile → SittingOut phase, locked sitting out.
3. Song mode, an auto-selectable instrument exists → Playing/Open with that instrument and options collected. Auto-select tries the profile's **preferred** instrument first, then its **current** instrument; a candidate must be in the song's instrument list and pickable; the first match also becomes the current instrument.
4. Song mode, any instrument is pickable → PickingInstrument phase (home = instrument picker).
5. Otherwise → Playing/Open with the profile's current instrument and options collected for it.
Before any of this (song mode only) the profile's saved modifiers are restored (session-copied modifiers never leak). A profile pick additionally first syncs the profile's game mode to its controller (§B6 mode-from-controller), and a controllerless click-join (joining phase, no join device, not a bot, no assigned controller) is forced to Vocals instead: in menu-strip mode it then initializes as in (1); in song mode it restores saved modifiers, collects options, and plays (never the picker). Forced-vocals starts are the only picks that report "started with chosen profile" back to the caller.

**Collecting a card's options** (song mode, for its current instrument). Step 1: restore saved modifiers already happened at start; possible modifiers for (game mode, instrument) become the card's modifier list in modifier-enum order; the *excusable* subset (modifiers impossible for this instrument on Pro Keys: RangeCompress, OpensToGreens) is remembered separately; any other active modifier that is neither possible nor excusable is silently removed from the profile. Step 2: the card's difficulty list = every difficulty (enum order) charted for the instrument in **every** song of the set — vocals instruments chart every difficulty except Expert+; Pro Keys never charts Beginner; drum conversions count (4-lane/Pro can use a 5-lane chart and vice versa: FourLaneDrums/ProDrums ← FiveLaneDrums, FiveLaneDrums ← ProDrums). Step 3: current difficulty is resolved from the saved fallback (§B6 difficulty fallback) and written to the profile's current difficulty. Options carry a version that increments on every replacement (a stale version means the data changed under a reader).

**Difficulty fallback.** From a desired difficulty, walk downward (toward Beginner) to the first difficulty in the possible list; if none exists below, walk upward from the desired difficulty (exclusive, step +1 while < Expert+) to the first in the list; if the upward walk runs off the top, the result is Expert+ whether or not it is in the list. (The same fallback algorithm is used by both the options collector and the difficulty-list collector.)

**Pickability.** An instrument is pickable for a card when: (a) vocals instruments — the card's mode is Vocals, the instrument is Party Vocals, and (bot, or a microphone is assigned, or a microphone *could* still be obtained: not bot, not replay, at least one microphone connected anywhere); (b) other instruments — the instrument is among the mode's possible instruments for the current song (Elite Drums: only 5-Lane when the song charts it, else 4-Lane+Pro; 6-Fret: its ten), and (bot, or the player has a controller assigned **and** gameplay bindings for the mode). *Playable* is the same test with "could obtain a microphone" forced false. Picker order: pickable song instruments with native-mode instruments first (stable within each group).

**Song instrument collection** (once, at song open): union over all game modes except Menu and Pro Guitar of the instruments those modes offer on the current song, excluding solo Vocals and Harmony; then keep, in instrument-enum order, only instruments charted (counting drum conversions and vocal-chart resolution) by **every** song in the set.

**No-playable-instruments text** (used as the picker label and as a top-label blocker): bot → "No \<mode\> parts"; Vocals → "No \<mode\> parts" if a mic is assigned else "No microphone assigned"; no controller → "No controller assigned"; no bindings for the mode → "No bindings for \<mode\>"; otherwise "No \<mode\> parts".

**Readiness classification** (per card, song mode; in menu-strip mode blockers never apply):
- On the Sitting Out screen → LockedSittingOut if career-locked, else SittingOut.
- On the Instrument screen with nothing *playable* → SittingOut if that screen is the card's home, else Stuck.
- (Song mode) On Main with nothing *pickable* → SittingOut.
- On Main, ready, and no blocker → Ready. Otherwise → Undecided.
*Counts-as-sitting-out* (for leader/controller-open checks) is the same idea without the ready test: Sitting Out screen, instrument screen with nothing playable, or (song mode) Main with nothing pickable.

**Ready blockers** (first match wins; song mode and non-replay only): non-vocals with no playable-without-mic instrument → no-playable text, TopLabel. Vocals (mode Vocals) with no PartyVocals instrument in the song set → "No vocals part", TopLabel. Vocals missing a microphone → "No microphone assigned", MicrophonesRow. Vocals with held+missing mics over the limit of 7 → "Vocals supports up to seven microphones per profile.", MicrophonesRow. Vocals whose leader's chart preference cannot be played on every song → "Selected vocal chart unavailable", InstrumentRow. A card may toggle ready only when already ready or blocker-free. Whenever a band change can affect vocalists (instrument pick, input-mode change, mic setup finish, profile pick/swap for the holder or picker, seating change except open, mic-device changes), every *other* ready vocalist who is now blocked is automatically un-readied (song mode only for the pick/mode/mic-finish/profile triggers; seating and mic-refresh triggers un-ready regardless — both go through the same blocked test). A ready card that loses its microphone (device change) is likewise un-readied.

**Band start / confirm.** CanStart = at least one occupied card exists, no occupied card is Undecided, and at least one is Ready (Ready/SittingOut/LockedSittingOut/Stuck all count as decided). ConfirmEnabled = at least one occupied card is not Stuck and not LockedSittingOut. Empty band: both false. On start completion, each player's sitting-out flag is set from its classification, and the vocal leader's current modifiers are copied (session-only, saved selection untouched) onto every other non-sitting-out Vocals/PartyVocals player.

**Vocal leader and charts.** The leader for a card is the first card in seat order, up to and including itself, that has chosen an instrument, is not a replay, is in Vocals mode, and does not count as sitting out; if none precedes it, the card itself is its leader. A follower's effective chart is the leader's chart preference resolved for the current song: Solo → solo chart; Harmony → harmony chart if present, else solo chart if present (that is the *fallback* case), else unresolved (effective = requested). The instrument row shows the effective chart's instrument name, plus " (fallback)" when resolution changed the chart, plus " (following \<leader name\>)" for followers. Picking Party Vocals requires: pickable; a chart preference supplied; that chart playable on every song; and — for followers — equal to the leader's preference. Only the leader's pick writes their saved chart preference; every party-vocals pick then applies the instrument (updating preferred-instrument only if the old preference was available on this song, §B6 instrument pick) and, if the profile's engine preset is not allowed for the new mode, resets it to the default engine preset. A non-vocals instrument pick applies the same instrument/engine rules.

**Instrument pick (general).** Sets current instrument; updates the preferred instrument only when the picked instrument differs from the preferred *and* the old preferred was in the song's collected instruments. Then options are collected and the card resets to Playing/Main. A failed pick (not pickable, or vocal-chart rules above) changes nothing and refreshes the picker.

**Modes and settings availability.** A mode is playable for a human when: not Menu/ProGuitar; Vocals → mic assigned or obtainable; otherwise → controller assigned and bindings exist for that mode. Bots: only their own mode counts as playable (but the Input Mode screen still lists every mode for bots). Switching mode applies that mode's defaults: Vocals → vocal profile migration (unified party-vocals instrument + chart preference from legacy bindings); any other mode → set mode, current instrument = that mode's first instrument (5-Fret: Guitar; 6-Fret: SixFretGuitar; Elite: FourLaneDrums; 4-Lane: FourLaneDrums; 5-Lane: FiveLaneDrums; ProKeys: ProKeys); then reset the engine preset to default if the new mode disallows it. Engine allowance: SoloTaps preset only for 5-Fret Guitar; Casual only for 5-Fret/6-Fret/Vocals; Precision forbidden for Pro Keys; all other pairings allowed. After a mode switch in song mode: try auto-select (collect options, stay), else if the card had chosen an instrument, re-decide picker-vs-playing (pickable → PickingInstrument home; else collect options and play), else do nothing more.
*Mode-from-controller sync* (on profile pick): if the profile is not a bot, has a controller, has no gameplay bindings for its current mode, and is not (Vocals with a mic), switch to the first mode in the offered-mode order (§B3) that is not Vocals and *does* have bindings.

**Available settings for a card** = settings offered by Vocals mode ∪ settings offered by the card's current mode; if the profile is a bot, remove Controllers, Microphones, Input Calibration, Menu Control, and Overshell Control from the set. The Settings/Highway screens show rows conditionally from this set, plus the Highway row only for non-Vocals modes and the Lefty Flip toggle only for FiveFretGuitar/SixFretGuitar/FourLaneDrums/FiveLaneDrums/EliteDrums.

**Profile pick.** *Choosable* profiles = all profiles not held by another seated, non-joining card whose player has a controller assigned (a joining holder or a controllerless holder does not block). Bots list = choosable bots. Outcomes for picking target profile T by picker P:
1. T is P's current profile → SameProfile (still succeeds as a no-op swap path; holder logic below applies only with a different holder).
2. T not choosable, or T not takeable (not in the profile list, or taken by a player other than its current holder) → Failed: refresh joining cards, change nothing.
3. T held by nobody → Free.
4. T held by a bot or replay player → HolderLeaves.
5. Otherwise → Swap.
Execution: a placed (non-joining) holder is displaced first. Swap/steal procedure: capture both players' *live* devices (the currently assigned controller identical to the join device; if the card joined without a device, its first assigned controller; if the join device no longer matches any assigned controller, live = none) and effective join devices (live device, else the original join device). Dispose both players, then attach the picker to T with the picker's live device, then (holder stays) attach the holder to the picker's old profile with the holder's live device. Attaching with no live device remembers the effective join device as a dropped session controller (never saved). If the holder leaves (bot/replay), their card is removed from its seat. After a swap the displaced holder is re-initialized like a fresh pick (mode-from-controller sync; forced-vocals rule) and reset on screen. A successful pick claims the profile (updates last-used, non-bots only), re-initializes the picker card, **saves profiles**, and refreshes joining cards. Picking is driven from the picker card; bot picks are identical except the bot rows are in the Bot Picker.

**Joining.** A device-join press on an unclaimed device (including MIDI ports that resolve to a joinable device) enqueues it (ignored devices and duplicates are dropped at enqueue). Once per frame the queue drains in order while input is clickable and the band is below 32 players: taken controllers are skipped (and dropped from the queue); each joined device becomes a card with the device's associated profile, else the most-recently-used untaken non-bot profile; no profile → no card. Attaching a device that matches the profile's saved controller makes it a saved controller; otherwise a session controller; microphones are then resolved. Joining is blocked entirely while input is blocked, hidden, or the band is full (32). Clicking a seat uses the first untaken profile ordered by (non-bot before bot, then most recently used); no profile → nothing happens. Drop-out disposes the joining player and frees the seat. Ignoring a device ignores it computer-wide (saved immediately) and drops the card out. External player add/remove (outside the overshell's own suppressed operations) adds/removes the matching card immediately; external removal also forgets the saved seat.

**Steppers.** Border color: palette index ±1 wrapping modulo 8, saved immediately to the sidecar file. Note speed: ±0.5, clamped 0–100. Track length: ±0.1, clamped 0.1–10 (stepper range; the typed-input clamp allows 0.001 minimum but the overshell stepper never goes below 0.1). Every numeric step rounds to 3 decimals before clamping. Left-click on a stepper's left/right half steps −1/+1; a pick supplies direction only when a stepper click steps it, otherwise the row's built direction is used (this matters for the Move Seat rows: their built −1/+1 is what runs).

**Modifiers and summaries.** Toggling a modifier adds it as a *single* modifier (removing its conflict group: All Strums / All HOPOs / All Taps / HOPOs To Taps / Taps to HOPOs conflict with each other) or removes it; saves immediately. No Range Shifts toggles both mechanisms: on → range enabled = false and RangeCompress added (if possible); off → range enabled = true and RangeCompress removed. It reads as on when range is disabled in the profile **or** RangeCompress is active-and-possible. Adjustments summary lines, in order: active non-accessibility possible modifiers (enum order); for Pro Keys, "Open Lane Always"/"Open Lane When Charted" when the display type is Always/IfChartContainsOpens (Never lists nothing); then accessibility lines: "No Range Shifts" when the mode supports range shifts and they are off, then active accessibility modifiers except RangeCompress. No lines → "None". The Modifiers-screen summary omits accessibility lines; the Accessibility-screen summary contains only accessibility lines.

**Microphone metering.** Three metering modes. *Listening* (some card is on its Microphones screen; the first such card in seat order is the tap owner): meter every held mic of every non-replay player plus every free connected mic (sound-server inputs are held back unless they are the only free inputs), with held mics muted (monitoring 0) and taps tracked; only the tap owner's taps resolve. *Ambient* (strip visible, nobody listening): meter only seated players' held mics, taps untracked, normal monitoring level. *Closed* (otherwise): nothing metered. A card leaving/entering the Microphones screen (or any seating change) re-syncs metering; the set of listening cards is tracked so re-syncs happen only on change.
Per-mic level: smoothed meter level rises instantly to peak but falls at 1.5/s (in meter units); silent input (−160 dB or below) only decays. Meter target = clamp01((dB − noise floor)/40). Noise floor tracks the minimum dB seen, rising at most 3 dB/s. A mic is *loud* when dB > −160, dB ≥ sensitivity setting, and dB is at least 15 dB above its noise floor. Recent peak falls at 60 dB/s. Tap detection drains the device's hit frames each update *before* reading the new peak; a loud tap becomes a DoubleTap when the previous loud tap was 0.1–1.0 s earlier, else a Tap.

**Tap claiming.** A tap may be claimed when its level has a tap (not None) and its dB ≥ (loudest loud mic's dB − 15). Two mics are the same physical device when their endpoint/base-name match; sibling channels of one device count as the same mic when either is silent (≤ −160 dB) or their recent peaks are within 15 dB. A free mic with a sibling on the same device waits 0.05 s (pending); if a sibling then outranks it, the tap is suppressed (a sibling outranks when it is a loud lower channel, or the tapped mic is free, or the listener holds the sibling). A free mic is claimed for the tap owner unless the owner is at the limit (held+missing count ≥ 7 on an independent-microphones profile — Vocals/PartyVocals mode — and the mic has no saved binding on that profile); claiming with a unique connected input also matches a saved binding. A held mic is *taken* only on a DoubleTap, not suppressed by a sibling, not held by a ready player, and the taker under the limit; taking transfers the mic (unique-device transfers also fix up saved bindings). Successful claims save bindings immediately and refresh mic cards; a ready vocalist who ends up missing a microphone is un-readied. Removing a mic by row: held-mic removal also stops its metering level and re-syncs. A player's shown mic level is the max level over their held mics (0 while joining or while the strip is not showing cards).

**Mic screen prompt priority:** at/over 7 mics held → "Vocals supports up to seven microphones per profile."; else no mics connected anywhere → "No microphones connected"; else tap owner with free mics available → "Tap the top of your mic to add it"; else if this player has any held/missing mics or this card is the tap owner → no prompt; else → "Another player is adding mics". Mic display name: the device's display name if any sibling channel is held or missing, else its base name, passed through the global mic display-name rules.

**Band-change reactions** (which other cards rebuild when something changes; the source card never rebuilds from its own change): Microphones changed → vocals-mode cards and cards on the Microphones screen. Microphone-listeners changed → cards on the Microphones screen. Vocals changed → vocalist cards (chosen vocals, not replay excluded by mode test) and cards on the Instrument screen. Profiles changed → joining cards. Seats moved → cards on the Position screen. Mic-lost ready vocalists are un-readied as part of a microphone refresh.

**Input activity feedback (not navigation).** Raw device events for seated players' controllers: a button press reports activity (a punch on that card); releases never report activity, but ending a hold (last held button released, or device removed/disconnected) clears the held state. Axis/vector movement reports activity only after moving ≥ 0.2 (single-axis) or ≥ 0.25 (vector) from the last reported value for that control; the first sighting of a control only records its value. Noisy controls are ignored. Listening for activity is on only while cards are showing.

**Song start.** When the band can start (§B6) in song mode: input blocks, the strip (cards and join slots) slides down 900 units over 0.3 s (InCubic) after a 0.3 s wait — the whole start takes 0.6 s — then per-player sitting-out flags and shared vocal modifiers are finalized and the host's start action runs. Cancelling (host closes mid-start) restores the Song state and kills the slide.

### B7. Localization strings

All user-visible text comes from the localization table (Gregorian key paths below) or from data names (profile names, preset names, device display names, difficulty/instrument/mode/modifier/open-lane enum names via the `Enum.*` tables). There are no hard-coded English sentences in the feature.

| Key | English | Placeholders / notes |
|---|---|---|
| `Menu.DifficultySelect.Band.JoinPrompt` | Press to Join | |
| `Menu.DifficultySelect.Band.Full` | Full ({0} of {0}) | {0} = max players (32), used twice |
| `Menu.DifficultySelect.Band.ChooseProfile` | Choose Profile | Profile Picker header |
| `Menu.ProfileList.Bots` | Bots | Bot Picker header and bots-link header |
| `Menu.DifficultySelect.Band.BotsAvailable` | {0} available | {0} = choosable bot count |
| `Menu.DifficultySelect.Band.IgnoreDevice` | Ignore This Device | |
| `Menu.DifficultySelect.Band.DeviceIgnored` | Device ignored. You can see and restore ignored devices in Settings | Toast after ignoring |
| `Menu.DifficultySelect.Band.DropOut` | Drop Out | |
| `Menu.DifficultySelect.Band.SittingOut` | Skipping This Song | Sitting Out screen row |
| `Menu.DifficultySelect.Done` | Done | |
| `Menu.Common.Cancel` | Cancel | Bot Picker row |
| `Menu.DifficultySelect.Band.Difficulty`/`Difficulty` | Difficulty | Main-screen header ("Difficulty") |
| `Menu.DifficultySelect.Adjustments` | Adjustments | |
| `Menu.DifficultySelect.Band.Settings` | Settings | |
| `Menu.DifficultySelect.Band.Position` | Position | |
| `Menu.DifficultySelect.Band.MoveLeft` / `MoveRight` | Move Left / Move Right | Position screen |
| `Menu.DifficultySelect.Band.Microphones` | Microphones | Main header + row |
| `Menu.DifficultySelect.Band.MicrophoneCount` | {0} connected | {0} = bound mic count |
| `Menu.DifficultySelect.Band.NoMicrophones` | No microphones | Mic row body when none bound |
| `Menu.DifficultySelect.WarningMissingBoundMicrophones` | {0} of {1} bound microphones are available. Missing: {2}. Reconnect them or remove their bindings in profile setup. | {0} bound, {1} total, {2} comma-joined missing names |
| `Menu.DifficultySelect.Band.NoMicrophone` | No microphone assigned | Blocker and no-playable text |
| `Menu.DifficultySelect.Band.NoController` | No controller assigned | No-playable text |
| `Menu.DifficultySelect.Band.NoBindingsForMode` | No bindings for {0} | {0} = mode name |
| `Menu.DifficultySelect.Band.NoModeParts` | No {0} parts | {0} = mode name |
| `Menu.DifficultySelect.Band.NoVocalsPart` | No vocals part | Blocker |
| `Menu.DifficultySelect.PartyMicLimit` | Vocals supports up to seven microphones per profile. | Blocker + mic prompt |
| `Menu.DifficultySelect.ChartUnavailable` | Selected vocal chart unavailable | Blocker + unavailable chart row tier line |
| `Menu.DifficultySelect.Band.Ready` / `Unready` | Ready / Unready | Ready button label by state |
| `Menu.DifficultySelect.Instrument` | Instrument | Main header |
| `Menu.DifficultySelect.ChartFallback` | (fallback) | Appended to vocal chart name |
| `Menu.DifficultySelect.ChartFollowing` | (following {0}) | {0} = leader's profile name |
| `Menu.DifficultySelect.ChartSolo` / `ChartHarmonies` | Solo / Harmonies | Vocal chart row names |
| `Menu.DifficultySelect.Band.TapMicrophone` | Tap the top of your mic to add it | Mic prompt while listening |
| `Menu.DifficultySelect.Band.NoMicrophonesConnected` | No microphones connected | Mic prompt |
| `Menu.DifficultySelect.Band.OtherPlayerAddingMicrophones` | Another player is adding mics | Mic prompt |
| `Menu.DifficultySelect.Band.ConfirmRemoveMicrophone` | Remove {0}? | {0} = mic display name; armed-removal row |
| `Menu.DifficultySelect.Band.MissingMicrophone` | Missing | Missing-mic row header |
| `Menu.DifficultySelect.Modifiers` | Modifiers | Adjustments/Modifiers headers |
| `Menu.DifficultySelect.Accessibility` | Accessibility | |
| `Menu.DifficultySelect.DedicatedOpenLane` | Open Note Lane | Pro Keys modifiers-screen link header |
| `Menu.DifficultySelect.OpenLaneAlways` / `OpenLaneWhenCharted` | Open Lane Always / Open Lane When Charted | Summary lines only |
| `Menu.DifficultySelect.NoRangeShifts` | No Range Shifts | Toggle + summary |
| `Menu.DifficultySelect.LeftyFlip` | Lefty Flip | Toggle |
| `Menu.DifficultySelect.Band.Highway` | Highway | Settings link header |
| `Menu.DifficultySelect.Band.NoteSpeedSummary` | {0} speed | {0} = formatted note speed |
| `Menu.DifficultySelect.Band.HighwaySummary` | {0}, {1} | {1} = note theme preset name |
| Setting titles `Menu.ProfileList.Tooltip.Profiles.Settings.\<Key\>.Title` | Input Mode · Engine Preset · Note Theme · Highway Preset · Color · Menu Control · Note Speed · Track Length | Keys: InputMode, EnginePreset, NoteTheme, HighwayPreset, BorderColor, MenuControl, NoteSpeed(=HighwayLength title), HighwayLength. Only the Title is read. |
| `Menu.ProfileList.BorderColors.\<Color\>` | Blue, Orange, Magenta, Lime, Violet, Yellow, Red, Mint | Border-stepper value labels |
| `Menu.Common.Up`/`Down`/`Confirm`/`Back`/`Left`/`Right` | Up / Down / Confirm / Back / Left / Right | Song-mode help-bar scheme labels |
| Enum tables `Enum.Difficulty`, `Enum.GameMode`, `Enum.Instrument`, `Enum.Modifier`, `Enum.OpenLaneDisplayType` | See §B3 names | Localized via the enum-name lookup; party vocals names remap to the Vocals names in some lookups (display name for the instrument is taken from the effective chart) |

Notes: `Menu.DifficultySelect.Band.SitOut` ("Skip This Song"), `NoPlayableInstruments`, `TrackSettingsHint`, and `Part` exist in the same table but are not used by the current screens (the Sitting Out row uses `SittingOut`). The stepper's angle brackets and the comma joining missing-mic names are formatting literals, not localized.

### B8. Numeric constants

| Constant | Value | Where it governs |
|---|---|---|
| Min seats | 4 | Seat row minimum (§B6) |
| Max players | 32 | Join limit; "Full (32 of 32)" |
| Max party mics per profile | 7 | Mic limit blocker/prompt/claim |
| Footer height | 54 | Strip footer; help-bar offset |
| Join-strip height constant | 54 | Music Library spacer adds the same 54 |
| Slide distance / seconds | 900 units / 0.3 s | All card & slot slides |
| Song-start wait | 0.3 s (one slide length) | Delay before slide-out; 0.6 s total |
| Seat shift delay | 0.3 s on removal/Leave, else 0 | §B6 timing |
| Join-slot rise delay | 0.6 s Join · 0.3 s Leave/Profile-changed/removal · none otherwise | §B6 timing |
| Settle/snap tolerance | 0.5 units | Seat snap vs tween |
| Max card width | 460 | Seat layout |
| Spare (add-tab) width | 72 | Seat layout |
| Seat spacing | 8 | Seat layout |
| Card width (join slot too) | height 157 collapsed | §B4 |
| Card layout padding | L2 R2 T54 B121 expanded; B103 collapsed | Card fitting |
| Header gradient height | 93 | Card anatomy |
| Open-card sorting order | 107 | Strip canvas |
| Footer canvas sorting | 102 | Strip anatomy |
| Row heights | plain 52 · two-line 72 · stepper 72 · profile 64 · toggle 60 · wrapped extra +20 · adjustments extra lines +34 each | §B4/B5 |
| Label/value font sizes | header 18 (min 9) · body 28 (min 14) · label rows 20 (min 10) · tiny min 4 · toggle min 4, max 25 · tier line 18 · heading max 26 min 6 | §B4 |
| Avatar share / edge / gap | width share 0.25 of card width · edge 6×scale · gap 6×scale | Profile rows + header icon |
| Header icon | 38 full size · hidden below card width 110 · spacing 10×scale² · margin 40×scale² | §B4 |
| Scrollbar | width min(15, 8 % of card width) · handle inset 6 | §B4 |
| Scroll fade | softness 28 · edge tolerance 0.5 | §B4 |
| Divider thickness | 1/canvas scale factor | §B4 |
| Activity punch | scale 1.05 · out 0.08 s · back 0.14 s · hold lit 0.1 s · fade 0.08 s · name tint 0.6 | §B4 |
| Mic glow | lights at level 0.25 · full half-punch at 0.9 | §B4 |
| Mic meter | range 40 dB · fall 1.5/s · noise-floor rise 3 dB/s · recent-peak fall 60 dB/s · loud = ≥15 dB over floor and ≥ sensitivity · silent −160 dB | §B6 |
| Tap claim | loud enough ≥ loudest − 15 dB · same-device siblings: either silent or peaks within 15 dB · sibling confirm wait 0.05 s | §B6 |
| Double tap | second loud tap 0.1–1.0 s after the first | §B6 |
| Axis activity | single-axis ≥ 0.2 · vector ≥ 0.25 from last reported | §B6 |
| Note speed stepper | step 0.5 · range 0–100 | Highway screen |
| Track length stepper | step 0.1 · range 0.1–10 (stepper) | Highway screen |
| Number format | `0.0###` (current culture) | Stepper/summary values |
| Step rounding | 3 decimal places before clamping | Steppers |
| Microphone sensitivity setting | default 2 dB, range −50…50 | Global setting read by metering |
| Vocal monitoring setting | default 0.7, range 0–1 | Global setting read by metering |
| Border palette | 8 colors (§B3) | Stepper wrap |
| Pool caps | Button 192 · Ready 32 · Meter 224 · others 256 · Instrument/SmallButton unpooled | §B4 |
| Difficulty fallback cap | ExpertPlus (5) | §B6 |

### B9. Visual assets

Pixel-exact recreation needs these in-repo assets (paths relative to the project root):

- **Prefabs:** `Assets/Prefabs/Menu/Overshell/Overshell.prefab` (strip root, footer, join-slot template), `OvershellColumn.prefab` (card), `OvershellItem.prefab`, `OvershellItemGreen.prefab`, `OvershellItemSmallRed.prefab`, `OvershellProfileItem.prefab`, `OvershellInstrumentItem.prefab`, `OvershellMeterItem.prefab`, `OvershellStepperItem.prefab`, `OvershellModifierItem.prefab`. The item prefabs are variants: plain/instrument/meter/stepper/profile derive from one shared difficulty-item prefab (`Assets/Prefabs/Menu/DifficultySelect/DifficultyItem.prefab` via `OvershellItem`); the green ready row derives from `DifficultyItemGreen.prefab`; the small-red row from `DifficultyItemSmallRed.prefab`; toggles from `ModifierItem.prefab`. The card derives from `Assets/Prefabs/Menu/Common/PlayerCard.prefab` plus the shared `Scrollbar.prefab`.
- **Sprites:** `Assets/Art/Menu/Common/RoundedSquare.png` (card/join-slot border+background), `Circle.png` (avatar masks), `SelectedItem.png` (selected row background), `Assets/Art/Menu/DifficultySelect/DifficultyItem.png` and `DifficultyItemGreen.png` / `DifficultyItemRed.png` (row backgrounds in the shared designs), `Assets/Art/Menu/Common/MenuHeader.png` (header gradient), `Toggle.png` (switch on/off), `InstrumentIcons.png` (per-mode header icons), `ProfileGeneric.png` and `ProfileBot.png` (fallback avatars), `Assets/Art/UI/Settings/ScrollBarDots.png` + `Input_Button.png` + `Assets/Art/Menu/Common/ScrollbarBackground.png` (scrollbar).
- **Font:** `Assets/Art/Fonts/RedHatDisplay/RedHatDisplay-Bold.asset` (with its shared material) for every text.
- **Difficulty ring template:** supplied by the song-setup host in song mode only (the difficulty-select screen's ring); used to render instrument tiers on the Main instrument row. Menu-strip mode has no ring template and shows no rings.
- **Data files:** `border_colors.json` beside the profiles file (per-profile border-color picks); the profiles file itself (`profiles.json`) and the bindings file hold everything in §B2. No other external assets are required.

### B10. Invariants and acceptance scenarios

**Invariants (must hold in every mode × toggle combination):**

1. Exactly one card per seated player; seat order is the one canonical player order (gameplay order, leader, tap owner all agree with it).
2. Seat count = max(4, occupied + (0 while anyone is joining else 1)); empty seats trail at the end; a player's remembered seat survives strip rebuilds within the process but isn't persisted.
3. A card is collapsed/ready only when Playing and on Main; Joining/Picking/SittingOut cards always read expanded with readiness Open.
4. A ready card is never editable (instrument/difficulty/adjustments/settings/microphones disabled) and its readiness is silently withdrawn whenever a blocker appears for it (vocalists on band changes; mic loss on device changes).
5. The band starts iff every occupied card is decided and at least one is Ready; Confirm is enabled iff some card is neither Stuck nor LockedSittingOut. Empty band never starts and never enables Confirm.
6. Only the vocal leader's chart preference is ever written; followers' saved preferences are untouched, and their effective chart always equals the leader's resolved chart.
7. Profile picks never leave a profile held by two seated non-joining controller cards; controllerless/bot/replay holders are displaced (swap) or leave, never duplicated.
8. A profile's saved modifiers are restored at card (re)start; session-only modifier sharing (at song start) never alters the saved selection.
9. At most 7 microphones count against a profile (held + missing) for readiness; tap claims respect that same limit for the claimant (with the saved-binding exception in §B6).
10. While anyone listens for mic taps, held mics are muted and only the first listening card in seat order can claim; ambient metering never claims.
11. Input permissions: a player with overshell control off never drives their card by gamepad (mouse still can); a player with menu control off never drives menus or exits song setup, and Green opens their own card instead (menu-strip mode).
12. Hidden/closed/dialog-showing/song-starting states swallow card input, joins, and seat clicks.
13. Difficulty fallback never invents a difficulty outside Beginner…Expert+; the saved fallback difficulty is only overwritten by an explicit pick.
14. Every number, string, and color on screen traces to §B3–B9 — no other visible text or colors exist.

**Acceptance scenarios:**

1. *Open menu-strip at Main Menu with 2 players, one remembered in seat 3:* strip shows 4 seats, players in seats 1(collapsed) and 3, two join slots, footer raised by 54. Moving to Music Library changes nothing on the strip.
2. *Press a button on a new controller:* joining card appears at the first empty seat on the profile picker (device name label on top), focus on first profile row; picking a free profile lands collapsed on Main (menu-strip) — in song mode lands per initial-setup rules.
3. *Pick a profile held by a seated controllerless player:* the two swap profiles, each keeps their live controller, both cards reset; profiles saved.
4. *Pick a bot's profile:* bot card leaves its seat; picker takes the profile.
5. *Song mode, 1 human ready + 1 undecided:* no start; ready card collapsed and locked; unreadying the ready card expands it; when the second card readies, the strip slides out (0.3 s wait + 0.3 s slide) and gameplay loads.
6. *Song mode, vocals card with no vocals part in song:* top blocker label "No vocals part" replaces Ready; card counts SittingOut; band can start with the other ready card.
7. *Two singers:* first singer picks Harmony; second singer's picker shows only the Harmony chart row, instrument row reads "Harmonies (following \<name\>)"; starting applies the leader's modifiers session-only to the follower.
8. *Harmony pick on a solo-only song:* instrument row shows the solo chart name with "(fallback)".
9. *Mic tap claim:* singer A opens Microphones; tap free mic → claimed for A (bindings saved, meter row appears with live fill); double-tap B's held mic while B ready → rejected; unready B, double-tap → taken.
10. *Mic removal:* first pick on a held mic row arms red "Remove \<name\>?"; moving selection away disarms; second pick removes and saves bindings.
11. *Career bot in a career song:* card starts locked "Skipping This Song" (disabled), picker refuses to open, Confirm disabled if it's the only card; with a ready human, song starts and the bot sits out.
12. *Seat move:* Position → Move Right swaps with neighbor, order saved, focus stays on Move Right if still movable; cannot move into the spare seat or past the ends.
13. *Stepper editing:* Confirm on Note Speed starts editing (cyan value); Up increases by 0.5 (clamped 100, rounded to 3 dp); Back exits editing without leaving Highway; Left/Right step while selected even without editing.
14. *Border color:* stepper wraps Magenta→…→Blue→Orange; card border recolors immediately in all modes; reopening shows the saved pick (sidecar file).
15. *Hide:* open Settings from a menu → strip hides, joining cards cancelled, open cards collapse; close Settings → strip returns with the same seats.
16. *Permissions:* profile with Menu Control off — Green in a menu opens their card instead of activating the menu item; their Back in song mode does not exit setup. Overshell Control off — their gamepad presses do nothing to their card; mouse clicks still work.
17. *Join limits:* with 32 players seated, join slots read "Full (32 of 32)" and device presses join nothing; with 7 mics (held+missing) the mic prompt/blocker shows the limit text.
18. *Difficulty fallback:* saved fallback Expert on a song charting only up to Hard → current difficulty resolves to Hard; explicit pick of Medium writes both fields and persists.
19. *Controllerless click-join (song mode):* clicking "Press to Join" seats a joining card on the profile picker (no device label); picking a profile switches it to Vocals and plays immediately (no instrument picker after the pick); in menu-strip mode a pick initializes it collapsed.
20. *Empty band / dialog:* with no players, Confirm stays disabled and nothing starts; while a dialog shows, card keys and seat clicks do nothing.
21. *Stuck picker:* a card pushed onto the Instrument screen with nothing playable counts as sitting out but disables Confirm (Stuck), while the same card on its home instrument screen does not disable Confirm.
22. *Missing mic:* vocals card with a saved-but-unconnected mic shows the red "N of M bound microphones…" warning on Main and "Missing" row on the Microphones screen; readying is blocked at the microphones row.
23. *Activity feedback:* pressing any button on a seated player's controller punches their header and lights the border full color while held; mic sound ≥ 0.25 does the same with half-punch scaling; axis wiggle under threshold does nothing.
24. *External player changes:* a player joining outside the overshell gets a card initialized per §B6; removing them externally frees the seat and forgets their remembered seat.

---

## Part C — Draft Architecture

Clean-room draft derived only from Parts A/B, then refined against hard external integration constraints (serialized host construction, framework routing contracts, live-object persistence, existing caller surface, standing rules). All type/member names below are proposed fresh names from that spec's vocabulary; only external provider types/operations are real. Refinements are recorded in the table at the head of C2; every Stage-1 open choice was resolved there by a cited constraint, so nothing remains provisional.

### C1 Boundaries and responsibilities

**Outside the feature** (named only as Parts A/B name them functionally):

- Menu host: opens/closes/re-evaluates menu-strip mode from the top-most menu, settings/filters panels, and scene disable (§B1, §A1).
- Song-setup host: opens song mode with the song choice, difficulty-ring template, start action and exit action (§B1).
- Menu input: song-mode navigation scheme, menu-strip input interceptor ahead of the menus, song-start input blocker (§B1, §A5).
- Player/profile/device store: live players, persisted profiles, controllers, bindings, microphones, ignored devices, preset containers, machine settings, dialog state, keyboard-player state, help bar and bottom-inset surfaces, avatar files (§B2, §B1).
- Song charts: instruments/difficulties charted per song, vocal-chart availability and tier intensity (§B2, §B6).
- Localization and toasts: every visible string (§B7); the ignore-device toast (§B7).

**Inside, grouped by role** (group labels are prose filing labels only, never type-name suffixes). One responsibility line per group:

| Group | Types (C3) | Responsibility |
|---|---|---|
| Hosts and lifecycle | OvershellStrip | Owns strip mode and open/hide/close/song-start lifecycle, is the Unity composition root in `Awake`, routes keys, and drives the strip-level view (§A1, §A3, §B1) |
| Band session and seats | Band, SeatMemory, JoinQueue | Owns seats/focus/cards, remembered seats, and the once-per-frame device-join queue (§B6 seating, §B6 joining) |
| Card rules and transitions | Card, OptionRules | Card owns one player's phase/screen/selection state and its key/row actions; OptionRules holds the pure pickability, options-collection and difficulty-fallback rules (§B6, §B5) |
| Screen builders | ScreenRows | Builds the shown screen (rows, texts, defaults) for a card from band/outside/options facts (§B5) |
| Views | StripView, CardView, RowView, JoinSlotView, RowPools | Render strip/cards/rows/join slots, fitting, scrolling, pooling and all motion (§B4, §B6 timings) |
| Live signals | MicMetering, DeviceActivity | Meter microphones and detect taps; report raw controller activity for header punches (§B6 metering, §B6 activity) |
| Outside calls | BandOutside | The single bound object through which the feature reads live outside facts and writes saves/player operations/start/exit (§B2) |

Boundary sketch (ownership is not obvious for swaps and taps):

```text
menu host / song-setup host ──► OvershellStrip ──► Band ──► Card ──► BandOutside (reads+saves)
                                     │              ▲        ▲
mic taps (MicMetering) ──► Band.ClaimTappedMic ─────┘        │
CardView ◄── Card.Changed        RowView ──► Card.HandleRowPick/HandleRowHover
```

### C2 Wiring and ownership edges

**Stage-2 refinement table** (item → disposition → hard-constraint citation; annex = integration-constraints record):

| Item | Disposition | Constraint |
|---|---|---|
| `BandOutside()` parameterless (O1) | keeps, † removed | All providers are static/singleton surfaces (player container, settings, navigator, help bar, dialog, mic watcher, preset containers) — annex "live external services" |
| Id-string parameters/properties (`playerId`, `profileId`, `deviceId`, `micId`) | refined to live external objects (`YargPlayer`, `YargProfile`, `InputDevice`, `MicDevice`) | Identity model: profiles/players/devices are live references, mutated then saved; copies cannot write back — annex "identity & persistence" |
| `ProfileFacts`/`PlayerFacts` leaves | refined away: rules read the live profile/player objects | Same identity constraint; also standing rule (no hand-synced copies) |
| `MicFacts`, `RawDeviceFact`, `DrainRawDeviceEvents`, `PollDevices` | refined away: metering holds live mic devices; activity subscribes to the global raw-input event hooks | Bass device API + InputSystem global hooks are the only real sources — annex |
| `SeatMemory` as strip instance field (O2), keyed by player id (O7) | refined: static, keyed by the live player object (Phase-4 decision D3, superseding an initial profile-id refinement: existing tests construct null-profile players, and settle re-saves under recreated players after swaps) | §B6 process-lifetime seat memory must survive strip rebuilds in a new menu scene (static); key identity recorded in `docs/overshell-refactor.md` |
| `OvershellStrip` merged host+view | refined: split into `OvershellStrip` (host) + serialized `StripView` component on the strip root | Serialized construction: the real strip prefab root carries host and presenter as separate components with serialized templates |
| `OpenSong(SongChoice)`; percent on the leaf (O3) | refined: `OpenSong(choice, ringTemplate, startSong, exitMenu)`; leaf keeps songs/current/career only | Existing caller surface: the song-setup host clamps its own typed percent inside its start action |
| `HandleSongKey` returning bool | refined to void | Navigator scheme handlers are void; only the menu-strip interceptor returns bool — annex routing contracts |
| `StripKey.PlayerId` (O4) | refined to nullable live player | Navigation contexts carry the player (or none for keyboard/mouse) |
| Ring template cloned per row (O5) | refined: pass the held template to the rings component at each render | The rings component's show-tiers operation is the named provider; template lifetime is the host's |
| Per-view `Update` tweens (O6) | refined to the project's tween library on unscaled time | DOTween is the available tween provider — annex |
| `RowView : MonoBehaviour` | refined to a plain holder over the shared row components | Row prefabs are variants carrying shared item/toggle scripts; recreation must compose over them, not replace them |
| `RowPools(templatesByKind)` | refined: pools created by `StripView` in `Awake`; templates supplied per borrow from the card prefab's serialized refs | Serialized construction constraint |
| `OptionRules` static with `BandOutside` re-passed; `ScreenRows()` parameterless | refined: both constructed once with `BandOutside` (`ScreenRows` also `Band`) | Stage-1 coherence: bound-once reads; the builder must reach the data it renders |
| `ShownRow` payload | refined: add `PickKind` + payload fields (C4) | Stage-1 coherence: a pick must carry what its handler needs (§B5) |
| Caller surface `Hide/Unhide`, strip pixel height, join-strip height 54 | refined: added/renamed members | Existing callers (menu manager, music library spacer, inset) require exactly this surface — annex |
| `Band.MoveSeat` void; `MoveFocusTo`; `HandleSeatClicked`/`FocusSeat` with no edge | refined: `MoveSeat` returns bool; `FocusCard(Card)`; orphan members removed | Stage-1 coherence audit |

#### (a) State ownership — exactly one sole owner per item

| Mutable state | Sole owner | Everyone else |
|---|---|---|
| Strip mode (Closed/MenuStrip/MenuStripHidden/Song/SongStarting, §B3), visibility, song-starting flag | OvershellStrip | reads `Mode` (§A1, §B1) |
| Current song choice, ring template, start/exit actions | OvershellStrip (holds the SongChoice leaf, §B1) | cards read `Card.Songs` |
| Seat list, seat count, trailing empties, focused seat (§B6) | Band | reads `Seats`/`FocusSeatIndex`, acts via Band verbs |
| Remembered seat per player, process lifetime (§B6) | SeatMemory | Band reads/writes through it |
| Join queue of pending devices (§B6) | JoinQueue | OvershellStrip drains it once per frame |
| Per-card phase, readiness, locked-sitting-out (§B3, §B6) | Card | reads properties; Band recomputes classification from them |
| Per-card screen stack top, opener row for pop-refocus (§B5) | Card | CardView reads `Screen`/`OpenerRow` |
| Per-card selected row key, editing stepper key (§B5, §A4) | Card | CardView mirrors it into row visuals |
| Per-card pending mic removal mic id (§B5, §B6) | Card | ScreenRows reads it to arm the row |
| Per-card profile id, join device, click-joined flag, live/dropped controller binding (§B6 profile pick) | Card (applied only by Band during a pick) | reads properties |
| Collected options (possible modifiers, difficulties, pickables) + version (§B6) | CardOptions instance, replaced whole by Card | read-only |
| Live profile/player/device/mic objects, persisted profile fields (§B2) | the outside store (live references); BandOutside is the access surface, never a copy owner | cards/band read the live objects each use and mutate them before saving through BandOutside |
| Mic levels, noise floors, recent peaks, tap history, listening set (§B6) | MicMetering | reads `Levels`/`LevelForPlayer` |
| Raw device last-reported values, held-button state (§B6) | DeviceActivity | receives press/cleared events |
| Card fit/scroll/truncation state, punch/lit visual timers (§B4) | CardView | StripView calls `FitCard`/`SetActivityLit` |
| Seat rects, join-slot/card slide tweens, strip slide-out tween (§B4, §B6) | StripView | — |
| Pooled row views per kind (§B4) | RowPools | CardView borrows/returns |
| Avatar texture bound to a row (§B4) | RowView while bound; destroyed at rebuild | — |
| Confirm-enabled value, footer-lift pixel value (§B1) | OvershellStrip computes; BandOutside applies to outside surfaces | reads `Band.ConfirmEnabled` |

#### (b) Assembly and lifetime (Unity-native, one composition root)

1. `OvershellStrip.Awake` (serialized host refs on the strip prefab: the `StripView` component and footer rect): construct `BandOutside` first (parameterless — every provider behind it is static), then `Band`, `JoinQueue`, `OptionRules`, `ScreenRows`, `MicMetering`, `DeviceActivity`, in that dependency order; `SeatMemory` is static and needs no construction (§B1, §B2). `StripView.Awake` creates the row-pool root and `RowPools`; `StripView.Bind(...)` is then called by the host with the constructed objects.
2. Subscribe: `StripView` subscribes `Band.CardAdded` (instantiate a `CardView` from the serialized card template, inheriting a replaced join slot's rect, bind it, subscribe `Card.Changed` → rebuild), `Band.CardRemoved` (dismiss the view), `Band.SeatingChanged` (settle/shift seats, assign join slots, sorting), `Band.FocusChanged` (border focus colours), `Band.CardsChanged` (sorting order); host subscribes `MicMetering.TapHeard` → `Band.ClaimTappedMic` and `DeviceActivity.ButtonPressed/HeldCleared` → that card's `CardView.Punch/SetActivityLit` (through `StripView`'s card lookup); seating changes also drive `MicMetering.SyncListening` and confirm recompute (§B4, §B6).
3. Per frame: `OvershellStrip.Update` routes queued raw song-mode key events, drains `JoinQueue` while joins are clickable, then `MicMetering.UpdateMetering`; `StripView.Update` refits on resize; `DeviceActivity` is event-driven off the global raw-input hooks (subscribed only while listening, §B6); each `CardView` pulls its mic level from `MicMetering.LevelForPlayer` in its own `Update` (§B6, §B4).
4. Open paths install exactly one outside contract (song navigation scheme, menu interceptor, or none) and remove it on close; song start pushes the start blocker (§B1).
5. `OnDestroy` reverse order: remove navigation/blocker → unsubscribe every event above (including `StripView`'s) → `Band.DisposeAllCards` → `StripView.ShutdownViews` → `RowPools.DisposeAllPools` → `JoinQueue.Clear`. Close (not destroy) discards cards/views but keeps `RowPools` and the static `SeatMemory` alive on the shared strip instance (§A3, §B1).

#### Edges per type

- **OvershellStrip**: menu host calls `OpenMenuStrip/Hide/Unhide/CloseStrip`; song-setup host calls `OpenSong(choice, ringTemplate, startSong, exitMenu)/CloseStrip`; outside navigation scheme calls `HandleSongKey`; menu interceptor calls `HandleMenuKey`; join-slot click (via `StripView.JoinClicked`) calls `HandleJoinSlotClicked`; any card-affecting change ends at `CheckSongStart` + `BandOutside.SetConfirmEnabled` (§A5, §B1).
- **StripView**: created by Unity from its serialized component; `Bind` subscribes every `Band` event above; instantiates `CardView`s and `JoinSlotView`s from serialized templates, owns seat rects/slides/sorting/refit and the `RowPools`; exposes card lookup to the host (§B4).
- **Band**: cards call `Band.PickProfile/MoveSeat/RemoveCard` directly (owned back-ref from card to its band, created by Band — the one permitted cycle); Strip calls `Band.JoinDevice/ClickJoinSeat/Initialize/SettleSeats` (§B6).
- **Card**: `CardView` calls `HandleRowPick/HandleRowHover/HandleHeaderClicked`; Strip calls `HandleKey` after permission routing; Card calls `BandOutside.SaveProfiles/SaveMicBindings` only where §B2 mandates immediate saves (§B5, §B2).
- **OptionRules**: constructed once with `BandOutside`; called by Band/Card; returns a whole `CardOptions` (§B6).
- **ScreenRows**: constructed with `BandOutside` + `Band`; `CardView.Rebuild` calls `ScreenRows.For(card)`; builder reads leader/blocker/classification through Band, never writes (§B5, §B6).
- **BandOutside**: constructed once in `Awake` with no arguments (all providers static); sole outside read/write surface for profiles, players, mics, presets, songs, settings, dialog, help bar, navigation contracts, joins (§B2).
- **MicMetering**: reads live mic devices (held devices from players, free devices opened through `BandOutside.OpenFreeMic`) per frame in metered modes only; publishes `TapHeard`; Strip drives `SyncListening/SetStripShowingCards` on screen/seat/mode changes (§B6).
- **DeviceActivity**: subscribes the global raw-input hooks while listening; publishes per-card press/cleared (below).
- **CardView**: subscribes its Card's `Changed` → `Rebuild`; borrows rows from `RowPools`; calls Card pick/hover/header verbs (§B4, §B5).
- **RowView**: plain holder over a shared row component; component selection/click events → CardView → Card verbs; stepper left/right half supplies −1/+1 (§B5).
- **JoinSlotView**: click → `StripView.JoinClicked` → host (subscribed at creation, removed at disposal) (§A5).
- **RowPools**: created by `StripView`; CardView borrows/returns with templates from the card prefab; caps and destroy-overflow per §B4.
- **JoinQueue**: Strip enqueues raw devices from the unclaimed-device hook; drain calls `Band.JoinDevice` in order (§B6).
- **SeatMemory**: static; Band reads at open, writes on every seating change, forgets only on external player removal (§B6, §A3).

#### Open choices — all resolved in Stage-2 refinement (see table at head of C2)

O1 parameterless `BandOutside` (static providers) · O2 static `SeatMemory` surviving strip rebuilds · O3 song-speed percent stays inside the host's start action (leaf trimmed) · O4 nullable live player on `StripKey` from the navigation contexts · O5 template passed to the rings component per render, never cloned by cards · O6 project tween library on unscaled time · O7 seat memory keyed by live player object (Phase-4 decision D3). No design point remains underdetermined by the rules plus constraints; anything not pinned above is an implementation detail below the signature level.

**Phase-4 completions folded into this draft** (recorded in `docs/overshell-refactor.md` D5): `Band.Open/Songs/ChangeInputMode/VocalChartFor/CardFor` seams; Card computed state properties; the `CardDisplay` view-operations interface a Card drives (Phase-4 decision D1: Card merges state+actions and reaches its view only through this interface, registered at bind); `Card.Changed(card, newScreen)` carrying rebuild mode; `SeatingChanged(SeatChange)` payload; `ScreenRows` bound into `StripView.Bind`/`CardView.BindCard`; `OvershellStrip.CanvasScaleFactor`; the `InitialSetup` leaf; `BandOutside` wrappers for the shared selection-rule helpers. `StripView.TickMicrophones` was removed: each `CardView` polls its mic level in its own `Update` (§B4).

### C3 Proposed core types/signatures

Traceability citation sits in each heading. MonoBehaviour presenters list serialized refs by role in prose here and in C6, not as public fields: **OvershellStrip** — strip-view component, footer rect (§B1). **StripView** — card template, join-slot template, strip canvas, seat-row rect (§B4). **CardView** — border image, background image, header gradient, header icon, heading text, viewport/scroll rect, options content rect, scrollbar track/handle, eight row templates by kind (§B4). **RowView** — plain holder over a row's shared components (item or toggle, divider, avatar image, meter fill, rings root) (§B4). **JoinSlotView** — border, background, centre text, add-tab text, button (§B4). External types named below (`YargPlayer`, `YargProfile`, `InputDevice`, `MicDevice`, `SongEntry`, `Instrument`, `Difficulty`, `GameMode`, `Modifier`, `DifficultyRing`) are the shared-core/host types from §B2/§B3.

#### OvershellStrip — host and composition root (§B1, §A3, §B4)

```csharp
public sealed class OvershellStrip : MonoBehaviour {
    public const float JOIN_STRIP_HEIGHT = 54f;
    public static float CanvasScaleFactor(UnityEngine.Canvas canvas);
    public StripMode Mode { get; }
    public Band Band { get; }
    public SongChoice Songs { get; }
    public bool IsStripVisible { get; }
    public float StripHeightPixels { get; }
    public void OpenMenuStrip();
    public void OpenSong(SongChoice songs, DifficultyRing ringTemplate, Action startSong, Action exitMenu);
    public void Hide();
    public void Unhide();
    public void CloseStrip();
    public void HandleSongKey(StripKey key);
    public bool HandleMenuKey(StripKey key);
    public void HandleJoinSlotClicked(int seatIndex);
    public void CheckSongStart();
    public void CancelSongStart();
    private void Awake();
    private void Update();
    private void OnDestroy();
}
```

#### StripView — strip-level view: seats, card views, join slots, slides (§B4, §B6)

```csharp
public sealed class StripView : MonoBehaviour {
    public event Action SlideOutFinished;
    public event Action<int> JoinClicked;
    public DifficultyRing RingTemplate { get; }
    public bool HasCards { get; }
    public void Bind(Band band, BandOutside outside, MicMetering metering, DeviceActivity activity, ScreenRows rows);
    public void Show(DifficultyRing ringTemplate);
    public void SetVisible(bool visible);
    public void SetFooterVisible(bool visible);
    public CardView CardViewOf(Card card);
    public void BeginSongSlideOut();
    public void CancelSongSlideOut();
    public void ShutdownViews();
    private void Awake();
    private void Update();
    private void OnDestroy();
}
```

#### Band — seats, focus, cards, band rules (§B6, §A4, §A2)

```csharp
public sealed class Band {
    public Band(BandOutside outside, OptionRules rules);
    public SongChoice Songs { get; }
    public void Open(SongChoice songs);
    public void ChangeInputMode(Card card, GameMode mode);
    public VocalChartInfo VocalChartFor(Card card);
    public Card CardFor(YargPlayer player);
    public bool IsShowingCards { get; }
    public IReadOnlyList<Card> CardsInSeatOrder { get; }
    public IReadOnlyList<Seat> Seats { get; }
    public int OccupiedCount { get; }
    public int FocusSeatIndex { get; }
    public Card FocusedCard { get; }
    public bool AnyoneJoining { get; }
    public bool CanAcceptJoins { get; }
    public bool CanStart { get; }
    public bool ConfirmEnabled { get; }
    public Card TapOwner { get; }
    public event Action<SeatChange, bool> SeatingChanged;
    public event Action CardsChanged;
    public event Action FocusChanged;
    public event Action<Card> CardAdded;
    public event Action<Card> CardRemoved;
    public Card AddPlayerCard(YargPlayer player, InputDevice joinDevice);
    public bool RemoveCard(Card card, bool forgetRememberedSeat);
    public void Initialize(Card card);
    public ProfilePickResult PickProfile(Card picker, YargProfile target);
    public bool JoinDevice(InputDevice device);
    public bool ClickJoinSeat(int seatIndex);
    public bool MoveSeat(Card card, int direction);
    public void SettleSeats();
    public bool FocusCard(Card card);
    public bool MoveFocusBy(int delta);
    public Card LeaderFor(Card card);
    public bool IsFollowingLeader(Card card);
    public ReadyBlocker BlockerFor(Card card);
    public CardClassification ClassificationOf(Card card);
    public bool CountsAsSittingOut(Card card);
    public void UnreadyBlockedVocalists();
    public void ClaimTappedMic(MicDevice mic, bool isDoubleTap);
    public void NotifyCardChanged(Card card);
    public void FinalizeSongStart();
    public void DisposeAllCards();
}
```

#### Card — one player's state and card-local actions (§B3, §B5, §B6)

```csharp
public sealed class Card {
    public Card(Band band, SongChoice songs, YargPlayer player, InputDevice joinDevice);
    public Band Band { get; }
    public SongChoice Songs { get; }
    public YargPlayer Player { get; }
    public InputDevice JoinDevice { get; }
    public bool IsControllerlessClickJoin { get; }
    public CardPhase Phase { get; }
    public CardReadiness Readiness { get; }
    public ScreenId Screen { get; }
    public ScreenId HomeScreen { get; }
    public bool IsLockedSittingOut { get; }
    public bool IsJoining { get; }
    public bool IsReady { get; }
    public bool IsCollapsed { get; }
    public bool IsExpanded { get; }
    public bool IsAtHome { get; }
    public bool IsAtTopLevel { get; }
    public bool HasChosenInstrument { get; }
    public bool IsOnMicrophonesScreen { get; }
    public bool UsesMicrophones { get; }
    public CardOptions Options { get; }
    public RowKey? Selection { get; }
    public RowKey? OpenerRow { get; }
    public RowKey? EditingStepper { get; }
    public object PendingMicRemoval { get; }
    public CardDisplay Display { get; }
    public event Action<Card, bool> Changed;
    public void AttachDisplay(CardDisplay display);
    public void ClearPendingMicRemoval();
    public bool HandleKey(StripKey key);
    public void HandleRowPick(ShownRow row, int stepDirection, bool toggleOn = false);
    public void HandleRowHover(ShownRow row, bool fromMouse);
    public void HandleHeaderClicked(bool clickedHeader);
    public void ShowScreen(ScreenId screen, RowKey? openerRow);
    public void PopScreen();
    public void FinishMicSetupAndPop();
    public void ResetToHome();
    public void ToggleReady();
    public void Unready();
    public void Expand();
    public void Collapse();
    public void DropOut();
    public ProfilePickResult PickProfile(YargProfile target);
    public void AttachToProfile(YargPlayer player, InputDevice joinDevice);
    public void ApplyStart(CardPhase phase, CardReadiness readiness, CardOptions options, bool lockedSittingOut);
    public void ReplaceOptions(CardOptions options);
    public void Refresh();
}
```

#### CardDisplay — the view operations a Card drives (§B4, §B5; registered at bind, implemented by CardView)

```csharp
public interface CardDisplay {
    RowKey? SelectedRowKey { get; }
    RowKey? EditingRowKey { get; }
    bool SelectedIsStepper { get; }
    float TopEdge { get; }
    void SelectNext(bool isRepeat);
    void SelectPrevious(bool isRepeat);
    void ConfirmSelected();
    void SelectRow(RowKey? key);
    void StepSelectedStepper(int direction);
    bool StopEditing();
    void BeginEditingSelected();
    void Fit(bool collapsed);
    void AnimateFromTopEdge(float topEdge);
    void SlideDownAndCollapse(Action onComplete);
}
```

#### SeatMemory — remembered seats, memory only (§B6, §A3)

```csharp
public static class SeatMemory {
    public static bool TryRememberedSeat(YargPlayer player, out int seatIndex);
    public static void Remember(YargPlayer player, int seatIndex);
    public static void Forget(YargPlayer player);
}
```

#### JoinQueue — pending device joins, drained once per frame (§B6 joining)

```csharp
public sealed class JoinQueue {
    public JoinQueue(BandOutside outside, Band band);
    public int Count { get; }
    public void EnqueueDevice(InputDevice device);
    public void Drain(Func<bool> canJoinNow);
    public void Clear();
}
```

#### OptionRules — pure per-card/song rules (§B6)

```csharp
public sealed class OptionRules {
    public OptionRules(BandOutside outside);
    public IReadOnlyList<Instrument> SongInstruments(SongChoice songs);
    public CardOptions Collect(Card card);
    public Difficulty DifficultyFallback(Difficulty desired, IReadOnlyList<Difficulty> possible);
    public bool IsPickable(Card card, Instrument instrument, bool playableOnly);
    public bool CanPlayChartEverySong(PartyVocalsChartPreference preference, SongChoice songs);
    public VocalChartSelection ResolveChart(PartyVocalsChartPreference preference, SongFacts song);
    public IReadOnlyList<Modifier> PossibleModifiers(GameMode mode, Instrument instrument);
    public bool EnginePresetAllowed(Guid presetId, GameMode mode);
    public bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone);
    public bool CanGetMicrophone(Card card);
}
```

#### ScreenRows — builds one shown screen (§B5)

```csharp
public sealed class ScreenRows {
    public ScreenRows(BandOutside outside, Band band);
    public ShownScreen For(Card card);
}
```

#### BandOutside — single bound outside read/write object (§B2)

Parameterless: every provider behind it is a static or singleton surface (player container, bindings saver, border-color store, ignored-device store, preset containers, mic watcher, settings, navigator, help bar, dialog, localization, toasts). Player create/dispose through here increment the own-changes suppression counter for the duration of the call, so the band's external add/remove reactions ignore its own operations however deeply nested.

```csharp
public sealed class BandOutside {
    public BandOutside();
    public IReadOnlyList<YargProfile> Profiles { get; }
    public IReadOnlyList<YargPlayer> Players { get; }
    public IReadOnlyList<InputDeviceInfo> ConnectedMicrophones { get; }
    public MachineSettings Machine { get; }
    public bool DialogShowing { get; }
    public bool KeyboardPlayerConnected { get; }
    public bool SuppressingOwnPlayerChanges { get; }
    public bool IsProfileTaken(YargProfile profile);
    public YargProfile ProfileForDevice(InputDevice device);
    public bool IsControllerTaken(InputDevice device);
    public bool IsIgnored(InputDevice device);
    public InputDevice JoinableDevice(InputDevice rawDevice);
    public bool HasBindingsFor(YargPlayer player, GameMode mode);
    public IReadOnlyList<MicDevice> HeldMicrophones(YargPlayer player);
    public IReadOnlyList<SerializedMic> MissingMicrophones(YargPlayer player);
    public bool IsMissingMicrophone(YargPlayer player);
    public SongFacts SongFactsFor(SongEntry song);
    public IReadOnlyList<PresetFacts> Presets(PresetKind kind);
    public UnityEngine.Texture2D AvatarTextureFor(YargProfile profile);
    public UnityEngine.Sprite ModeIconFor(GameMode mode);
    public string Text(string key, params object[] args);
    public string DisplayMicName(string rawName, MicId micId);
    public bool CanPickInstrument(SongEntry song, YargPlayer player, Instrument instrument, bool canGetMicrophone);
    public void CollectSongInstruments(SongEntry currentSong, IReadOnlyList<SongEntry> songs, List<Instrument> destination);
    public Modifier CollectPossibleModifiers(YargProfile profile, List<Modifier> possible);
    public void CollectPossibleDifficulties(YargProfile profile, IReadOnlyList<SongEntry> songs, List<Difficulty> possible);
    public void PickInstrumentOnProfile(YargProfile profile, Instrument instrument, IReadOnlyCollection<Instrument> available);
    public string NoPlayableInstrumentsText(YargPlayer player);
    public bool ExceedsVocalMicLimit(YargPlayer player);
    public bool CanPlayVocalChart(IReadOnlyList<SongEntry> songs, VocalChartSelection chart);
    public bool TryResolveVocalChart(SongEntry song, VocalChartSelection requested, out VocalChartSelection effective);
    public VocalChartSelection VocalChartForPreference(PartyVocalsChartPreference preference);
    public string InstrumentDisplayName(Instrument instrument, GameMode mode);
    public string InstrumentLabelWithTier(SongEntry song, Instrument instrument, GameMode mode);
    public string VocalChartLabel(SongEntry song, VocalChartSelection chart, bool available);
    public string AdjustmentsSummary(YargProfile profile, IReadOnlyList<Modifier> possible, Modifier excusable, out int optionCount);
    public string ModifierSummary(YargProfile profile, IReadOnlyList<Modifier> possible, Modifier excusable);
    public string AccessibilitySummary(YargProfile profile, IReadOnlyList<Modifier> possible);
    public bool HasCardAccessibilityOptions(YargProfile profile, IReadOnlyList<Modifier> possible);
    public bool SupportsLeftyFlip(GameMode mode);
    public bool SupportsRangeShifts(GameMode mode);
    public bool IsAccessibilityModifier(Modifier modifier);
    public bool HasNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible);
    public void SetNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible, bool on);
    public bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone);
    public void ApplyModeDefaults(YargProfile profile, GameMode mode);
    public void AnnouncePartChanged(YargProfile profile);
    public void ShareVocalModifiers(YargPlayer leader, IReadOnlyList<YargPlayer> players);
    public bool IsEnginePresetAllowed(GameMode mode, Guid enginePresetId);
    public MicDevice OpenFreeMic(InputDeviceInfo input);
    public bool IsSoundServerInput(InputDeviceInfo input);
    public bool MicAtLimit(YargPlayer player, MicId micId);
    public bool TryClaimFreeMic(YargPlayer player, InputDeviceInfo input, bool matchSavedBinding);
    public bool TransferMic(YargPlayer from, YargPlayer to, MicDevice mic, bool uniqueDevice);
    public void RemoveMic(YargPlayer player, MicDevice mic);
    public void RemoveSavedMic(YargPlayer player, SerializedMic mic);
    public void SaveProfiles();
    public void SaveMicBindings();
    public int BorderColorIndexFor(Guid profileId);
    public void StepBorderColor(Guid profileId, int direction);
    public void IgnoreDevice(InputDevice device);
    public YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices);
    public void AttachJoinDevice(YargPlayer player, InputDevice device);
    public void ResolveMicrophones(YargPlayer player);
    public void DisposePlayer(YargPlayer player);
    public void NotifyProfileChanged(YargProfile profile);
    public void WriteSeatOrder(IReadOnlyList<YargPlayer> playersInSeatOrder);
    public void SetConfirmEnabled(bool enabled);
    public void SetHelpBarLift(float pixels);
    public void ShowToast(string text);
    public void InstallSongNavigation(Action<StripKey> onKey);
    public void InstallMenuKeyInterceptor(Func<StripKey, bool> onKey);
    public void RemoveNavigationContracts();
    public System.IDisposable PushStartInputBlocker();
}
```

#### MicMetering — levels, taps, tap owner sync (§B6 metering/claiming)

```csharp
public sealed class MicMetering {
    public MicMetering(Band band, BandOutside outside);
    public IReadOnlyList<MicLevel> Levels { get; }
    public event Action<MicDevice, bool> TapHeard;
    public void SetStripShowingCards(bool showingCards);
    public void SyncListening();
    public void UpdateMetering(float deltaSeconds);
    public float LevelForPlayer(YargPlayer player);
    public void StopMic(MicDevice mic);
    public void StopAll();
}
```

#### DeviceActivity — raw controller activity, thresholds (§B6 activity, §B4 punch)

```csharp
public sealed class DeviceActivity {
    public DeviceActivity(Band band);
    public event Action<Card> ButtonPressed;
    public event Action<Card> HeldCleared;
    public void SetListening(bool on);
}
```

#### CardView — one card's rendering, fit, scroll, activity (§B4, §B5)

```csharp
public sealed class CardView : MonoBehaviour {
    public Card Card { get; }
    public float PreferredHeight { get; }
    public void BindCard(Card card, MicMetering metering, RowPools pools, ScreenRows rows, DifficultyRing ringTemplate);
    public void Rebuild();
    public void FitCard(bool collapsed);
    public void SetFocused(bool focused, bool keyboardSuppressesFocus);
    public void SetActivityLit(bool held, float micAmount);
    public void Punch();
    public void ScrollSelectionIntoView();
    public void DisposeView();
    private void Update();
    private void OnDestroy();
}
```

#### RowView — one row's rendering and local input (§B4, §B5)

```csharp
public sealed class RowView {
    public RowView(UnityEngine.GameObject root);
    public RowKind Kind { get; }
    public ShownRow Shown { get; }
    public RowKey? RowKey { get; }
    public event Action<RowView, int> PickRequested;
    public event Action<RowView> HoverEntered;
    public void BindRow(ShownRow row, float cardWidth);
    public void SetSelected(bool selected);
    public void SetEditing(bool editing);
    public void SetMeterLevel(float level);
    public void ReturnToPool(RowPools pools);
    public void KillTweens();
    public void PointerDown();
    public void PointerEnter();
}
```

#### JoinSlotView — empty-seat join slot (§B4, §A2)

```csharp
public sealed class JoinSlotView : MonoBehaviour {
    public int SeatIndex { get; }
    public bool IsSpare { get; }
    public event Action<int> JoinClicked;
    public void BindSlot(int seatIndex, bool isSpare, bool bandFull);
    public void RiseFromBelow(float delaySeconds);
    public void SlideOff();
    public void DisposeSlot();
}
```

#### RowPools — per-kind row pools (§B4 pooling)

```csharp
public sealed class RowPools {
    public RowPools(UnityEngine.GameObject poolRoot);
    public RowView Borrow(RowKind kind, UnityEngine.GameObject template, UnityEngine.Transform parent);
    public void Return(RowView row);
    public int PooledCount(RowKind kind);
    public void DisposeAllPools();
}
```

### C4 Leaf contracts and lifecycle

Enum payloads are the shared-core enum types named in §B3; players, profiles, devices, mics, and songs travel as their live outside objects, never as copied ids or facts. Only `RowKey.Item` holds an opaque payload (a live profile/mic or an enum/guid value).

**Leaf fields** (each field traced):

| Leaf | Fields |
|---|---|
| SongChoice (§B1, §B2) | `Songs` (each set song as a live song entry; more than one for setlists), `CurrentSong`, `IsCareer`. Nothing else: the ring template and start/exit actions are host arguments to `OpenSong`, held by the strip while open, and the host's start action owns the song-speed percent (clamped 10–5000 there) |
| CardOptions (§B6) | `Version` (increments on every replacement by Card), `PossibleModifiers`, `ExcusableModifiers`, `Difficulties` (enum order, every-song charted), `SongInstruments` (shared song set), `CurrentDifficulty` kept in sync with the profile's live fields at collect time |
| ShownScreen (§B5) | `Screen`, header kind (ChooseProfile / Bots / ProfileHeader / none) + header profile, `Rows`, `DefaultRow` (nullable `RowKey`; first current-or-default in list order), `Collapsed` |
| ShownRow (§B5, §B4) | `Key` (nullable `RowKey`, stable per screen), `Kind`, `Pick` (a `PickKind`, below), `TargetProfile`/`TargetInstrument`/`TargetDifficulty`/`TargetModifier`/`TargetChart`/`TargetMic`/`TargetMode`/`TargetPreset`/`TargetOpenLane`/`TargetScreen` (each nullable; exactly the one its `Pick` needs), `BuiltDirection` (Move Seat rows; a stepper pick may override with −1/+1), `StepperKind` (nullable), `SettingKey` (nullable, MenuControl/LeftyFlip), `HeaderText`, `BodyText`, `BodyColorHex` (nullable), `AccentColorHex`/`SelectedAccentColorHex` (nullable, e.g. Ignore Device), `IsCurrent`, `IsDefault`, `IsDisabled`, `IsWarning`, `ToggleOn` (nullable), `StepperText`/`StepperMin`/`StepperMax`/`StepperStep` (stepper rows), `RingInstruments`/`RingSelected`/`RingSong` (instrument row, song mode), `BaseHeight` (nullable override), `WrapIfLong`, `AllowTinyText` |
| RowKey (§B5) | `Id` ∈ Ready, Link, MoveLeft, MoveRight, Done, Cancel, DropOut, IgnoreDevice, SittingOut, Profile, Option, Toggle, Stepper, Microphone; `Item` (nullable object: a screen for links, or the live profile/mic/enum/guid the row stands for — object identity for profiles/mics, value equality otherwise, so builders must reuse the same instance) |
| Seat (§B6) | `Index`, `Card` (nullable); mutated only by Band (profile id is derivable through the card) |
| ReadyBlocker (§B6 blockers) | `Text` (localized), `Place` ∈ TopLabel/InstrumentRow/MicrophonesRow |
| StripKey (§A5, §B5) | `Kind` ∈ Up/Down/Left/Right/Confirm/Back/Start, `Player` (nullable live player; null = keyboard/mouse), `IsHeldRepeat` |
| MicReading (§B6) | `Db`, `RecentPeakDb`, `TapKind` ∈ None/Tap/DoubleTap, `IsSilent` (Db ≤ −160) — one frame's reading of a live mic device, produced inside `MicMetering` |
| MicLevel (§B6) | `Mic` (live device or free input), `Level` (0–1), `NoiseFloorDb`, `RecentPeakDb`, `LastLoudTapSeconds`, `PendingSinceSeconds` (nullable), `IsFree` |
| VocalChartInfo (§B6) | `Leader` (card), `IsLeader`, `EffectiveChart` (after resolution/fallback), `IsFallback`, `FollowingName` (nullable), `PlayableEverySong` |
| InitialSetup (§B6) | `Phase`, `Readiness`, `Instrument` (nullable), `VocalChart` (nullable preference), `Options` (nullable `CardOptions`), `IsLockedSittingOut`, `ForceVocals` — how a card starts, decided by `Band.Initialize` |
| Live profile/player (§B2) | No leaf: rules read and mutate the live profile/player objects through `BandOutside` queries (identity, name/avatar, bot, game mode, current/preferred instrument, current/fallback difficulty, party chart preference, current modifiers, note speed, highway length, lefty flip, range enabled, open-lane display, engine/theme/highway preset ids, menu/overshell control, last used; per player: controllers, session controllers, held/missing mics, assigned-flags, replay flag) |
| SongFacts (§B2, §B6) | Built once per song by `BandOutside.SongFactsFor`: `Song`, `ChartedInstruments` (counting drum conversions), `DifficultiesByInstrument`, `HasSoloVocals`, `HasHarmonyVocals`, tier intensity per instrument |
| PresetFacts (§B2) | `Id` (guid), `Name`, `Kind` ∈ EnginePreset/NoteTheme/HighwayPreset, `IsBuiltIn` (defaults first, then customs, in container order) |
| MachineSettings (§B2) | `MicSensitivityDb` (default 2, −50…50), `VocalMonitoringLevel` (default 0.7, max 1), `WrapNavigation` (default on) — read fresh from settings on every `Machine` get, never cached |

**Enum vocabularies, in display/check order** (§B3): screens — Profile Picker, Bot Picker, Main, Difficulty, Instrument, Adjustments, Modifiers, Accessibility, Open Lane, Sitting Out, Position, Settings, Highway, Input Mode, Engine Preset, Note Theme, Highway Preset, Microphones. Input modes offered — Guitar (5-Fret), Guitar (6-Fret), MIDI Drumkit, Drumkit (4-Lane, Pro), Drumkit (5-Lane), Vocals, Pro Keys (Pro Guitar/Menu never). Difficulties — Beginner, Easy, Medium, Hard, Expert, Expert+ (ordinals 0–5). Instruments per mode and party-vocals charts Solo/Harmonies as §B3. Open-lane — Never, IfChartContainsOpens, Always. Modifiers (13) — None, All Strums, All HOPOs, All Taps, HOPOs To Taps, Taps to HOPOs, Note Shuffle, No Kicks, Unpitched Only, No Dynamics, No Percussion, No Range Shifts (RangeCompress), Opens To Greens; accessibility subset = Opens To Greens, No Kicks, Unpitched Only, RangeCompress; conflict group = the five All/HOPO/Tap variants. Border colors (stepper order, default first) — Blue `#007AB8`, Orange `#FF8A1F`, Magenta `#FF3DA5`, Lime `#8FE33B`, Violet `#A070FF`, Yellow `#FFD23F`, Red `#FF4D4D`, Mint `#3DFFB0`. Row kinds — Label, Button, ReadyButton, SmallButton, Instrument, Profile, Stepper, Meter, Toggle (§B4). Pick kinds — PickProfile, PickBot, IgnoreDevice, DropOut, PushScreen, PopDone, ToggleReady, PickInstrument, PickVocalChart, PickDifficulty, ToggleModifier, ToggleSetting, PickOpenLane, MoveSeat, PickMode, PickPreset, StepperStep, RemoveMic (§B5). Stepper kinds — BorderColor, NoteSpeed, TrackLength (§B5/B6). Phases — Joining, PickingInstrument, SittingOut, Playing (§B3). Readiness — Open, Collapsed, Ready (varies only while Playing on Main; else reads Open) (§B3). Classification — Ready, Undecided, SittingOut, LockedSittingOut, Stuck (§B6). Profile-pick results — SameProfile, Failed, Free, HolderLeaves, Swap (§B6). Strip modes — Closed, MenuStrip, MenuStripHidden, Song, SongStarting (§B3). Seat changes — Opened, Joined, Added, Left, Moved, ProfileChanged (§B6).

**Strip lifecycle** (§A1, §A3, §B1): Closed + menu host qualifies → MenuStrip (build cards collapsed, install interceptor, lift footer). Closed + song host opens → Song (build per initial setup, install song navigation). MenuStrip + settings/filters open or non-hosting top menu → MenuStripHidden (drop pending joins, cancel+dispose joining cards, collapse expanded non-joining, lift restores). MenuStripHidden + panels close → MenuStrip (same seats/cards unhidden). MenuStrip/MenuStripHidden/Song + host stops qualifying, song screen disables, or scene disables → Closed (discard all cards, dispose joining players, forget strip seats but keep SeatMemory, remove contracts, lift 0; external player removal forgets its remembered seat). Song + band can start → SongStarting (block input, 0.3 s wait, 0.3 s slide, finalise, host start action). SongStarting + host closes mid-start → Song (slide killed), then host disable → Closed.

**Card lifecycle** (phase changes only at initial setup, successful instrument pick, and profile pick; screens are a stack above the phase's home screen) (§B3, §B5, §B6): Joining (home Profile Picker; home Instrument if it joined there) + successful profile pick → Playing/Picking/SittingOut per initial-setup decision, picker saved (see write order). Joining + Back on Profile Picker or home Instrument, or Drop Out, or hide → card removed, player disposed, seat freed. PickingInstrument (home Instrument) + successful pick → Playing/Main reset with options; failed pick → unchanged, picker refreshed. Playing + instrument/difficulty pick in song mode → returns to Main; difficulty pick also focuses Ready. Playing/Main + valid ToggleReady → Ready (collapses, rows disabled); Ready + Unready/Back-at-top-in-menu-strip/header click → Open expanded; Ready vocalist + blocker appears on a band change → Open (auto-unready, song mode for pick/mode/mic-finish/profile triggers, any mode for seating/mic-refresh via the same blocked test). Playing/Main collapsed (menu-strip) + Confirm/Green (own player; also when menu control off) or Start → expanded; expanded + Back/Start → collapsed (menu-strip only). Sub-screen + Back → pop refocusing opener row, except: stepper editing → exit editing only; Sitting Out → open instrument picker (refused when locked); Microphones → cancel armed removal, else finish mic setup then pop; Profile Picker/home Instrument → drop out; Main ready → unready. SittingOut (home) + its row (not locked) → push Instrument. Career bot in career song → SittingOut locked at initial setup, picker refuses, row disabled.

**Classification** (§B6): on Sitting Out screen → LockedSittingOut if career-locked else SittingOut; on Instrument with nothing playable → SittingOut if home else Stuck; (song) on Main with nothing pickable → SittingOut; on Main ready and blocker-free → Ready; else Undecided. CanStart = ≥1 occupied, none Undecided, ≥1 Ready. ConfirmEnabled = some occupied card neither Stuck nor LockedSittingOut. Empty band: both false.

**Profile pick** (§B6): target = picker's current → SameProfile (succeeds, holder logic skipped). Target not choosable (held by another seated non-joining controller card) or not takeable → Failed, joining cards refresh, nothing changes. Held by nobody → Free. Held by bot/replay → HolderLeaves (holder card removed). Else → Swap. Swap execution order: capture both live devices + effective join devices → dispose both players → attach picker to target with picker's live device → attach holder to picker's old profile with holder's live device (bots/replays leave instead) → re-initialize displaced holder (mode-from-controller sync, forced-vocals rule) → claim profile (last-used, non-bots) → save profiles → refresh joining cards. Attaching with no live device remembers the effective join device as dropped session controller (never saved).

**Mic tap claim** (§B6, §A4): no tap, or Db below loudest loud −15 → nothing. Free mic tapped → claim for tap owner unless at limit (held+missing ≥7 on independent-mic profile without saved binding); unique-device claim also matches saved binding. Sibling of same device (either silent or peaks within 15 dB): free mic waits 0.05 s; if a sibling then outranks (loud lower channel, tapped mic free, or listener holds sibling) → suppressed. Held mic taken only on DoubleTap, not sibling-suppressed, holder not ready, taker under limit; unique-device transfer fixes saved bindings. Success → save mic bindings immediately, refresh mic cards, unready a ready vocalist left missing a mic. (Evaluation and execution both live in `MicMetering` through `BandOutside` claim operations; `TapHeard` fires only on a claimed tap, and `Band.ClaimTappedMic` then saves bindings and refreshes mic cards.)

**Steppers** (§B6, §B5): BorderColor index ±1 wrapping mod 8, save sidecar immediately. NoteSpeed ±0.5 clamp 0–100. TrackLength ±0.1 clamp 0.1–10. Round to 3 decimals before clamping. Editing: Up +1, Down −1, Left −1, Right +1 (vertical direction negated), Confirm/Back exit editing; changing selection exits editing.

**Freshness, write order, re-entrancy** (§B2, §B6): mutate → save (where §B2 mandates) → publish `Changed`. Immediate saves: difficulty picks, modifier/toggle flips, steppers (except border→sidecar), presets, open-lane, seat moves, profile picks (profiles file); mic changes (bindings file); ignored devices (immediately). Deferred (shutdown/next save, never saved by the card at pick time): instrument picks, input-mode switches, leader chart-preference writes. Options are replaced whole with `Version+1`; readers holding a stale version must re-read. The source card never rebuilds from its own band change; reactions rebuild only: microphones changed → vocals-mode + Microphones-screen cards; mic-listeners changed → Microphones-screen cards; vocals changed → vocalist + Instrument-screen cards; profiles changed → joining cards; seats moved → Position-screen cards. Metering re-syncs only when the listening set changes. Song-start check runs once after each readiness/band change; SongStarting swallows all card/join/seat input. Saved modifiers restore at every card (re)start; session-copied modifiers at song start never touch the saved selection.

### C5 Sequence flows

Completions folded back while tracing: `Card.HandleHeaderClicked` added (mouse header rules §B5 were strip prose with no member); `Band.JoinDevice/ClickJoinSeat` added (queue drain and slot click needed one band verb each, §B6); `Band.ClaimTappedMic` added (tap event needed its band rules, §A4); `Card.OpenerRow` added (pop-refocus state, §B5); `OvershellStrip.CheckSongStart` added (readiness flips from many owners converge on one start check, §B6); `MicMetering.SetStripShowingCards` added (ambient/closed modes need a showing signal, §B6).

1. **Open menu-strip** (§B1, §A1): menu host qualifies → `OpenMenuStrip` → Mode=MenuStrip, install interceptor → `Band` rebuilds from live players (remembered seat if free, else earliest empty, player order) → each card `Initialize` → Playing/Collapsed (§B6 rule 1) → `SettleSeats` → views rise in place, footer lift = visible strip pixels.
2. **Open song** (§B1, §B6): song-setup host enables → menu strip closes (same instance) → `OpenSong(choice)` → collect `OptionRules.SongInstruments` once → install song navigation → rebuild cards placed as flow 1 → per card `Initialize`: restore saved modifiers, career-bot lock, else auto-select (preferred then current, first pickable), else PickingInstrument home, else Playing/Open with current instrument; options collected in every Playing case.
3. **Device join** (§B6, §A2): outside press → `JoinQueue.EnqueueDevice` (ignored/duplicate dropped, MIDI resolved via `JoinableDeviceIdFor`) → next `Update` drain while clickable and <32: taken skipped → `Band.JoinDevice` attaches (associated profile else MRU untaken non-bot; none → no card; saved controller if device matches saved, else session) → card Joining on Profile Picker → `SettleSeats`.
4. **Click join** (§B6, §A4): join slot click (gates: not hidden/dialog/starting) → `HandleJoinSlotClicked` → `Band.ClickJoinSeat`: first untaken profile (non-bot, then MRU); none → nothing. Controllerless card starts Joining on the Profile Picker (no device label); on its profile pick: menu-strip → collapsed Playing; song mode → forced Vocals, options collected, Playing (never the instrument picker).
5. **Profile pick incl. swap/steal** (§B6, §A4): picker row → `Card.PickProfile` → `Band.PickProfile` outcome table (C4) → Free: attach + initialize picker. Swap: capture live/effective devices → dispose both → attach picker to target → attach holder to picker's old profile (or holder leaves if bot/replay) → re-initialize both (mode-from-controller sync first) → `SaveProfiles` → refresh joining cards → `CheckSongStart`.
6. **Instrument pick incl. vocal leader/follower** (§B6, §A4): pickable? (OptionRules; vocals needs pickable + chart supplied + chart playable every song + follower equals leader's preference) → fail: refresh picker in place, nothing changes. Success: non-vocals → set current, update preferred only if old preferred was in song set, reset engine preset if disallowed, `Collect`, reset to Playing/Main. Party Vocals: only leader writes saved chart preference; follower applies leader's chart for session (saved preference untouched); instrument row thereafter shows effective chart + "(fallback)"/"(following <leader>)" (§B6). Then `UnreadyBlockedVocalists`, `NotifyCardChanged`, `CheckSongStart`.
7. **Ready → song start** (§A2, §B6, §B4): Ready tapped (blocker-free or already ready) → `Card.ToggleReady` → Ready/collapsed, rows disabled → band `CardsChanged` → `CheckSongStart`: CanStart? → SongStarting, push input blocker → 0.3 s wait → all cards/join slots slide −900 over 0.3 s InCubic → `FinalizeSongStart` (sitting-out flags; leader modifiers session-copied to other non-sitting-out vocalists) → host start action (the host clamps its own typed percent). Host closes mid-start → `CancelSongStart` (slide killed, Song restored) → close.
8. **Open sub-screen / pop** (§B5, §A3): row pick on a link → `Card.ShowScreen(screen, openerRowKey)` → full rebuild, scroll top, selection = default priority. Back → `PopScreen` (Mic/stepper/Sitting-Out exceptions per C4) → rebuild popped-to screen restoring opener row. Done elsewhere pops one screen; on Microphones, `FinishMicSetupAndPop` auto-selects an instrument if now pickable, then pops. Start toggles via the Back path (expanded) / expand (collapsed); joining ignores Start.
9. **Mic tap claim** (§B6, §A4): card shows Microphones → `MicMetering.SyncListening` (first such card in seat order = tap owner; held mics muted via `BandOutside.SetMicMonitoring(mic, 0)`) → per frame `UpdateMetering` drains hit frames before peaks, tracks levels/taps → loud tap → `TapHeard` → `Band.ClaimTappedMic` (claim table C4) → success: `SaveMicBindings`, refresh mic cards, unready blocked ready vocalist. Ambient (nobody listening) never claims.
10. **Stepper edit** (§B5, §A4): Confirm/click on stepper row → editing (body cyan); Up/Down/Left/Right step per C4 (round 3 dp, clamp) → immediate save (border→sidecar, highway→profiles); Confirm/Back/selection-change exits editing. Left/Right on a selected non-editing stepper also steps and is consumed.
11. **Hide / close / dispose** (§A3, §B1): Hide (settings/filters/non-hosting menu) → `Hide`: pending joins dropped (`JoinQueue.Clear`), joining cards cancelled+disposed, expanded non-joining collapse, lift 0, metering → Closed mode; `Unhide` unhides same seats. Close (song ends, host disqualified, scene disable) → `CloseStrip`/`OnDestroy`: remove contracts, dispose cards/views in reverse, keep SeatMemory; external player removal → `Band.RemoveCard(forgetRememberedSeat: true)` immediately.

Re-entrancy pins: profile swap disposes both players before either re-attaches; song-start check is idempotent in SongStarting; meter resync only on listening-set change; rebuilds never re-enter key handling (keys route only from Strip/Card entry points).

### C6 Presenter internals

Completions folded back: seat-layout/slide ownership pinned to `StripView` (C2 table); join-slot creation/disposal pinned to `StripView` created slots raising `JoinClicked` to the host; avatar-texture destruction pinned to RowView at rebuild (§B4); ring-template passing pinned to CardView on the instrument row (template held by `StripView`, shown by the rings component per render).

**View anatomy.** OvershellStrip root canvas: Screen Space Overlay, order 1, scaler 1920×1080 MatchWidthOrHeight=Width. Children: footer background (full-width bottom, pivot bottom-centre, height forced 54 at runtime over authored 195, black `#000000`, raycast off, own canvas order 102) and strip rect (canvas order 107, RectMask2D bottom padding 103 no softness, graphic raycaster) holding the seat row. Seat row: seats left-to-right, 8-unit spacing, group centred; width per formula `cardWidth = min(460, (W − 8(S−1) − 72P) / (S−P))`, spare seats 72 wide (§B4). CardView column anchored bottom-centre of its seat: border (rounded-square, player border colour, raycast on) → background inset 3/side `#13253D` masked → header gradient 93 tall → header content (icon 38 scaled `clamp01(cardWidth×0.25/38)`, hidden below width 110; spacing `10×scale²`; heading margin `40×scale²`; heading authored 32.7 auto-sizes 6–26, ready-cyan `#00D3FF` when ready, empty heading hides) → viewport (ScrollRect vertical, elastic 0.1, no inertia deceleration 0.135, sensitivity 30, RectMask2D softness 28) → options content column (spacing 2, right padding = scrollbar width rounded up only while overflowing) + scrollbar (width `min(15, cardWidth×0.08)`, handle inset 6 with dots 5.67×11.33). JoinSlotView: 157 tall anchored bottom, blue border `#007AB8` inset 2/side over black-98% background masked, centre text 18 `#7B7F9A` ("Press to Join" / "Full (32 of 32)" / "+" 36 for spare) (§B4).

**Row-kind → template mapping and binding** (§B4, §B5). Label→plain item title-only; Button→plain; ReadyButton→green; SmallButton→small-red; Instrument→plain + difficulty rings; Profile→profile item; Stepper→plain (preferred height 72); Meter→plain + level fill; Toggle→modifier item. Heights: plain 52, two-line 72, wrapped extra +20, profile 64, toggle 60, small-red 52; Adjustments +34/extra summary line; instrument row 72 + ring-row height for shown instruments (template measures its rings). Text: headered rows restyled 18(min9)/28(min14) ellipsis; body-only 25(min18,max72); labels 20(min10) or wrapped(min4); tier/secondary 18 `#FFFFFF80`; tiny-text rows shrink to 4. Wrap-if-long rows grow +20 only when one-line width exceeds label width. Dividers: 1/canvas-scale thick, `#007AB8` 30%, hidden adjacent to selection. States: selected shows selected sprite (green rows dark-green `#014829` text; small-red white (or row's accent, e.g. Ignore Device rest `#FF8C1A` selected white); ready button rest `#17E289`); disabled 30% opacity, non-navigatable; current rows both texts cyan; editing stepper body cyan; warning bodies `#FB443F`; border focused player colour ×0.75, unfocused ×0.5, activity-lit full + name tinted 60% toward player colour (keyboard profile connected → all unfocused except menu-strip mode all focused); meter fill `#2DD9FE` ~35% from left, anchor = clamped level each frame (read from `MicMetering.Levels` by device), unchanged values not rewritten. Profile rows: avatar left in circle mask (real avatar flipped, else generic/bot sprite unflipped), size `min(rowHeight−12, cardWidth×0.25)`, padding `ceil(edge+size+gap)`. Toggle rows: switch 75×30 scaled `min(1, width×0.3/75)`, right inset 25×scale, title centred only if every toggle on the screen fits centred. Stepper text `<  value  >`. Instrument row rings mirror picker options; Party Vocals ring replaced by effective chart's source instrument.

**Pooling.** Owner RowPools, created by `StripView` in its `Awake` under a runtime pool root on the strip; templates are borrowed per rent from the card prefab's serialized row templates. Caps: Button 192, ReadyButton 32, Meter 224, all other pooled kinds 256; Instrument and SmallButton never pooled (created fresh, destroyed on return). Return discipline: unsubscribe the row component's events, kill tweens, restore original body colour, reset preferred height to automatic, deactivate, reparent to pool; overflow beyond cap destroyed. Avatar textures destroyed at each rebuild (§B4).

**Rebuild vs refresh.** Every screen show is a full rebuild: return all rows to pools (or destroy), clear navigation, re-create from `ShownScreen`. Selection restore priority: same-screen rebuild keeps previous selection; popped-to screen restores opener row; then default row (first current-or-default); then first navigatable. New screens scroll to top; same-screen rebuild keeps scroll only subject to scrolling selection into view (minimal scroll; mouse selection never forces scroll). External band changes rebuild only the cards in the C4 reaction table, never the source card. Card fitting (on resize and rebuild): bottom padding 121 expanded / 103 collapsed (collapsed height 157), wrap long rows, content height = rows preferred, max height `max(52, parent − vertical padding)`, viewport = min(content, max), fit scrollbar, rebuild layout, centre toggles, scroll selection into view, update fade (softness 28; edge within 0.5 of top/bottom sets that mask padding to −28) (§B4, §B5).

**Presenter-local input.** RowView hover → select row + focus its card; click activates (toggles flip on pointer-down; stepper halves −1/+1; header clicks route to `Card.HandleHeaderClicked` — Main: ready un-readies, collapsed expands, expanded collapses only from header area in menu-strip; sub-screen: header drops out on Profile Picker else collapses in menu-strip, no-op in song) (§B5). Mouse Left/Right with no player moves card focus (menu-strip); join-slot click joins (§B5, §A5 modal gates apply first).

**Motion/feedback ownership.** Each view owns its tweens on unscaled time, killed when the card starts a new tween or leaves. Card rise/fall 0.3 s OutCubic; collapse 0.3 s OutCubic to collapsed height then collapsed screen; slide off 0.3 s InCubic to y=−900 (leaving cards, song start after 0.3 s wait, 0.6 s total); seat shifts move+resize 0.3 s OutCubic after delay (0.3 s after removal/Leave, else 0; movements <0.5 units in both axes snap), new join slots rise from y=−900 over 0.3 s OutCubic after delay (0.6 s Join, 0.3 s Leave/Profile-changed/removal, else in place), Move reuses displaced join slots; device arrivals rise via top-edge animation, other arrivals from y=−900 in song/external-add, appear in place in menu-strip (§B4, §B6). Activity: button press punches header to 1.05 over 0.08 s OutCubic, back over 0.14 s on release, lit held 0.1 s, border/name fade 0.08 s OutCubic; mic level ≥0.25 lights the same way with half-punch `inverseLerp(0.25, 0.9, level)×0.5`, re-lighting only on threshold crossing; header scale `max(punch, micAmount)` mapped 1→1.05. External pulses reach views only through `DeviceActivity` events and `MicMetering.LevelForPlayer` polled in `CardView.Update` (§B4, §B6).

**Templates/assets by role** (private serialized fields): OvershellStrip — strip-view component, footer rect. StripView — card template, join-slot template, strip canvas, seat-row rect. CardView — eight row templates (plain, green ready, small-red, profile, instrument, meter, stepper, toggle). CardView — border/background/header-gradient/icon/heading/viewport+options content/scrollbar refs (anatomy above). RowView — background, selected background, header/body/tier texts, divider, avatar image, toggle switch images, meter fill, rings root. Sprites/font/rings per §B9 roles (shared difficulty-item and modifier-item designs, selected-item sprite, rounded-square/circle/menu-header/scrollbar art, RedHatDisplay-Bold, host ring template song-mode only).
