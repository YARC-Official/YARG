# Custom venues (`.yarground`) — authoring and distribution

This page is for people **making** venues.

---

## 1. What a `.yarground` is

A `.yarground` file is **one venue** - the scene you built, packed as an AssetBundle. Depending on how it was exported,
the file is either a plain AssetBundle (older exports, and everything the YARG launcher distributes) or a **package**
that also carries the venue's metadata and an optional preview image:

| Entry | Contents | Required |
| --- | --- | --- |
| `JSON` | `format`, `name`, `author`, `description` | Yes, in a package |
| `PREV` | a raw preview image (`.png` or `.jpg`) | No |
| `BUND` | the AssetBundle itself | Yes |

The bundle is stored **last** on purpose: the game can then load it straight out of the file without copying it, and the
metadata and preview stay readable without ever opening the bundle. A package without `PREV` is still valid; venue select
then shows its placeholder panel instead of an image.

Older YARG only understands the plain AssetBundle form. Those files load exactly as they always have, with the metadata
read from a `Venue.json` sidecar next to the file and the preview from a sibling `.png`/`.jpg`.

---

## 2. Exporting

1. Author the venue scene. The object that carries `BundleBackgroundManager` is what gets packaged; a wrapper above it is
   accepted when it contains exactly one `BundleBackgroundManager`.
2. Right-click the `BundleBackgroundManager` component (or use the **Export Background** button in its inspector) and
   choose **Export Background**, or use **YARG ▸ Tools ▸ Export Background** and drop the object into the window. Unlike
   characters, a venue does **not** have to be a prefab asset - exporting straight from the open scene is normal.
3. Fill in `Name`, `Author` and `Description`. They are written into the package and shown in venue select. Repeat
   exports of the same venue object remember them.
4. Optionally point **Preview Image** at a `.png` or `.jpg`. The image is author-supplied and embedded as-is, so keep
   it small; the exporter does not take screenshots. If the path is empty, unreadable, or not a PNG/JPEG, the venue is
   exported without a preview and the console says why - it never fails the export.
5. Choose where to save. The result is a single `.yarground` file.

Audio files sitting in the venue's folder are packed into the bundle automatically, so a venue can carry its own sound
effects and music without extra steps.

The exporter refuses, with a message rather than a broken package, when the selection has no `BundleBackgroundManager` or
more than one.

### Legacy raw bundle

Checking **Legacy raw bundle** writes the bare AssetBundle instead of a package. Use it only to ship a venue to a version
of the game that predates `.yarground` metadata: the file still loads everywhere, but the name, author, description and
preview above are dropped. The YARG launcher distributes that form, so nothing breaks if you keep exporting it.

Each export also builds a macOS (Metal) shader bundle and embeds it so a venue works on every platform. That requires
the **MacOS build support module** to be installed in your editor, exactly like character exports.

---

## 3. Installing

Drop the `.yarground` into YARG's venue folder - `venue` under the game's persistent data folder, which a button in the
settings screen opens - and it appears in venue select.

A venue can also ship with a song. Put it next to the song's chart as `bg.yarground` (or inside the `.sng` archive) and
it becomes that song's background; per-song venues are not listed in venue select.
