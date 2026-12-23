"""Refresh the bundled source from the explicitly specified Tonga-Bots checkout."""
from pathlib import Path
import shutil
import sys

source = Path(sys.argv[1]).resolve()
target = Path(__file__).resolve().parents[1] / "bots" / "Tonga-Bots"
for name in ("Server", "Shared", "Client", "tests"):
    shutil.copytree(source / name, target / name, dirs_exist_ok=True)
for name in ("plugin.json", "README.md"):
    shutil.copy2(source / name, target / name)
print(target)
