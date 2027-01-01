# City Bikes appearance

City Bikes builds its station signs and vehicle graphics when a city loads. It paints trucks navy and other fleet vehicles black, leaving shared game materials and meshes unchanged. Decorative objects have no collision or simulation behavior.

## Distribution van

The North American delivery van uses a fitted wrap. The first City Bikes van supplies the body measurements. The fitter checks both sides, the rear doors, the roof and the hood before displaying any of them. Openings expose the original glass, handles, door seams and lights. The carrier, cargo and save data are unchanged. Other van bodies and incompatible fits use the previous three logo panels.

All vans share one wrap mesh, one material and one 2048 × 2048 embedded print from `Assets/Branding/VanWrap.png`. The native mesh is borrowed only while fitting. The print contains original artwork only. The following rectangles use pixels measured from the upper left. Keep the unused navy area above the roof clear for the plain roof option.

| Surface | Left | Top | Width | Height |
| --- | ---: | ---: | ---: | ---: |
| Driver side | 16 | 16 | 1600 | 640 |
| Passenger side | 16 | 688 | 1600 | 640 |
| Rear | 16 | 1360 | 680 | 653 |
| Roof | 728 | 1360 | 1296 | 636 |
| Hood | 1648 | 16 | 384 | 230 |

The van uses the same languages and English fallback as the station signs. After a language change, the next branding refresh updates the existing vans, even while paused. Only the active language needs a texture. The alternate three-logo vans share one separate lettering mesh.

The hood and rear doors are navy. The roof bicycle is upright when the cab faces right. Each language has one transparent 1300 × 400 sheet in `Assets/Branding/VanType`. Match letter height across languages and let names vary in width. On the driver’s side, start the lettering 96 pixels past the cab window. On the passenger side, align it with the skyline. Leave 24 pixels between the truck lettering and the sun on both sides.

| Text | Sheet origin | Width × height | Wrap origin |
| --- | --- | --- | --- |
| Fallback logo | 0, 0 | 336 × 200 | Separate mesh |
| Van driver | 0, 200 | 490 × 200 | 648, 83 |
| Van passenger | 490, 200 | 448 × 200 | 590, 752 |
| Van rear | 336, 0 | 260 × 143 | 59, 1700 |
| Truck driver, right aligned | 976, 0 | 317 × 200 | 36, 36 |
| Truck passenger, left aligned | 938, 200 | 317 × 200 | 1175, 364 |
| Truck rear | 596, 0 | 380 × 200 | 1090, 1540 |

The wrap uses a fully opaque RGB print with HDRP's transparent pass and depth writes. This draws the vinyl after projected pavement, while keeping the headlights, other vehicles and nearby objects in front when appropriate. The wrap renderer uses the vehicle decal layer and preserves the light layers.

### In-game verification

1. Check both sides, the lettering below the left rear window, the roof from above and the lights while braking. Look in sunlight, shade and at night.
2. Follow a moving van through a paved driveway or painted surface. Watch the roof and sides *during motion* and after pausing. Zoom out and back in, then check from behind another object to confirm proper occlusion.
3. Change the language while paused, compare existing vans with the station signs, then switch back. Check the original three-logo layout with `vanWrap` disabled and the plain roof with `vanRoofLettering` disabled. Restore the prior settings.
4. With support diagnostics enabled, `branding-status.txt` shows `stationLanguage` and `vanLanguage`. After a van appears, `vanWrap` shows the active shader or `fallback`. It reads `pending` before a van appears and `disabled` when switched off.

## Distribution truck

The two containers share a continuous scene on each side. The front roof carries the bicycle, the rear roof is navy and the left rear door carries the name. `TruckWrapLayout.cs` maps seven inset panels onto the native container. A different container size falls back to the three logo panels.

The truck shares the van’s language sheets and rendering settings. Check both sides on turns, the gap between containers, the roof with the cab facing right and the rear doors. With diagnostics enabled, `truckWrap` reports the active language, `pending` before the first truck or `fallback` for the original logos.

