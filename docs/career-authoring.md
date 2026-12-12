# Custom tours: fans, venues, contracts and shows

This describes the parts of a tour file that go beyond shows of songs: fan-count unlocks, the fan
table, the venue fields of a show, contracts, and shows played as full sets (setlists, encores, show
rules). Everything here is optional. A tour that uses none of it works exactly as before.

## Where tour files live

Custom tours are JSON files in the `custom/careers` folder of the game's data folder. The game
renames each file to `<name, up to 20 characters>.<first 8 characters of its Id>.json` when it loads.
The easiest way to start is to copy a tour in **Settings > Presets > Tour Presets** (Copy) and edit
the copy, in the game or in the file. Files from older builds name the shows `Tiers` and the setlist
modes `FullTierPlaylist` / `FullCareerPlaylist`; they still load, and the game writes the new names whenever it saves one.

Every show and every song needs a stable `Id` (a GUID). Progress is stored against these ids, so do not
change them after people have played the tour, and do not reuse one id for two songs.

## Fan-count unlocks

A show has an `UnlockType` and an `UnlockCriteria`:

| `UnlockType` | The show opens when ... |
|---|---|
| `StarCount` | the best stars of the songs in the regular (non-bonus) shows *before it in the list* add up to `UnlockCriteria` |
| `CompletionCount` | that many songs of the regular shows before it have been completed |
| `FanCount` | the save's total fans reach `UnlockCriteria` |

The first show is always open, whatever its unlock type. A star or completion show needs at least one
regular show before it, otherwise it never opens.

Fan-count shows count the save's **total** fans, earned anywhere in the tour (bonus shows included),
not the shows before them. So several shows with the same or nearby thresholds open together and the
players choose which show to play. Mixing unlock types in one tour works.

Every tour earns and shows fans (career header, show rows, song rows, score screen, band sheet),
whether or not it has fan-count unlocks.

## How many fans a song earns

For each song only its **best** result counts: of all the plays of that song in the save, the one worth
the most fans. Replaying a song can raise its fans but never adds a second share.

When another song is played in a song's place (a swap, or a user pick), the slot **trades** to it: only
results of the song last played in the slot count, even if an earlier song had done better. Playing the
earlier song again trades the slot back, and its earlier results count again.

```
fans = 1,000 x multiplier x star factor
       x 0.5                          (bonus shows only)
       x (100 + contract bonus) / 100 (only if that result met the show's contract)
```

rounded to the nearest whole fan (halves round up).

The multiplier is the first of these that applies to the song's show:

1. the show's `FanMultiplier`, if set;
2. the show's `VenueSize`, if set to anything but `NotSpecified` (table below);
3. otherwise the **song's difficulty**: harder songs earn more.

So a setlist that sets neither gets fans from how hard its songs are, and a setlist that wants its own
amounts sets a venue size or a multiplier on the show.

| Song difficulty (band rating, 0 to 6) | multiplier | fans at 5 stars |
|---|---|---|
| 0 | 1 | 1,000 |
| 1 | 4 | 4,000 |
| 2 | 16 | 16,000 |
| 3 | 64 | 64,000 |
| 4 | 256 | 256,000 |
| 5 | 1,024 | 1,024,000 |
| 6 | 4,096 | 4,096,000 |

The rating is the chart's band difficulty; a chart without one uses the hardest of its guitar, bass,
drums, keys and vocals ratings, and a song with no rating at all (or not in the library) counts as 2.

| `VenueSize` | venue multiplier | fans at 5 stars |
|---|---|---|
| `Starter` | 1 | 1,000 |
| `Small` | 8 | 8,000 |
| `Medium` | 64 | 64,000 |
| `Large` | 512 | 512,000 |
| `Epic` | 4,096 | 4,096,000 |

| Best stars | star factor |
|---|---|
| 0 | 0 |
| 1 or 2 | 0.25 |
| 3 | 0.5 |
| 4 | 0.75 |
| 5 | 1 |
| gold | 1.25 |

Example: a 4-star result at a `Large` venue is 512,000 x 0.75 = 384,000 fans; the same result in a bonus
show is 192,000.

A band's rank comes from its fans across all its setlists: Garage Band, Local Act (10,000), Club Regulars
(100,000), Touring Band (1 million), Headliners (10 million), Arena Legends (100 million) and Biggest Band in
the World (1 billion).

Rule of thumb for thresholds: add up what the shows that can be open before a show give at the average
you have in mind (4 stars is 0.75 of the 5-star column), and set the threshold a bit below that.

## Show fields

All optional. Leave a field out (or `null`) to use the default.

