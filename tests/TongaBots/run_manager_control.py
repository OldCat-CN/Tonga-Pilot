"""Compare original automatic refill rules and test minimal manual Bot adapters."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile

root = Path(os.environ.get("TONGA_BOTS_TEST_PLUGIN", str(Path(__file__).resolve().parents[2] / "bots/Tonga-Bots")))
with tempfile.TemporaryDirectory() as temporary:
    suite = Path(temporary) / "manager_control.luau"
    config = (root / "Shared/Config.lua").read_text(encoding="utf-8-sig")
    manager = (root / "Server/BotManager.lua").read_text(encoding="utf-8-sig")
    suite.write_text(
        "local sources = {}\n"
        + 'sources["Config"] = [====[' + config + ']====]\n'
        + 'sources["BotManager"] = [====[' + manager + ']====]\n'
        + 'sources["UpstreamManager"] = [====[' + (root.parent / "Tonga-Bots-base/Server/BotManager.lua").read_text(encoding="utf-8-sig") + ']====]\n'
        + (Path(__file__).parent / "manager_control.luau").read_text(encoding="utf-8"),
        encoding="utf-8",
    )
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else "luau", str(suite)]))
