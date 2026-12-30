"""Exercise the complete Combat.Update and Bot.Update movement priority with the real path/cover modules."""
from pathlib import Path
import os
import runpy
import subprocess
import sys
import tempfile

root = Path(os.environ.get("TONGA_BOTS_TEST_PLUGIN", ""))
modules = (*runpy.run_path(str(Path(__file__).parent / 'run_behavior.py'))['MODULES'],
           'Server/Combat/Combat', 'Server/Combat/Cover', 'Server/FirestormResources', 'Server/FirestormRound', 'Server/Bot', 'Server/BotSpawner',
           'Server/ServerRules', 'Server/Loadout', 'Server/Combat/Melee', 'Server/FirestormField',
           'Server/Combat/Grenades', 'Server/Movement/Steering')
with tempfile.TemporaryDirectory() as temporary:
    suite = Path(temporary) / 'combat.luau'
    with suite.open('w', encoding='utf-8') as out:
        out.write('local sources = {}\n')
        for module in modules:
            name = Path(module).name
            if name == 'init':
                name = 'Objectives'
            source = (root / (module + '.lua')).read_text(encoding='utf-8-sig')
            out.write(f'sources["{name}"] = [====[{source}]====]\n')
        host = (Path(__file__).parent / 'behavior.luau').read_text(encoding='utf-8').split('local loadModule')[0]
        out.write(host)
        out.write((Path(__file__).parent / 'combat.luau').read_text(encoding='utf-8'))
        out.write("\n" + (Path(__file__).parent / 'field.luau').read_text(encoding='utf-8'))
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else 'luau', str(suite)]))
