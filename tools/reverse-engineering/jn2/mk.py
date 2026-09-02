import json, os

JN2 = os.path.join(
    os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")),
    "Sample", "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)", "DATA1")
OMT = os.path.join(JN2, "omt")
have = {f.lower(): f for f in os.listdir(OMT)}

L = {
 'L1_A': ('CLevel01_AGame', 0x486580,0x507444,0x486730,'level1_A.omt','wintersky.omt',False),
 'L1_B': ('CLevel01_BGame', 0x486990,0x507aa4,0x486b40,'level1_B.omt','dusksky.omt',  False),
 'L1_C': ('CLevel01_CGame', 0x486d90,0x508104,0x486f40,'level1_C.omt','nightsky.omt', False),
 'LV1A': ('CLevel01AGame',  0x4871b0,0x508764,0x487360,'level1a.omt',  None,          False),
 'LV1B': ('CLevel01BGame',  0x4874f0,0x508dc4,0x4876a0,'level1b.omt',  None,          False),
 'LV1C': ('CLevel01CGame',  0x487830,0x509424,0x4879e0,'level1c.omt',  None,          False),
 'LV1D': ('CLevel01DGame',  0x487b70,0x509a84,0x487d50,'level1d.omt', 'skylevel1d.omt',False),
 'LV1E': ('CLevel01EGame',  0x487f60,0x50a0e4,0x4880c0,'level3.omt',   None,          False),
 'LV1F': ('CLevel01FGame',  0x4881f0,0x50a744,0x488350,'level1f.omt', 'space.omt',    False),
 'LEV1': ('CLevel01Game',   0x488560,0x50ada4,0x488720,'level1.omt',  'wintersky.omt',False),
 'LV2A': ('CLevel02AGame',  0x488950,0x50b404,0x488ab0,'level2a.omt',  None,          False),
 'LV2B': ('CLevel02BGame',  0x488c70,0x50ba64,0x488dd0,'level2b.omt', 'bluesky3.omt', True),
 'LEV2': ('CLevel02Game',   0x4890d0,0x50c0c4,0x489280,'level2.omt',  'bluesky3.omt', True),
 'LV3A': ('CLevel03AGame',  0x489560,0x50c724,0x4896c0,'level3A.omt', 'bluesky3.omt', False),
 'LV3B': ('CLevel03BGame',  0x4898e0,0x50cd84,0x489a40,'level3B.omt',  None,          False),
 'LV3C': ('CLevel03CGame',  0x489bd0,0x50d3e4,0x489d30,'level3c.omt', 'skylevel5.omt',False),
 'LV3D': ('CLevel03DGame',  0x489f10,0x50da44,0x48a080,'level3D.omt',  None,          False),
 'LV3E': ('CLevel03EGame',  0x48a210,0x50e0a4,0x48a370,'level3.omt',   None,          False),
 'LEV3': ('CLevel03Game',   0x48a500,0x50e704,0x48a6b0,'level3.omt',   None,          False),
 'LV4A': ('CLevel04aGame',  0x48a840,0x50ed64,0x48a9f0,'level4a.omt', 'nightsky.omt', False),
 'LV4B': ('CLevel04BGame',  0x48ac00,0x50f3c4,0x48ade0,'level4b.omt',  None,          False),
 'LV4C': ('CLevel04cGame',  0x48afe0,0x50fa24,0x48b190,'level4c.omt', 'bluesky3.omt', True),
 'LV4D': ('CLevel04DGame',  0x48b490,0x510084,0x48b640,'level4d.omt', 'nightsky.omt', False),
 'LEV4': ('CLevel04Game',   0x48b8b0,0x5106e4,0x48ba60,'level4.omt',  'bluesky3.omt', True),
 'LV5A': ('CLevel05aGame',  0x48bd60,0x510d44,0x48bf10,'level5a.omt',  None,          False),
 'L5B1': ('CLevel05B1Game', 0x48c0a0,0x5113a4,0x48c200,'level5b1.omt', None,          False),
 'LV5B': ('CLevel05BGame',  0x48c390,0x511a04,0x48c4f0,'level5b.omt',  None,          False),
 'LV5C': ('CLevel05CGame',  0x48c680,0x512064,0x48c7e0,'level5c.omt', 'skydowntown.omt',False),
 'LV5F': ('CLevel05FGame',  0x48c9b0,0x5126c4,0x48c7e0,'level5c.omt', 'skydowntown.omt',False),
 'LEV5': ('CLevel05Game',   0x48cb50,0x512d24,0x48cd00,'level5.omt',   None,          False),
 'LV6A': ('CLevel06AGame',  0x48ce90,0x513384,0x48d040,'level6a.omt',  None,          False),
 'LEV6': ('CLevel06Game',   0x48d250,0x5139e4,0x48d400,'level6.omt',   None,          False),
 'LEV7': ('CLevel07Game',   0x48d610,0x514044,0x48d7c0,'level7.omt',  'space.omt',    False),
 'LPRO': ('CLevelPromotion',0x48da20,0x5146a4,0x48db80,'Bonus01.omt',  None,          False),
 'VR01': ('CLevelVR01',     0x48dcc0,0x514d04,0x48de20,'vr01.omt',    'skyvr01.omt',  False),
 'VR02': ('CLevelVR02',     0x48dff0,0x515364,0x48e150,'vr02.omt',     None,          False),
}
GAM = [('Level1','LEV1'),('level1_a','L1_A'),('level1_b','L1_B'),('level1_c','L1_C'),
 ('level1b','LV1B'),('level1c','LV1C'),('level1d','LV1D'),('Level2','LEV2'),('Level3','LEV3'),
 ('Level3a','LV3A'),('Level3b','LV3B'),('Level3c','LV3C'),('Level3d','LV3D'),('Level3e','LV3E'),
 ('level4','LEV4'),('level4a','LV4A'),('Level4b','LV4B'),('Level4C','LV4C'),('Level5','LEV5'),
 ('Level5a','LV5A'),('level5b','LV5B'),('level5b1','L5B1'),('Level5c','LV5C'),('Level5d','LEV5'),
 ('Level5e','LEV5'),('Level5f','LV5F'),('Promotion','LPRO'),('Template','LEV2'),
 ('VR01','VR01'),('VR02','VR02')]

