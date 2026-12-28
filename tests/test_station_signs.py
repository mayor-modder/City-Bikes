"""Keep the shared poster, locale manifest and embedded raster lettering in sync."""
import json
from pathlib import Path
import struct
import unittest
import xml.etree.ElementTree as ET
import zlib


PROJECT = Path(__file__).resolve().parents[1] / "CityBikes"
ART = PROJECT / "Assets" / "Branding"
LANGUAGES = {
    "en-US", "da-DK", "sv-SE", "de-DE", "es-ES", "fr-FR", "it-IT", "ja-JP", "ko-KR", "nl-NL", "pl-PL",
    "pt-BR", "ru-RU", "zh-HANS", "zh-HANT",
}


class StationSignTests(unittest.TestCase):
    def png(self, file):
        data = file.read_bytes()
        self.assertEqual(data[:8], b"\x89PNG\r\n\x1a\n")
        offset = 8
        compressed = bytearray()
        while offset < len(data):
            size, tag = struct.unpack_from(">I4s", data, offset)
            start, end = offset + 8, offset + 8 + size
            self.assertEqual(zlib.crc32(data[offset + 4:end]), struct.unpack_from(">I", data, end)[0])
            if tag == b"IHDR":
                width, height, depth, color, _, _, interlace = struct.unpack_from(">IIBBBBB", data, start)
                self.assertEqual((depth, interlace), (8, 0))
            elif tag == b"IDAT":
                compressed.extend(data[start:end])
            offset = end + 4
        self.assertEqual(tag, b"IEND")
        self.assertIn(color, (2, 6))
        rows = zlib.decompress(compressed)
        self.assertEqual(len(rows), height * (1 + width * (4 if color == 6 else 3)))
        return width, height, color

    def test_each_game_language_has_distinct_fitted_type(self):
        poster_width, poster_height, _ = self.png(ART / "sign.png")
        spec = json.loads((ART / "station-signs.json").read_text(encoding="utf-8"))
        self.assertEqual(set(spec), LANGUAGES)
        files = {file.stem: file for file in (ART / "Type").glob("*.png")}
        self.assertEqual(set(files), LANGUAGES)
        self.assertEqual(len({f.read_bytes() for f in files.values()}), len(files))
        for locale, file in files.items():
            with self.subTest(locale=locale):
                lines = spec[locale]["lines"]
                self.assertEqual(len(lines), 1 if locale == "da-DK" else 2)
                self.assertTrue(all(line.strip() for line in lines))
                width, height, color = self.png(file)
                self.assertEqual((width, color), (poster_width, 6))
                self.assertLess(height, poster_height)
        self.assertEqual(spec["zh-HANS"]["font"], "SC")
        self.assertEqual(spec["zh-HANT"]["font"], "TC")

    def test_van_type_covers_the_same_locales_as_station_signs(self):
        self.assertEqual(self.png(ART / "TruckWrap.png"), (2048, 2048, 2))
        self.assertEqual(self.png(ART / "VanWrap.png"), (2048, 2048, 2))
        files = {file.stem: file for file in (ART / "VanType").glob("*.png")}
        self.assertEqual(set(files), LANGUAGES)
        self.assertEqual(len({f.read_bytes() for f in files.values()}), len(files))
        for locale, file in files.items():
            with self.subTest(locale=locale):
                self.assertEqual(self.png(file), (1300, 400, 6))

    def test_type_lives_inside_main_assembly(self):
        project = ET.parse(PROJECT / "CityBikes.csproj")
        assets = {entry.get("Include").replace("\\", "/"): entry
                  for entry in project.findall(".//EmbeddedResource[@Include]")}
        type_asset = assets["Assets/Branding/Type/*.png"]
        self.assertEqual(type_asset.get("WithCulture"), "false")
        self.assertEqual(type_asset.get("LogicalName"), "Bikeshareprototype.StationText.%(Filename).png")
        self.assertEqual(assets["Assets/Branding/TruckWrap.png"].get("LogicalName"),
                         "Bikeshareprototype.TruckWrap.png")
        van_type = assets["Assets/Branding/VanType/*.png"]
        self.assertEqual(van_type.get("WithCulture"), "false")
        self.assertEqual(van_type.get("LogicalName"), "Bikeshareprototype.VanText.%(Filename).png")
        self.assertEqual(assets["Assets/Branding/VanWrap.png"].get("LogicalName"),
                         "Bikeshareprototype.VanWrap.png")
