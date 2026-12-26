"""Exercise launcher restart reset against actual integrated modules, without a game."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile

root = Path(os.environ.get("TONGA_BOTS_TEST_PLUGIN", str(Path(__file__).resolve().parents[2] / "bots/Tonga-Bots")))
with tempfile.TemporaryDirectory() as temporary:
    suite = Path(temporary) / "session.luau"
    source = "local sources = {}\n"
    for module in ("Shared/Config", "Server/Behavior", "Server/Commands", "Server/LauncherBridge"):
        text = (root / (module + ".lua")).read_text(encoding="utf-8-sig")
        source += 'sources["' + Path(module).name + '"] = [====[' + text + ']====]\n'
    source += (Path(__file__).parent / "session.luau").read_text(encoding="utf-8")
    suite.write_text(source, encoding="utf-8")
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else "luau", str(suite)]))