| Field | Type | Meaning |
|---|---|---|
| `VenueSize` | `NotSpecified`, `Starter`, `Small`, `Medium`, `Large`, `Epic` | Sets the venue multiplier above. Also used to pick an installed venue. |
| `FanMultiplier` | number, e.g. `10.0` | Replaces the venue multiplier for this show (fans at 5 stars = 1,000 x this). `null` = from `VenueSize`. |
| `City` | text | In a tour that uses fans, the selected show's venue and city are shown in the career menu header ("Westbridge Dome, Westbridge"); both also appear in the band's show history. When the active band's hometown matches the city (ignoring case), the show gets a "Hometown show" tag. Flavor only, no extra fans. |
| `VenueName` | text | The venue, shown with the city. |
| `Contract` | contract, see below | A contract for every song of the show. |

`IsBonus: true` shows earn fans at half rate. Their fans count towards fan-count unlocks like any
other, but bonus shows never count for star or completion unlocks, and a locked bonus show is not shown.

## Show contracts

A contract is an optional condition with a fan bonus. It goes on a show and applies to every song of
the show. Missing a contract never blocks anything: the result just earns no bonus.

```json
"Contract": {
  "Type": "MinStars",
  "Parameter": 4,
  "BonusPercent": 50,
  "Text": "Play it like you mean it"
}
```

| Field | Meaning |
|---|---|
| `Type` | One of the types below. |
| `Parameter` | Depends on the type. |
| `BonusPercent` | Extra fans, in percent of the song's fans, for a result that met the contract (whole number; below 0 counts as 0). |
| `Text` | Optional. Replaces the generated description of the condition ("Crowd pleaser: 4 stars or better"). |

| `Type` | `Parameter` | Met when ... |
|---|---|---|
| `None` | unused | No contract. |
| `MinStars` | 1 to 5, or 6 for gold | the band's stars are at least that. |
| `MinAccuracy` | 0 to 100 (percent) | the average note accuracy of the players is at least that. Players without notes are left out. |
| `FullCombo` | 0 = every player; N = at least N players | full combos. A player without notes neither counts nor holds back "every player". |
| `MinDifficulty` | 0 Beginner, 1 Easy, 2 Medium, 3 Hard, 4 Expert, 5 Expert+ | every player is on that difficulty or above. |
| `NoFailOff` | unused | the no-fail setting is off for the play. |
| `FullBand` | 1 or more | at least that many human players played. |

The players judged are every human who played the song (band members and anyone sitting in). Solo
players cannot meet `FullBand` or `FullCombo` with N of 2 or more; give such a show another contract if
that matters to you.

Each play stores the contract type it was judged under. If you later change a show's contract to a
different type, earlier plays no longer earn its bonus; changing only the parameter does not re-judge
them.

## Full sets, setlists and show rules

These show fields change how a show is played. All are optional and can be combined.

| Field | Type | Meaning |
|---|---|---|
| `CompletionMode` | `SingleSong` (default), `ShowSetlist`, `TourSetlist` | `ShowSetlist`: the show is played as one **full set**. The show's first row is "Play the full set" (clicking any of its songs does the same): the players pick instruments once, then the songs play one after another with the score screen in between, like a setlist from the music library. Every song counts on its own as soon as it ends, so leaving early (quitting, "End setlist early") keeps the songs already finished; the rest simply were not played. `TourSetlist` is not supported yet: such a show is played song by song, and the game warns about it. |
| `SetlistSize` | whole number | **Make your own setlist**: the show is complete after this many of its songs are completed, not all of them. In a full-set show the players pick this many songs ("Pick your set") and the show plays those. In a single-song show they just play any of them. Leave it out for "every song". |
| `Mystery` | `true` / `false` | **Mystery setlist**: each song's title and artist are hidden in the career list and on the instrument select ("Mystery song") until the band has played it once. |
| `EncoreMinStars` | number, 0 to 5 | **Encore** (full-set shows only): when the band's average stars over the songs of the set reach this bar, the show's encore song(s) are added after the last song of the set. A song that was skipped or not saved counts as 0 stars; gold counts as 5. Mark the encore songs with `"IsEncore": true` on the song. An encore is hidden until it has been played, is never part of the set (not picked, not needed to complete the show) and cannot be played on its own; its fans count like any song's. |
| `ForcedModifiers` | modifier names, e.g. `"AllStrums"` or `"AllStrums, NoKicks"` | **Show rules**: every player gets these modifiers for the show's songs, on top of their own, as far as their instrument has them (e.g. `NoKicks` only for drums). A forced modifier replaces the player's own ones it conflicts with (All Strums replaces All HOPOs). Names: `AllStrums`, `AllHopos`, `AllTaps`, `HoposToTaps`, `TapsToHopos`, `NoKicks`, `NoDynamics`, `UnpitchedOnly`, `NoVocalPercussion`, `RangeCompress`, `OpensToGreens`. |
| `MinSongSpeed` | whole number, percent, 100 to 5000 | **Show rules**: the show's songs play at least this fast (a faster speed the players chose is kept). Below 100 is ignored: scores below 100% speed are never saved. |

