"""Check Furskin body mappings and the inactive HAR attachment example."""
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
fur = ET.parse(root / "Patches" / "Furskin.xml").find("Operation")
assert fur.get("Class") == "PatchOperationConditional"
assert fur.findtext("xpath") == 'Defs/FurDef[defName="Furskin"]'
addition = fur.find("match")
assert addition.get("Class") == "PatchOperationAdd"
assert addition.findtext("xpath") == fur.findtext("xpath") + "/bodyTypeGraphicPaths"
bodies = ET.parse(root / "Defs" / "BodyTypeDefs" / "Curvy.xml")
names = sorted(node.text for node in bodies.findall("BodyTypeDef/defName"))
assert names == ["Curvy", "Curvy_Huge"]
assert sorted(node.tag for node in addition.find("value")) == names
for name in names:
    path = addition.findtext("value/" + name)
    assert path == f"Things/Pawn/Humanlike/Bodies/FurCovered_{name}"
    for direction in ("north", "east", "south"):
        assert (root / "Textures" / f"{path}_{direction}.png").is_file()
print("PASS Furskin mappings for both GrowthMass bodies and six directional assets")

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
