# Sunyx brand kit

The logo is the name **sunyx** in Space Grotesk SemiBold, with one change: the **u** is a power button. Its bar is lit in RGB, like a backlit keyboard. On its own, the power symbol is the app icon.

![Sunyx logo](sunyx-brand-overview.png)

## What is in here

| Folder | What | Files |
|---|---|---|
| `logo/` | The full logo, the name | SVG, and PNG 512, 1024 and 2048 px wide, with a transparent background |
| `mark/` | The power symbol on its own | SVG, and PNG 128 to 1024 px square, with a transparent background |
| `app-icon/` | The power symbol on a dark rounded tile | `sunyx.ico` for Windows (16 to 256 px), SVG, and PNG 16 to 1024 px |
| `colors/` | The colours | `sunyx-colors.css` and `sunyx-colors.json` |
| `fonts/` | Space Grotesk SemiBold | The font and its licence (SIL Open Font License: free to use and share) |

Each logo and mark comes in four versions:

- **on-dark**: light letters, for dark backgrounds.
- **on-light**: dark letters, for light backgrounds.
- **mono-white** and **mono-black**: one colour, for places that cannot show the RGB bar, such as one-colour printing or engraving.

Use the SVG files wherever you can. They stay sharp at any size, and the letters are drawn as shapes, so they need no font installed.

## Colours

| Name | Hex | Use |
|---|---|---|
| Ink | `#0B0C12` | Dark background, and the app icon's tile |
| Chalk | `#ECEAE4` | Letters on dark |
| Coal | `#12131A` | Letters on light |
| Paper | `#F6F4EE` | Light background |
| RGB on dark | `#FF3355` → `#FFB020` → `#2EE57A` → `#19C8F0` → `#3D5BFF` | The power bar, top to bottom |
| RGB on light | `#E11D48` → `#E08A00` → `#16A34A` → `#0891B2` → `#3B4CF0` | The same, deeper so it shows on light backgrounds |

## Using the logo

- Write the logo in lowercase, **sunyx**. In a sentence, write **Sunyx**.
- Leave empty space around the logo at least as wide as the letter **n**.
- The full logo needs at least 80 px of width on a screen. Below that, use the app icon, which is drawn to work down to 16 px.
- Do not stretch, rotate or recolour it, give it a shadow or glow, or set it in another font.
- Keep the bar in RGB. Only the mono versions give it the same colour as the letters.

## Making the files again

`source/BrandKit.cs` draws every file in this kit from one description of the logo. To change the logo, edit it there and run it again:

```
dotnet run source\BrandKit.cs -- fonts\SpaceGrotesk-SemiBold.ttf <output folder>
```

It needs the .NET 10 SDK. Copy `app-icon\sunyx.ico` to `native\Assets\app.ico`, and `app-icon\sunyx-sidebar-logo-144.png` to `renderer\logo.png`, so the app uses the new files.

`legacy/` holds the icons the app had while it was called Legion Hub.
