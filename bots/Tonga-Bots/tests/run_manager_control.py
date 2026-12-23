"""Exercise BotManager queue limits and team-specific maintained targets."""
from pathlib import Path
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as temporary:
    suite = Path(temporary) / "manager_control.luau"
    config = (root / "Shared/Config.lua").read_text(encoding="utf-8-sig")
    manager = (root / "Server/BotManager.lua").read_text(encoding="utf-8-sig")
    suite.write_text(
        "local sources = {}\n"
        + 'sources["Config"] = [====[' + config + ']====]\n'
        + 'sources["BotManager"] = [====[' + manager + ']====]\n'
        + (root / "tests/manager_control.luau").read_text(encoding="utf-8"),
        encoding="utf-8",
    )
    sys.exit(subprocess.call([sys.argv[1] if len(sys.argv) > 1 else "luau", str(suite)]))