## Station placement

Each station uses its saved prefab name to select a local mounting point. The three timber storage buildings have a framed sign on the wall to the left of the door. The standard hub has an angled stand just inside the hedge opening. The large hub uses the lawn beside its parking sign. The underground hub uses the recessed space beside its glass entrance.

The branding refresh checks the base of each freestanding sign, including its rotation and 15 cm of clearance. It reads walking polygons, rack lanes, hedge curves and visible prop bounds in building coordinates. A blocked custom position falls back to the measured mounting point. If that is blocked too, the sign stays hidden until a later refresh finds it clear. The mod leaves the building's walking areas, paths, parking capacity and landscaping intact.

Wall signs and freestanding signs share the same localized artwork. Wall mounting points and sign dimensions are fixed to fit the facade. The stand controls below apply to the three hubs.

## Sidewalk stations

`SidewalkStationModel.cs` builds three levels of detail for each station size. Flat rows share meshes. On slopes and curves, each level follows the same parking lane. The two kiosk signs share the building artwork and appear at the two closest levels. The distant model keeps the dock row and lamp heads.

Each level uses one opaque mesh for the hardware. The face shading comes from a shared 2 × 16 palette so pavement and road markings stay off the paint. The streetlight switch selects the palette. Native lights illuminate the road and sidewalk.

`SidewalkSelection.cs` builds two shared shapes for picking and highlighting, one for a dock and one for the kiosk. Each follows the same point on the fitted lane as its visible counterpart. During a hover, the game substitutes a temporary station. Keep the original renderers attached so the hardware stays still.

Count both sign faces where visible when checking triangle budgets. The game supplies the parked vehicles separately. File scanners cannot see the station meshes generated in memory.

## Controls

`ModsSettings/BikesharePrototype/branding-control.json` is polled every two real seconds, including while paused. With support diagnostics enabled, `branding-status.txt` reports the shader, sign source, language and number of visible signs.

| Setting | Purpose |
| --- | --- |
| `enabled` | Enable or remove decorative signs, wraps and logo panels. The van keeps its black base paint. |
| `vanWrap` | Use the illustrated wrap on compatible City Bikes vans. Set to false to restore the three logo panels. Defaults to true. |
| `vanRoofLettering` | Show the bicycle icon on the roof. The original setting name is retained for compatibility. Set to false for plain navy. Defaults to true. |
| `signPrefab` | Exact upright sign prefab override; empty selects a loaded Stand01/Stand02/signboard candidate. A-frame and ADDAD replacement names are excluded. |
| `signHeight` | Total reused sign height, in metres. Default 2.1. |
| `signSideOffset`, `signFrontOffset` | Adjust the stand in metres relative to the hub's mounting point. The existing defaults of 0 and -0.35 preserve that point. |
| `signBoardBottom`, `signBoardTop`, `signBoardWidth` | Fit the board inside the native upright frame, as fractions of its total height/width. Defaults 0.18, 0.98, 0.90. |
| `signBoardZ` | Move the board and its attached logos toward/away from the frame's centre plane, in metres. |
| `signLogoX`, `signLogoY`, `signLogoZ` | Small logo adjustments relative to the board. Positive Z moves both logos outward. |
| `sideX`, `sideY`, `sideZ`, `sideWidth` | Original side logos only. `sideX=0` samples the body mesh at the requested height and length. |
| `rearX`, `rearY`, `rearZ`, `rearWidth` | Original rear logo only. `rearZ=0` samples the rear body surface at the requested height. |
| `shaderName` | Optional diagnostic override for the logo material shader. |
| `focusVan` | Opt-in appearance-test camera. Follows only the active empty/collection probe van using the game's native orbit camera. Default false. |

Existing controls files can omit both wrap settings. The fitter recognizes `NA_DeliveryVan01` by its source prefab name, since the game can display more than one native model as “Delivery Van”.