def exists(n):
    return n is not None and n.lower() in have

levelSkies = {}
detail = {}
for stem, code in GAM:
    cls, ctor, vtb, ig, cont, sky, tod = L[code]
    levelSkies[stem] = sky
    detail[stem] = dict(
        gamFourCC=code, gameClass=cls,
        ctorVA=hex(ctor), ctorFileOff=hex(ctor - 0x401000 + 0x1000),
        vtableVA=hex(vtb), initGameVA=hex(ig), initGameFileOff=hex(ig - 0x401000 + 0x1000),
        levelContainer=cont, levelContainerPresent=exists(cont),
        sky=sky, skyPresent=exists(sky),
        skyPushedAs=(None if sky is None else 'omt\\' + sky),
        timeOfDaySelector=tod,
        timeOfDayAlternatives=(['bluesky3.omt', 'dusksky.omt', 'nightsky.omt'] if tod else None))

shipped = {x[1] for x in GAM}
unused = {c: dict(gameClass=L[c][0], ctorVA=hex(L[c][1]), initGameVA=hex(L[c][3]),
                  levelContainer=L[c][4], levelContainerPresent=exists(L[c][4]),
                  sky=L[c][5], skyPresent=exists(L[c][5]))
          for c in L if c not in shipped}

TOD = (
 "Alive. The three-way day/dusk/night selector survives verbatim from JN1: virtual slot +0xb4 "
 "(InitGame) calls virtual slot +0x16c, whose implementation is at VA 0x483bf0 (file 0x83bf0). It does "
 "push 0x5345d0 (\"SCENE\"); call 0x497a40 (task-counter lookup); cmp eax,0xfa; jge -> if < 250 return 0; "
 "else xor ecx,ecx / cmp eax,0x140 / setge cl / inc ecx -> 1 for 250..319, 2 for >= 320. InitGame then "
 "switches 0 -> omt\\bluesky3.omt (day), 1 -> omt\\dusksky.omt, 2 -> omt\\nightsky.omt. Only four level "
 "classes still call it: CLevel02Game (LEV2, InitGame 0x489280, selector call at 0x489379), CLevel02BGame "
 "(LV2B, 0x488dd0, call at 0x488ec9), CLevel04cGame (LV4C, 0x48b190, call at 0x48b1f5) and CLevel04Game "
 "(LEV4, 0x48ba60, call at 0x48bac5). Every other JN2 level hard-codes one sky. JN2's own answer to time "
 "of day is instead separate authored level variants: level1_a / level1_b / level1_c are the same map with "
 "wintersky / dusksky / nightsky baked into three distinct classes (CLevel01_AGame / _B / _C, InitGame "
 "0x486730 / 0x486b40 / 0x486f40), a scheme JN1 did not have.")

skyStrings = {
 'omt\\wintersky.omt': '0x53b788', 'omt\\dusksky.omt': '0x53b808', 'omt\\nightsky.omt': '0x53b880',
 'omt\\skylevel1d.omt': '0x53ba2c', 'omt\\bluesky3.omt': '0x53bb8c', 'omt\\skylevel5.omt': '0x53bcd4',
 'omt\\skydowntown.omt': '0x53c0ec', 'omt\\skyvr01.omt': '0x53c330', 'omt\\space.omt': '0x53bab0'}

allskies = ['wintersky.omt', 'dusksky.omt', 'nightsky.omt', 'skylevel1d.omt', 'bluesky3.omt',
            'skylevel5.omt', 'skydowntown.omt', 'skyvr01.omt', 'space.omt']

