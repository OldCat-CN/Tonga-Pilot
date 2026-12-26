"""Exercise the actual launcher bridge module with a fake TONGA host."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile

root = Path(os.environ.get("TONGA_BOTS_TEST_PLUGIN", str(Path(__file__).resolve().parents[2] / "bots/Tonga-Bots")))
with tempfile.TemporaryDirectory() as temporary:
    suite = Path(temporary) / "bridge.luau"
    source = ""
    for module in ("Shared/Config", "Server/Behavior", "Server/Commands", "Server/LauncherBridge"):
        source += 'sources["' + Path(module).name + '"] = [====[' + (root / (module + ".lua")).read_text(encoding="utf-8-sig") + ']====]\n'
    suite.write_text("local sources = {}\n" + source + (Path(__file__).parent / "bridge.luau").read_text(encoding="utf-8"), encoding="utf-8")
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else "luau", str(suite)]))
