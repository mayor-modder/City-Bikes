# City Bikes artwork

The MIT License in `LICENSE` covers the City Bikes code and original City Bikes artwork, including the wordmark, station sign, station icons and listing thumbnail. The listing cover and the portrait station poster are AI-generated illustrations based on the City Bikes wordmark.

Game models remain part of the installed game and are outside this license.

The six SVG illustrations in the package's `Icons` folder identify the small, medium and large bicycle storage buildings and the three bicycle hubs in the construction menu. Keep that folder beside the mod DLL. The source illustrations are in `CityBikes/Assets/Icons`.

The vehicle wordmark is project-supplied artwork. Both sides of the station sign display the portrait illustration. Their source images are `CityBikes/Assets/Branding/citybikes.png` and `sign.png`. The mod embeds both images. Building and vehicle models come from the installed game.

The sign uses one illustration and a separate two-line caption per language. The captions in `CityBikes/Assets/Branding/Type` are typeset in [Inter ExtraBold 4.1](https://github.com/rsms/inter/releases/tag/v4.1) for Latin and Cyrillic and [Noto Sans CJK Bold](https://github.com/notofonts/noto-cjk) for Japanese, Korean and both Chinese scripts. No fonts are bundled or required at runtime.

To revise the lettering, edit `station-signs.json` beside the illustration. With the Cities II modding toolchain configured, run `Render-SignText.ps1 -Inter <path-to-Inter-ExtraBold.ttf>` in PowerShell on Windows. The script uses the regional Noto Sans fonts from the game's UI folder. Check the rendered lines against the skyline and leaves before rebuilding.

The toolbar uses Google's Material Icons `directions_bike` artwork under the Apache License 2.0. The UI embeds the path in an SVG. The package includes the license in `material-icons.LICENSE.txt`.
