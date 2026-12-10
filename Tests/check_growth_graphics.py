"""Check the inactive HAR attachment example and its own directional assets."""
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
example = root / "Examples" / "GM_ConditionalAddons.xml.disabled"
patch = ET.parse(example).getroot()
assert patch.tag == "Patch"
operation = patch.find("Operation")
assert operation.get("Class") == "PatchOperationAdd"
assert operation.findtext("xpath") == 'Defs/AlienRace.RaceSettings[defName="HAR_AlienRaceSettings_Humans"]'
addons = operation.findall("./value/universalBodyAddons/li")
assert len(addons) == 2
assert len({addon.findtext("name") for addon in addons}) == 2
for addon in addons:
    path = addon.findtext("path")
    assert path == "GrowthMass/Proof/GM_StageArrow"
    for direction in ("north", "east", "south", "west"):
        assert (root / "Textures" / f"{path}_{direction}.png").is_file()
    conditions = addon.findall("./conditions/li")
    assert len(conditions) == 1
    assert conditions[0].get("Class") == "GrowthMass.ConditionGrowthState"
assert addons[0].findtext("./conditions/li/profile") == "GM_Bulk"
assert addons[0].findtext("./conditions/li/minStage") == "GM_Broad"
assert addons[1].findtext("./conditions/li/minKg") == "400"
assert not (root / "Patches" / "GM_ConditionalAddons.xml").exists(), "Example must remain inactive"
print("PASS inactive example: two conditions and four directional assets")
