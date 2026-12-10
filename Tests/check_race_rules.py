"""Check config and original-port compatibility; reference model, not executed C#.
Usage: python Tests/check_race_rules.py [path/to/Xenohumans-Anthromorphs-1.7-v0.1.zip]
"""
from pathlib import Path
import sys
import zipfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
base = root / 'Defs/GrowthDefs'
read = lambda n: ET.parse(base / n).getroot()
rules = list(read('RaceRules_Anthromorphs.xml'))
profiles = {e.findtext('defName') for e in read('Profiles.xml')}
stages = {e.findtext('defName'):e for e in read('Stages.xml')}
package = 'AveryTheKitty.XenohumansAnthromorphs'
expected = {
    'Avianmorph': 'Thin', 'Bovinemorph': 'Fat', 'Caninemorph': 'Thin',
    'Cervinemorph': 'Thin', 'Dragomorph': 'Hulk', 'Felinemorph': 'Thin',
    'Gnollmorph': 'Hulk', 'Lagomorph': 'Thin', 'Vulpinemorph': 'Thin',
}
by_race = {}
for rule in rules:
    assert rule.get('MayRequire') == package
    assert rule.findtext('defaultProfile') in profiles
    allowed = {x.text for x in rule.findall('allowedBodyTypes/li')}
    assert len(allowed) == 3 and {'Male','Female'} <= allowed
    for e in rule.findall('races/li'):
        race = e.text
        assert race not in by_race
        by_race[race] = rule
        assert allowed == {'Male','Female',expected[race.removeprefix('ATK_')]}
assert set(by_race) == {'ATK_'+r for r in expected}

# Reference result for the default race rules, including fall back to baseline.
for race, rule in by_race.items():
    allowed = {x.text for x in rule.findall('allowedBodyTypes/li')}
    subs = {e.findtext('from'):e.findtext('to') for e in rule.findall('bodyTypeSubstitutions/li')}
    native = expected[race.removeprefix('ATK_')]
    for stage, result in [('GM_Normal',None), ('GM_Broad','Fat' if native=='Fat' else None), ('GM_Hulk',native if native in {'Fat','Hulk'} else None)]:
        requested = stages[stage].findtext('bodyType')
        candidate = subs.get(requested,requested)
        assert (candidate if candidate in allowed else None) == result, (race,stage,candidate,result)
print('PASS: 9 uniquely covered races, 27 expected stage outcomes; conditional dependency and references valid.')

if len(sys.argv) > 1:
    with zipfile.ZipFile(sys.argv[1]) as archive:
        names = set(archive.namelist())
        about = next(n for n in names if n.endswith('/About/About.xml'))
        assert ET.fromstring(archive.read(about)).findtext('packageId') == package
        prefix = about.removesuffix('About/About.xml')
        verified = 0
        for race, rule in by_race.items():
            species = race.removeprefix('ATK_')
            xml = ET.fromstring(archive.read(f'{prefix}1.7/Defs/Races/{species}/Races.xml'))
            e = next(e for e in xml if e.findtext('defName') == race)
            allowed = {x.text for x in rule.findall('allowedBodyTypes/li')}
            har = {x.text for x in e.findall('alienRace/generalSettings/alienPartGenerator/bodyTypes/li')}
            assert allowed == har - {'Baby','Child'}, (race,allowed,har)
            body_paths = {x.get('For'):x.text for x in e.findall('alienRace/graphicPaths/body/extendedGraphics/BodyType')}
            for body in allowed:
                path = body_paths[body]
                assert f'/Xenohumanlike/{species}/' in path, (race,body,path)
                for direction in ('east','north','south'):
                    assert f'{prefix}1.7/Textures/{path}_{direction}.png' in names, (race,body,direction)
                    verified += 1
        print(f'PASS: all nine race rules match HAR adult-body lists and {verified} species-native directional body sprites in the supplied port.')
else:
    print('Port texture cross-check skipped; provide the original port ZIP as an argument to run it.')
