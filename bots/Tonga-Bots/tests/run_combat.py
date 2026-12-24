"""Exercise the complete Combat.Update and Bot.Update movement priority with the real path/cover modules."""
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[1]
modules = (*runpy.run_path(str(root / 'tests/run_behavior.py'))['MODULES'],
           'Server/Combat/Combat', 'Server/Combat/Cover', 'Server/Combat/Pressure', 'Server/Bot', 'Server/BotSpawner')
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
        host = (root / 'tests/behavior.luau').read_text(encoding='utf-8').split('local loadModule = boot()')[0]
        out.write(host)
        out.write((root / 'tests/combat.luau').read_text(encoding='utf-8'))
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else 'luau', str(suite)]))
