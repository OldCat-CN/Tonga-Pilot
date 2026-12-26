"""Offline checks for a user-provided Lua plugin and launcher translation coverage."""
from pathlib import Path
import json
import os
import re
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
plugin = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else Path(__import__("os").environ.get("TONGA_BOTS_TEST_PLUGIN", ""))
if not plugin.is_dir():
    raise SystemExit("Pass the user-provided Tonga-Bots plugin directory as the second argument or set TONGA_BOTS_TEST_PLUGIN.")
catalog = (root / "src/TongaPilot.Core/BotBehaviorCatalog.cs").read_text(encoding="utf-8-sig")
behavior = (plugin / "Server/Behavior.lua").read_text(encoding="utf-8-sig")
core_keys = re.findall(r'new BotBehaviorDefinition\("([A-Za-z]+)"', catalog)
lua_keys = re.findall(r'key = "([A-Za-z]+)", alias = ', behavior)
assert len(core_keys) == len(lua_keys) == 20 and set(core_keys) == set(lua_keys), "Launcher/plugin behavior keys differ"
test_env = os.environ.copy()
test_env["TONGA_BOTS_TEST_PLUGIN"] = str(plugin)
subprocess.run([sys.executable, str(root / "tests/TongaBots/check_upstream.py"), str(plugin.parent.parent)],
               check=True, env=test_env)
print("PASS all 20 launcher controls match canonical plugin behavior keys")
cli = Path(sys.argv[1]) if len(sys.argv) > 1 else None
if cli is None:
    raise SystemExit("Pass the directory containing luau.exe and luau-compile.exe.")
files = sorted(plugin.rglob("*.lua"))
for path in files:
    result = subprocess.run([str(cli / "luau-compile.exe"), str(path)], capture_output=True, text=True)
    if result.returncode:
        raise SystemExit(result.stdout + result.stderr)
print(f"PASS compiled {len(files)} Lua source files")
for test in ("run_behavior.py", "run_combat.py", "run_bridge.py", "run_session.py", "run_manager_control.py"):
    subprocess.run([sys.executable, str(root / "tests/TongaBots" / test), str(cli / "luau.exe")],
                   check=True, env=test_env)
translations = {}
for path in (root / "src" / "TongaPilot.Core" / "Localization").glob("en-US*.json"):
    translations.update(json.loads(path.read_text(encoding="utf-8-sig")))
for path in (
    root / "src/TongaPilot.App/Pages/Tools/BotBehaviorPage.cs",
    root / "src/TongaPilot.App/RoomPlayerControl.cs",
    root / "src/TongaPilot.App/BotManagementDialogs.cs",
    root / "src/TongaPilot.App/BotPluginStatusCard.cs",
    root / "src/TongaPilot.App/MainForm.Start.cs",
    root / "src/TongaPilot.Core/BotBehaviorCatalog.cs",
):
    for match in re.findall(r'"([^"\n]*[\u4e00-\u9fff][^"\n]*)"', path.read_text(encoding="utf-8-sig")):
        key = json.loads('"' + match + '"')
        assert key in translations, f"Missing English text in {path.name}: {key}"
print("PASS every Bot behavior UI string has an English translation")
