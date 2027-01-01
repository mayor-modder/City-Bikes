# City Bikes artwork

The MIT license covers the mod’s original artwork, including the wordmark, station sign, van wrap, station icons and listing thumbnail. The cover and station sign use AI-generated illustrations. Building and vehicle models belong to the installed game and are outside this license.

The toolbar bicycle uses Google’s Material Icons `directions_bike` under Apache 2.0. Keep `material-icons.LICENSE.txt` in the package.

## Source files

- `CityBikes/Assets/Icons` contains nine SVGs for the construction menu. Keep the packaged `Icons` folder beside the DLL.
- `CityBikes/Assets/Branding` contains the wordmark, sign and van wrap. The mod embeds the images and localized lettering. See [the branding guide](https://github.com/mayor-modder/City-Bikes/blob/main/CityBikes/BRANDING.md) for placement and testing.

## Station lettering

Edit `station-signs.json` in the branding directory. The captions use [Inter ExtraBold 4.1](https://github.com/rsms/inter/releases/tag/v4.1) for Latin and Cyrillic and [Noto Sans CJK Bold](https://github.com/notofonts/noto-cjk) for Japanese, Korean and both Chinese scripts. Players don’t need to install fonts.

From that directory, run `.\Render-SignText.ps1 -Inter <path-to-Inter-ExtraBold.ttf>` in PowerShell with the Cities II toolchain configured. The script reads regional Noto Sans fonts from the game. Check the generated captions in `Type` against the skyline and leaves. Van lettering lives separately in `VanType`.
