"""Evaluate native restriction UI graphs from separately supplied offline EBX assets.

Assets remain outside the repository. This interpreter checks data connections
and boolean decisions. It does not render the game UI or emulate replication.
"""
import argparse
import hashlib
import re
import unittest
from pathlib import Path

from offline_ebx import Reader, field_hash

ASSETS = None
HASHES = {
    'lock': '4ceec6fa0c3455b8fdf60dd1dd86c530b77e036b',
    'publisher': 'ff94ec1fdd0045e9f35863efee3048aac8cde4ce',
    'database': '7cadc4a047f6efe0e3412e2eb428028af500a85a',
    'bottom': '74473c90abae96bd0f5e6694fe055c2c7ad70f17',
    'deploy': '6f0e6f2ac942790929c7bf203e12cf6b3fae741b',
    'replacement': '84d24ca67ea910a9272a2bc06ab173aef29593e4',
}
DECOMPRESSED_SHA256 = {
    'lock': '182555C48248B836D7C7CB7BE85DB91C7495B7ED45FF31147EBFC14E148C91F1',
    'publisher': '7A1608C4F8D5B82E2B0FF54B5AC87EC3D30D9E433ACB8E43743B024BDF434491',
    'database': 'CF4EAA22A48B33A0B78E92DF4C6F055AB3C5E97ECA80DA824DBEEC191F841B0C',
    'bottom': '395D7BD39F66651220BD05733FD827F3C71FACACAC6799364A0B813ACAF1E7AC',
    'deploy': 'E8CE5878B4CB90054280AACA3255973ABBD3184B8CC99CB79C326B2BA4AC64B5',
    'replacement': 'E7D36C41DD34259DCB41332E986749534F331C6D8EB0E5A123C05C9DE0CADDFC',
}
LOCK_GUID = '4462e544-ccdb-11ea-b5cf-9e59138f74a1'


class Graph:
    def __init__(self, nodes, settings, gate, soldier='Medic', primary='SMG',
                 secondary='Gadgets', gadget_one='Gadgets', gadget_two='Gadgets',
                 melee='Melee', grenade='Hand Grenades', land=False, air=False):
        self.nodes = {node['_id']: node for node in nodes}
        self.links = {(link['Target']['ref'], link['TargetFieldId'] & 0xFFFFFFFF):
                      (link['Source']['ref'], link['SourceFieldId'] & 0xFFFFFFFF)
                      for link in nodes[0]['PropertyConnections']}
        self.settings, self.gate = settings, gate
        self.inputs = {(27, 0x3BC65FB4): air, (27, 0xAAF41529): land,
                       (27, 0xF79143D4): False}
        self.metadata = {73: soldier, 70: primary, 72: secondary,
                         74: gadget_one, 77: gadget_two, 75: melee, 71: grenade}

    def input(self, node, field, default=False):
        source = self.links.get((node, field_hash(field) if isinstance(field, str) else field & 0xFFFFFFFF))
        return self.value(*source) if source else default

    def value(self, node_id, field):
        field &= 0xFFFFFFFF
        if (node_id, field) in self.inputs:
            return self.inputs[node_id, field]
        node = self.nodes[node_id]
        kind = node['_type']
        if kind == 'MathEntityData':
            registers = {}
            for instruction in node['Assembly']['Instructions']:
                code = instruction['Code'].removeprefix('MathOpCode_')
                out, a, b = (instruction[k] for k in ('Result', 'Param1', 'Param2'))
                if code == 'InputB':
                    registers[out] = bool(self.input(node_id, a))
                elif code == 'NotB':
                    registers[out] = not registers[a]
                elif code == 'AndB':
                    registers[out] = registers[a] and registers[b]
                elif code == 'OrB':
                    registers[out] = registers[a] or registers[b]
                elif code == 'Return':
                    return registers[out]
                else:
                    raise ValueError(code)
        if kind == 'SchematicChannelEntityData':
            return self.gate if field == 0x116CF9F9 else self.settings[field]
        if kind == 'PropertyDefaultValueEntityData':
            return self.input(node_id, 'InValue', self.input(node_id, 'DefaultValue'))
        if kind == 'NotEntityData':
            return not self.input(node_id, 'In')
        if kind in ('AndEntityData', 'OrEntityData'):
            values = [self.input(node_id, f'In{i + 1}') for i in range(node['InputCount'])]
            return all(values) if kind.startswith('And') else any(values)
        if kind == 'BFMultiCompareStringEntityData':
            index = next(i for i in range(node['CompareCount']) if field_hash(f'Out{i}') == field)
            return self.input(node_id, 'Input') == self.input(node_id, f'Compare{index}', None)
        if kind == 'CompareStringEntityData':
            return self.input(node_id, 'A', node['A']) == self.input(node_id, 'B', node['B'])
        if kind in ('ConditionalStringEntityData', 'ConditionalPropertyEntityData'):
            key = 'ValueIfTrue' if self.input(node_id, 'Condition', node['Condition']) else 'ValueIfFalse'
            return self.input(node_id, key, node.get(key))
        if kind == 'StringEntityData':
            return node['DefaultString']
        if kind == 'BoolEntityData':
            return node['DefaultValue']
        if kind == 'UIGetMetaDataEntityData':
            return self.metadata[node_id] if field == field_hash('TelemetryId') else True
        if kind == 'InterfaceDescriptorData':
            return self.input(node_id, field)
        raise ValueError((kind, node_id, field))

    def output(self, field):
        return self.value(27, field)


class AssetTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.readers = {}
        for name, sha in HASHES.items():
            raw = (ASSETS / (sha + '.ebx')).read_bytes()
            if hashlib.sha256(raw).hexdigest().upper() != DECOMPRESSED_SHA256[name]:
                raise ValueError(f'Unexpected {name} asset hash')
            cls.readers[name] = Reader(raw)
        cls.nodes = cls.readers['lock'].instances
        database = {node['_guid']: node for node in cls.readers['database'].instances if node['_guid']}
        publisher = cls.readers['publisher'].instances
        by_id = {node['_id']: node for node in publisher}
        cls.channels = {}
        for link in publisher[0]['PropertyConnections']:
            node = by_id[link['Source']['ref']]
            if node['_type'] == 'GameSettingEntityData':
                name = database[node['GameSetting']['external'][1]]['SettingName']
                cls.channels[name] = link['TargetFieldId'] & 0xFFFFFFFF

    def graph(self, disabled=(), gate=True, **context):
        settings = {channel: True for channel in self.channels.values()}
        settings.update({self.channels[name]: False for name in disabled})
        return Graph(self.nodes, settings, gate, **context)

    def test_original_publisher_connects_game_info_gate(self):
        nodes = self.readers['publisher'].instances
        self.assertTrue(any(nodes[link['Source']['ref'] - 1]['_type'] == 'ClientGameInfoEntityData'
                            and link['SourceFieldId'] & 0xFFFFFFFF == 0x27952D4A
                            and link['TargetFieldId'] & 0xFFFFFFFF == 0x116CF9F9
                            for link in nodes[0]['PropertyConnections']))

    def test_all_49_frontend_and_runtime_fields_match_native_database_types(self):
        root = Path(__file__).resolve().parents[2]
        native = {node.get('SettingName'): node for node in self.readers['database'].instances
                  if node['_type'] == 'GameSettingNode'}
        source = (root / 'tools/TongaLanPatch/host_rules.c').read_text(encoding='utf-8')
        fields = re.findall(r'FIELD\("([^"]+)", "[^"]+", (FLAG|FACTOR|PERCENT)\)', source)
        frontend = (root / 'src/TongaPilot.Core/ServerSettingsCatalog.cs').read_text(encoding='utf-8')
        names = re.findall(r'new\("GameSettings\.([^"]+)"', frontend)
        self.assertEqual(len(names), 49)
        self.assertEqual(len(fields), 49)
        self.assertEqual(set(names), {name for name, _ in fields})
        for name, kind in fields:
            with self.subTest(name=name):
                self.assertEqual(native[name]['SettingType'],
                                 'GameSettingType_Bool' if kind == 'FLAG' else 'GameSettingType_Float')

    def test_deploy_and_replacement_assets_reference_original_lock_logic(self):
        for name in ('bottom', 'deploy', 'replacement'):
            with self.subTest(asset=name):
                self.assertIn(LOCK_GUID, [guid for guid, _ in self.readers[name].external])

    def test_native_localized_disabled_messages_are_present(self):
        raw = (ASSETS / (HASHES['bottom'] + '.ebx')).read_bytes()
        for message in ('ID_CUSTOMGAMES_EQUIPPED_ITEM_DISABLED', 'ID_CUSTOMGAMES_CLASS_IS_DISABLED',
                        'ID_CUSTOMGAMES_LAND_VEHICLES_DISABLED', 'ID_CUSTOMGAMES_AIR_VEHICLES_DISABLED'):
            self.assertIn(message.encode(), raw)
        raw = (ASSETS / (HASHES['replacement'] + '.ebx')).read_bytes()
        self.assertIn(b'ID_CUSTOMGAMES_DISABLED_BY_ADMIN', raw)

    def test_melee_gate_controls_slot_and_deployment_together(self):
        for gate in (False, True):
            graph = self.graph(['Generic_EnableMeleeWeapons'], gate=gate)
            self.assertEqual(graph.output(0x082C6968), gate)
            self.assertEqual(graph.output(0x91D67BC1), gate)
        self.assertFalse(self.graph().output(0x91D67BC1))

    def test_all_four_infantry_class_switches_reach_deployment(self):
        for soldier, setting in (('Assault', 'Assault'), ('Medic', 'Medic'),
                                  ('Support', 'Support'), ('Scout', 'Scout')):
            for selected in ('Assault', 'Medic', 'Support', 'Scout'):
                with self.subTest(disabled=soldier, selected=selected):
                    graph = self.graph([f'Generic_Enable{setting}Kit'], soldier=selected)
                    self.assertEqual(graph.output(0x91D67BC1), soldier == selected)

    def test_primary_weapon_categories_reach_slot_and_deployment(self):
        categories = {'Assault Rifle': 'AssaultRifles', 'Semi-Auto Rifle': 'SemiAutoRifles',
                      'SMG': 'SubmachineGuns', 'Bolt Action Rifle': 'SingleActionRifles',
                      'LMG': 'LightMachineGuns', 'Shotgun': 'Shotguns', 'MMG': 'MediumMachineGuns',
                      'Bolt Action Carbine': 'BoltActionCarbines', 'Self Loading Rifle': 'SelfLoadingRifles',
                      'Anti Materiel Rifle': 'AntiMaterielRifles', 'Pistol Carbine': 'PistolCarbines'}
        for category, suffix in categories.items():
            with self.subTest(category=category):
                graph = self.graph([f'Generic_Enable{suffix}'], primary=category)
                self.assertTrue(graph.output(0xCECCA302))
                self.assertTrue(graph.output(0x91D67BC1))

    def test_gadgets_grenades_and_empty_slots_follow_native_graph(self):
        for setting, context, output in (
                ('Gadgets_EnableGadgets', {'gadget_one': 'Gadgets'}, 0x251A46A9),
                ('Gadgets_EnableExplosives', {'gadget_two': 'Explosives'}, 0x1CE9D2EA),
                ('Generic_EnableAntiVehicleLaunchers', {'gadget_two': 'Anti Vehicle Launcher'}, 0x1CE9D2EA),
                ('Generic_EnableAmmoSupplyGadgets', {'gadget_one': 'Ammo Supply'}, 0x251A46A9),
                ('Generic_EnableHealingSupplyGadget', {'gadget_one': 'Healing Supplies'}, 0x251A46A9),
                ('Generic_EnableHandguns', {'secondary': 'Handgun'}, 0xB28F16F3),
                ('Generic_EnableHandGranades', {}, 0x28A7D5F2)):
            with self.subTest(setting=setting):
                graph = self.graph([setting], **context)
                self.assertTrue(graph.output(output))
                self.assertTrue(graph.output(0x91D67BC1))
        graph = self.graph(['Generic_EnableMeleeWeapons'], melee='No Class')
        self.assertFalse(graph.output(0x082C6968))

    def test_vehicle_context_uses_own_rules_and_ignores_infantry_bans(self):
        for disabled in (['Generic_EnableMeleeWeapons'], ['Generic_EnableMedicKit'],
                         ['Gadgets_EnableGadgets']):
            for context in ({'land': True}, {'air': True}):
                self.assertFalse(self.graph(disabled, **context).output(0x91D67BC1))
        for setting, land, air in (('Vehicle_AllowCombatAir', False, True),
                                    ('Vehicle_AllowCombatLand', True, False)):
            graph = self.graph([setting], land=land, air=air)
            self.assertTrue(graph.output(0x91D67BC1))
            self.assertFalse(self.graph([setting], land=air, air=land).output(0x91D67BC1))
            self.assertFalse(self.graph([setting], gate=False, land=land, air=air).output(0x91D67BC1))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets', type=Path, required=True)
    args, remaining = parser.parse_known_args()
    ASSETS = args.assets
    unittest.main(argv=[__file__, *remaining], verbosity=2)
