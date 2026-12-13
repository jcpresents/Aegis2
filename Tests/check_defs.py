"""Static XML and reference-model checks; does not execute the C# or RimWorld."""
from pathlib import Path
import xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
for p in root.rglob('*.xml'): ET.parse(p)
def defs(n): return list(ET.parse(root/'Defs/GrowthDefs'/n).getroot())
settings=defs('Settings.xml')[0]; cap=float(settings.findtext('maxMass')); assert cap>0
profiles={e.findtext('defName'):e for e in defs('Profiles.xml')}; stages={e.findtext('defName') for e in defs('Stages.xml')}; assert settings.findtext('defaultProfile') in profiles
for e in profiles.values():
    assert 0 <= float(e.findtext('assignmentWeight')) < float('inf')
    rows=[(float(x.findtext('threshold')),float(x.findtext('exitThreshold')),x.findtext('stage')) for x in e.findall('stages/li')]
    assert all(0<=b<=a<=1 and c in stages for a,b,c in rows)
    assert len({a for a,b,c in rows})==len(rows)==len({c for a,b,c in rows})
    for curve in e.findall('*'):
        if curve.tag.endswith('Curve'):
            xs=[float(x.text.strip('()').split(',')[0]) for x in curve.findall('points/li')]; assert xs==sorted(set(xs)) and xs[0]==0 and xs[-1]==1

def stage(profile, mass, previous=None):
    rows=sorted((float(x.findtext('threshold')),float(x.findtext('exitThreshold')),x.findtext('stage')) for x in profiles[profile].findall('stages/li')); p=mass/cap
    if p<=0 or previous not in [x[2] for x in rows]: return next((c for a,b,c in reversed(rows) if a<=p),None)
    i=next(i for i,x in enumerate(rows) if x[2]==previous)
    while i+1<len(rows) and p>=rows[i+1][0]: i+=1
    while i>=0 and p<rows[i][1]: i-=1
    return rows[i][2] if i>=0 else None
prev=None
for kg,expected in [(0,'Normal'),(350,'Broad'),(320,'Broad'),(299,'Normal'),(700,'Hulk'),(660,'Hulk'),(649,'Broad'),(0,'Normal')]:
    prev=stage('GM_Bulk',kg,prev); assert prev=='GM_'+expected,(kg,prev)
assert cap*600/(60*float(settings.findtext('growthSeconds')))==500
print('XML parsing, references, curve order, hysteresis reference cases and timing arithmetic passed.')