out = {
 'levelSkies': levelSkies,
 'timeOfDay': TOD,
 'evidence': {
  'exe': os.path.join(JN2, "Neutron2.exe"),
  'imageBase': '0x400000',
  'textSection': {'va': '0x401000', 'vsize': '0xc8efe', 'rawPtr': '0x1000'},
  'fileOffsetFormula': 'fileOff = VA - 0x401000 + 0x1000 (.text)',
  'method': [
   'Enumerated every ASCII "*.omt" literal in the image (64) and every dword xref to it inside .text.',
   'Level-name table: 29 records of {char[4] fourCC stored byte-reversed, char[32] filename} at VA 0x53d818 '
   '(file 0x13d818), stride 0x24 -- the same record shape as the class registry at 0x53ca50. Runs LEV1..VR02, '
   'referenced once, from VA 0x4a6c55.',
   'Each level game class has a ctor that pushes its uppercase name ("CLEVEL04CGAME") and its own fourCC as a '
   'push imm32 read big-endian (push 0x4334564c = LV4C at 0x48b099), then stores its primary vtable.',
   'InitGame is virtual slot +0xb4 of that vtable; reading slot 0xb4 gives the loader body and walking it lists '
   'the container pushes in order.',
   'Sky container strings are handed to VA 0x410850 (std::string ctor) then to virtual +0xe8 on the freshly '
   'created sky object; the level container instead goes through VA 0x410960 and virtual +0xe4.',
   'The sky object is created by the by-fourCC factory at VA 0x4912d0 with push 0x33534b59 = 3SKY. 3SKY is NOT '
   'among the 97 records of the class registry at 0x53ca50, so a sky is only ever created from code.',
   'Each shipped .gam was matched to its class by the .gam file\'s own first four bytes, which are exactly this '
   'fourCC (Level5d.gam starts LEV5, Template.gam starts LEV2, Promotion.gam starts LPRO).'],
  'skyClassCode': {'fourCC': '3SKY', 'pushImm': '0x33534b59', 'factoryVA': '0x4912d0', 'inClassRegistry': False},
  'timeOfDaySelectorVA': '0x483bf0', 'timeOfDaySelectorFileOff': '0x83bf0',
  'timeOfDaySelectorVtableSlot': '0x16c', 'initGameVtableSlot': '0xb4',
  'sceneCounterString': {'value': 'SCENE', 'va': '0x5345d0'}, 'sceneCounterLookupVA': '0x497a40',
  'sceneCounterThresholds': {'day(0)': '< 0xfa', 'dusk(1)': '0xfa..0x13f', 'night(2)': '>= 0x140'},
  'jn1Counterpart': {'selectorVA': '0x44df50', 'note': 'same shape, same SCENE counter, same 250/320 thresholds'},
  'levelNameTableVA': '0x53d818', 'levelNameTableFileOff': '0x13d818', 'levelNameTableRecords': 29,
  'levelNameTableStride': '0x24', 'levelNameTableXref': '0x4a6c55',
  'skyStringVAs': skyStrings,
  'skyContainersPresentInOmtDir': {n: (n.lower() in have) for n in allskies},
  'missingSkyContainers': [n for n in allskies if n.lower() not in have],
  'missingSkyContainersOnlyUsedBy': {
    'space.omt': ['CLevel01FGame (LV1F, no .gam ships)', 'CLevel07Game (LEV7, no .gam ships)']},
  'perLevel': detail,
  'loaderClassesWithNoShippedGam': unused,
  'notes': [
   'Level5d.gam and Level5e.gam both carry fourCC LEV5, so they run CLevel05Game and load level5.omt with no '
   'sky object at all; Level5f.gam carries LV5F, whose class CLevel05FGame does not override InitGame and '
   'inherits CLevel05CGame::InitGame at 0x48c7e0 (level5c.omt + omt\\skydowntown.omt).',
   'Template.gam carries fourCC LEV2, i.e. it is authored against CLevel02Game -- a three-way day/dusk/night '
   'level whose own container level2.omt was not shipped.',
   'Promotion.gam carries LPRO -> CLevelPromotion, InitGame 0x48db80, which loads Bonus01.omt and no sky. '
   'promotion.omt exists in omt/ but is never named from code, so it must be referenced from Promotion.gam rows.',
   'Four registered loaders name containers that were not shipped: level2.omt (LEV2 / Level2.gam and '
   'Template.gam), level2b.omt (LV2B, no .gam ships), level3B.omt (LV3B / Level3b.gam), level4c.omt '
   '(LV4C / Level4C.gam). Level3b.gam and Level4C.gam therefore ship with an absent base container.',
   'CLevel01BGame (LV1B) pushes the name string "CLEVEL01AGAME" at 0x487567 -- a copy-paste bug in the game, '
   'not a mis-read; its dtor string at 0x487593 is "CLevel01BGame()".',
   'CLevel01EGame (LV1E), CLevel03EGame (LV3E) and CLevel03Game (LEV3) all load level3.omt with no sky.',
   'CLevel03AGame pushes omt\\bluesky3.omt unconditionally at 0x489770 -- there is no selector call anywhere '
   'in InitGame 0x4896c0.',
   'For the four three-way levels, levelSkies records the daytime default (the branch taken when the selector '
   'returns 0, e.g. 0x48b237 -> push 0x53bb8c omt\\bluesky3.omt); timeOfDayAlternatives lists all three.']}}

json.dump(out, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'skies.json'), 'w'), indent=1)
for k, v in levelSkies.items():
    print(f'{k:12} {v}')
print('missing:', out['evidence']['missingSkyContainers'])
