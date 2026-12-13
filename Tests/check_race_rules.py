"""Check Anthromorph rules against installed HAR race definitions or a supplied port ZIP.
Usage: py -3 Tests/check_race_rules.py [port-folder | port.zip]
"""
from pathlib import Path
import sys
import zipfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
port = Path(sys.argv[1]) if len(sys.argv) > 1 else root.parent / 'Xenohumans-Anthromorphs-1.7'
package = 'AveryTheKitty.XenohumansAnthromorphs'
species_names = {
    "Avianmorph", "Bovinemorph", "Caninemorph", "Cervinemorph", "Dragomorph",
    "Felinemorph", "Gnollmorph", "Lagomorph", "Vulpinemorph",
}
masked = {"Cervinemorph", "Felinemorph", "Vulpinemorph"}

class Port:
    def __init__(self, path):
        self.path = path
        self.archive = zipfile.ZipFile(path) if path.is_file() else None
        if self.archive:
            about = next(n for n in self.archive.namelist() if n.endswith('/About/About.xml'))
            self.prefix = about.removesuffix('About/About.xml')
            self.names = set(self.archive.namelist())
        else:
            assert path.is_dir(), f'Port not found: {path}'

    def read(self, relative):
        return self.archive.read(self.prefix + relative) if self.archive else (self.path / relative).read_bytes()

    def exists(self, relative):
        return self.prefix + relative in self.names if self.archive else (self.path / relative).is_file()

    def close(self):
        if self.archive:
            self.archive.close()

source = Port(port)
try:
    assert ET.fromstring(source.read('About/About.xml')).findtext('packageId') == package
    read = lambda name: ET.parse(root / 'Defs/GrowthDefs' / name).getroot()
    rules = list(read('RaceRules_Anthromorphs.xml'))
    stages = {e.findtext('defName'): e for e in read('Stages.xml')}
    by_race = {}
    for rule in rules:
        assert rule.get('MayRequire') == package
        assert rule.find('defaultProfile') is None, 'Shipped races use weighted assignment'
        assert rule.find('allowedBodyTypes') is None, 'Shipped adult allowlists must be removed'
        for item in rule.findall('races/li'):
            assert item.text not in by_race
            by_race[item.text] = rule
    assert set(by_race) == {'ATK_' + species for species in species_names}

    verified_sprites = verified_masks = 0
    verified_stages = 0
    for race, rule in by_race.items():
        species = race.removeprefix('ATK_')
        xml = ET.fromstring(source.read(f'1.7/Defs/Races/{species}/Races.xml'))
        definition = next(e for e in xml if e.findtext('defName') == race)
        supported = {e.text for e in definition.findall('alienRace/generalSettings/alienPartGenerator/bodyTypes/li')}
        adult = supported - {'Baby', 'Child'}
        assert rule.findtext('useFemaleHumanStages') == 'true'
        assert {'Male', 'Female', 'Thin', 'Fat', 'Hulk', 'Curvy', 'Curvy_Huge'} == adult, (race, adult)
        for node in definition.iter():
            if (node.get('For') or node.tag) in ('Curvy', 'Curvy_Huge') or node.text in ('Curvy', 'Curvy_Huge'):
                assert node.get('MayRequire') == 'growthmass.core', (race, node.tag)
        offsets = definition.findall("alienRace/generalSettings/alienPartGenerator//offsets/*/bodyTypes")
        assert offsets and all(adult <= {child.tag for child in entry} for entry in offsets), race
        body_paths = {e.get('For'): e.text for e in definition.findall('alienRace/graphicPaths/body/extendedGraphics/BodyType')}
        for body in adult:
            path = body_paths[body]
            assert path == f'Things/Pawn/Xenohumanlike/{species}/Bodies/Naked_{body}', (race, body, path)
            for direction in ('east', 'north', 'south'):
                assert source.exists(f'1.7/Textures/{path}_{direction}.png'), (race, body, direction)
                verified_sprites += 1
                if species in masked:
                    assert source.exists(f"1.7/Textures/{path}_{direction}m.png"), (race, body, direction, "mask")
                    verified_masks += 1

        substitutions = {e.findtext('from'): e.findtext('to') for e in rule.findall('bodyTypeSubstitutions/li')}
        natural = read("Natural.xml")
        sprites = {d.findtext('defName'): d for d in natural if d.tag == 'GrowthMass.GrowthStageDef'}
        for steps, stage_name in enumerate(('GM_Normal', 'GM_Broad', 'GM_Hulk')):
            stage = stages[stage_name]
            assert stage.find('bodyType') is None
            assert int(stage.findtext('naturalStageSteps', '0')) == steps
            for profile in natural:
                name = profile.findtext('defName')
                if name not in ('GM_Standard', 'GM_HulkBuild'):
                    continue
                for sex in ('male', 'female'):
                    chain = profile.findall('stages/li')
                    expected_chain = ['Thin', sex.title()]
                    if sex == 'female':
                        chain += profile.findall('femaleHumanAdditions/li')
                        expected_chain += ['Curvy', 'Curvy_Huge']
                    expected_chain.append('Fat' if name == 'GM_Standard' else 'Hulk')
                    chain.sort(key=lambda e: float(e.findtext('threshold')))
                    assert len(chain) == len(expected_chain)
                    for start in range(len(chain)):
                        index = min(start + steps, len(chain) - 1)
                        sprite = sprites[chain[index].findtext('stage')]
                        body = sprite.findtext(sex + 'BodyType') or sprite.findtext('bodyType')
                        expected = expected_chain[index]
                        assert substitutions.get(body, body) == expected and expected in supported, (race, name, index)
            verified_stages += 1
    assert verified_stages == 27 and verified_sprites == 189 and verified_masks == 63
    print(f'PASS: {len(by_race)} races, {verified_stages} expected stage outcomes, {verified_sprites} native directional body sprites and {verified_masks} masks from {port}')
finally:
    source.close()
