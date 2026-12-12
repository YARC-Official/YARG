# Career crowd fan art

The crowd on the band home screen is made of fan models. A model is one body drawn on one canvas,
with every part on its own layer, exported as separate PNGs at the full canvas size so they line up
when stacked. Each fan in the crowd picks a model, then its parts and colours, from a fixed seed, so
a band's crowd looks the same every time.

## What the artist delivers

- One PNG per layer, all the same canvas size (Body1 is 512×1024), transparent background, feet on
  the bottom edge. Don't trim layers when exporting.
- Tinted layers (skin, hair, clothes, bling) painted in **grayscale**, mid-gray as the base. The game
  blends them with a palette colour the way a 100% **Overlay** layer clipped to them does in Clip
  Studio: mid-gray shows the colour itself, lighter grays brighten it, darker grays darken it.
- Layers that keep their own colours (mouths with teeth, glasses) painted in final colour.
- Variants of a part numbered: `Hair.1.png`, `Hair.2.png`, ...

## Adding a model

1. Copy the PNGs into `Assets/Art/Menu/Career/Fans/<Model>/`, each with a sprite `.meta` (copy one
   from `Body1` and give it a new guid).
2. Add the model to `Assets/Art/Menu/Career/Fans/FanArt.asset` (in the editor, or by hand): its parts
   in drawing order, back to front, each with its sprites, its palette and how likely a fan is to
   have it (`Chance`, 1 = always).

The palettes (skin tones, hair, shirts, jackets, pants, metal) are in
`Assets/Script/Career/CareerFanPalettes.cs`. The blend is `Assets/Art/Shaders/UIFanOverlay.shader`. Before
blending, the shading's contrast is reduced for a flatter look (`Highlights` and `Shadows` in
`FanArt.asset`, 1 = as painted); the darkest values, the line art, are kept as painted.