Show rules apply to that play only. They are never written to the players' profiles, so quitting the song or
closing the game in the middle of it leaves everyone's own settings as they were. The instrument select shows
the show's contract and rules above the song's loading phrase.

```json
{
  "Name": "Encore Night",
  "Id": "5b0e7e57-0000-4000-8000-000000000006",
  "UnlockType": "FanCount", "UnlockCriteria": 1200, "VenueSize": "Medium",
  "CompletionMode": "ShowSetlist",
  "SetlistSize": 3,
  "EncoreMinStars": 4,
  "ForcedModifiers": "AllStrums",
  "Songs": [
    { "Id": "...", "Identifier": "SongId", "SongId": "..." },
    { "Id": "...", "Identifier": "SongId", "SongId": "..." },
    { "Id": "...", "Identifier": "SongId", "SongId": "..." },
    { "Id": "...", "Identifier": "SongId", "SongId": "..." },
    { "Id": "...", "Identifier": "SongId", "SongId": "...", "IsEncore": true }
  ]
}
```

Here the players pick 3 of the 4 set songs and play them as a show, everyone on All Strums; three 4-star
results bring out the encore. The show is complete after 3 songs.

## Example

A tour with two shows that open together at 3,000 fans, one of them with a contract:

```json
{
  "Id": "0b7f2a8e-6a1c-4d1f-9c33-2f6f1e7d4a10",
  "Name": "My Tour",
  "Type": "Career",
  "Description": "Start small, pick your shows.",
  "Source": "yarg",
  "Version": 1,
  "Shows": [
    {
      "Name": "Open Mic",
      "Id": "6b1d6d84-3f0e-4bb9-a5d4-0a3c2f9f0c01",
      "UnlockType": "FanCount",
      "UnlockCriteria": 0,
      "VenueSize": "Starter",
      "City": "Millbrook",
      "VenueName": "The Lantern Room",
      "Songs": [
        { "Id": "e2d1c7a0-1111-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992" },
        { "Id": "e2d1c7a0-2222-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "c0fddcf4-deeb-4b98-8d00-0b98f0ff3882" },
        { "Id": "e2d1c7a0-3333-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "a1474ea6-ce86-4a86-85c4-8fb596dd8285" }
      ]
    },
    {
      "Name": "Coffee House",
      "Id": "6b1d6d84-3f0e-4bb9-a5d4-0a3c2f9f0c02",
      "UnlockType": "FanCount",
      "UnlockCriteria": 3000,
      "VenueSize": "Small",
      "City": "Millbrook",
      "VenueName": "Grindstone Cafe",
      "Contract": { "Type": "MinAccuracy", "Parameter": 85, "BonusPercent": 20 },
      "Songs": [
        { "Id": "e2d1c7a0-4444-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "4420cda8-b7cd-4f81-a104-3a587ea823ed" },
        { "Id": "e2d1c7a0-5555-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "ef6121fa-9aee-4b96-a644-16fba205d4c8" }
      ]
    },
    {
      "Name": "Street Fair",
      "Id": "6b1d6d84-3f0e-4bb9-a5d4-0a3c2f9f0c03",
      "UnlockType": "FanCount",
      "UnlockCriteria": 3000,
      "VenueSize": "Small",
      "FanMultiplier": 3.0,
      "City": "Port Ellis",
      "VenueName": "Harbor Street Fair",
      "Songs": [
        { "Id": "e2d1c7a0-6666-4c2e-8f1a-3b1d2c4e5f60", "Identifier": "SongId", "SongId": "06a92c7e-b1db-4159-9471-7c3bc6505155" }
      ]
    }
  ]
}
```

At 4 stars the three Open Mic songs give 3 x 750 = 2,250 fans, not enough for 3,000; at 5 stars they give
3,000 and both shows open at once. The shipped tour "YARG Setlist Headliner" is a full example (its source is
`Assets/Script/Career/TourPreset.Defaults.cs`).

## Warnings

When tours load, the game checks each one and writes a warning to its log (the `logs` folder of the
data folder) for:

- a show that can never open: a fan-count show needing more fans than all shows that can open before it
  could ever give (gold on every song and every contract bonus counted), a star or completion show
  needing more than the regular shows before it hold, or a show only an unreachable show could open;
- a fan-count show that needs fans when no show that can open before it has a song earning any (for
  example `FanMultiplier: 0`, or shows without songs);
- a contract parameter outside the ranges in the table above, or a negative `BonusPercent`;
- a negative `FanMultiplier`;
- two songs (or two shows) with the same `Id`;
- `CompletionMode: TourSetlist` (not supported yet);
- a `MinSongSpeed` outside 100 to 5000;
- a `SetlistSize` below 1 or above the number of set songs (encores not counted);
- an encore song that can never be played (its show is not `ShowSetlist` or has no `EncoreMinStars`
  from 0 to 5), or an `EncoreMinStars` without encore songs or outside 0 to 5. Encores that can never be
  played earn no fans when the reachability of later shows is checked.

The same warnings show in the tour preset editor: on the show's summary row (`[!] ...`) and as the
first lines of the show's editor. They are warnings only; the tour still loads.

## Editing in the game

The tour preset editor (Settings > Presets > Tour Presets, on a copied tour) has fields for all of
the above. On a show: Unlock Criteria (including Fan Count) and Unlock Threshold, Venue Size, Fan
Multiplier (leave it empty to use the venue size), City, Venue Name, and Contract with its parameter, fan
bonus and text (leave the text empty for the generated description), Session Length (single songs or a
show setlist), Forced Modifiers (names, comma separated; empty for none), Minimum Song Speed (0 for
none), Mystery Setlist, Setlist Size (0 for every song) and Encore Star Bar (empty for no encore). On a song:
Encore Song. The contract parameter field's label says what the number means for the chosen type. A fan multiplier or parameter that is not a number is ignored
(the saved value stays).

## Themed shows and user picks

A show can have a **theme**: which songs of the player's library fit the show. Every part is optional:

```json
"Theme": {
  "YearMin": 1980, "YearMax": 1989,
  "Genres": ["Metal", "Punk"],
  "Artists": ["Nirvana"],
  "Sources": ["rb1", "Rock Band 2"],
  "Songs": [ { "Id": "...", "SongTuple": { ... }, "Identifier": "SongTuple" } ]
}
```

A song fits when it is one of the theme's `Songs` (those always fit), or when it meets every part that is
set: its year is in the range, it is from one of the `Sources` (a source id such as `yarg` or `rb1`, or its
display name such as `Rock Band 1`), and it is of one of the `Genres` **or** by one of the `Artists`.
Genres match ignoring case, spaces and punctuation (`Pop Rock` = `Pop/Rock`); artists and sources ignoring
case. A song with no year never fits a year range.

What the theme does:

- **Swaps.** The songs of a bonus show or a themed show can be played as
  another song (Orange, "Play Another Song Instead"). In a themed show the replacement must fit the theme;
  in an unthemed bonus show it can be any song. The result counts for the song it replaced.
- **User picks.** `"UserPicks": 3` adds three more songs to the show that the players choose from their
  library when they play them (in every mode). In a themed show the picks must fit the theme. Picks count
  like the show's own songs: stars, fans (by the difficulty of the song played) and unlocks. A show can be
  nothing but picks (`"Songs": []`). A show with picks is always played song by song, never as a full set.

The career menu shows the theme on the show ("Theme: 1980-1989, Metal or Punk, Rock Band 1"). In the preset
editor the theme and the number of picks are fields of the show.

A theme can also limit the song's band intensity: `"BandIntensityMin": 1, "BandIntensityMax": 2` (0 to 6;
a song with no band part never fits). The show lists it as "Theme: Intensity 1-2".

## Create Your Own tours

"Create Your Own" on the tour list (also Orange) makes a tour the band builds show by show
(`Assets/Script/Career/CareerCustomTours.cs`). It is an ordinary custom tour with `"CreateYourOwn": true`:

- A new show is 10 user picks, shown one at a time: each song played adds the next empty pick. A regular show's picks must have a band intensity in its range (show 1: 0,
  then 0-1, 0-2, 1-2, 2-3, 2-4, 3-4, 3-5, 4-6, and show 10: 5-6), stored as the show's theme. A bonus show's
  picks must fit the theme the players set on its Theme Editor page (Orange; years, genres or artists, sources, band intensity), which also sets the show's description (`CustomUnlockText`).
- **Finish Show** (from 5 songs played; the only choice at 10) makes the songs played the show's own songs
  (`SongHash`, keeping the slot's `Id`, so its progress stays), drops the picks not played, and offers the next show: one regular show and one bonus
  show per regular show. Each new show has `"ParentId"`, the show it follows. Bonus shows and show 10 lead
  nowhere; a tour has at most 10 regular shows. Orange on a finished show adds its next show later. A song played is locked in: these tours never offer "Play Another
  Song Instead".
- Unlocks are `CompletionCount`: the next regular show and the bonus show of a show open together once every
  song of the regular shows up to it is played, and stand as a fork on the map.

A finished tour lists real songs, so it can be exported (Settings > Presets > Tour Presets > Export) and
shared; the receiver needs the same songs. With `CreateYourOwn` still set, they can keep building it.
