"""Verify bundled bot assets and record reproducible delivery hashes."""
from pathlib import Path
import hashlib
import json
import re
import sys
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
project = ET.parse(root / "src" / "TongaPilot.App" / "TongaPilot.App.csproj").getroot()
version = project.findtext("./PropertyGroup/Version")
assert version, "App project version is missing"
common = (root / "scripts/common.ps1").read_text(encoding="utf-8-sig")
expected_runtime = re.search(r"TongaPilotExpectedRuntimeDllSha256 = '([A-F0-9]{64})'", common).group(1)
expected_runtime_size = int(re.search(r"TongaPilotExpectedRuntimeDllSize = (\d+)", common).group(1))
def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()
report = {}
names = sys.argv[1:] or ["Tonga-Pilot", "Tonga-Pilot-selfcontained"]
for name in names:
    output = root / "dist" / name
    assert (output / "TongaPilotLauncher.exe").is_file()
    runtime_dll = output / "runtime" / "Tonga.dll"
    if not runtime_dll.is_file():
        runtime_dll = output / "Tonga.dll"
    assert runtime_dll.is_file(), "Tonga.dll is missing from the release directory"
    assert sha(runtime_dll) == expected_runtime
    assert runtime_dll.stat().st_size == expected_runtime_size
    count = 0
    for folder in ("Server", "Shared", "Client"):
        source = root / "bots" / "Tonga-Bots" / folder
        for path in source.rglob("*"):
            if path.is_file():
                target = output / "bots" / "Tonga-Bots" / path.relative_to(source.parent)
                assert target.is_file() and target.read_bytes() == path.read_bytes(), str(target)
                count += 1
    assert (output / "bots" / "SOURCE.md").is_file()
    assert (output / "bots" / "upstream-base.json").is_file()
    assert not (output / "bots" / "Tonga-Bots" / "tests").exists()
    baseline_count = 0
    for folder in ("Server", "Shared", "Client"):
        source = root / "bots" / "Tonga-Bots-base" / folder
        for path in source.rglob("*"):
            if path.is_file():
                target = output / "bots" / "Tonga-Bots-base" / path.relative_to(source.parent)
                assert target.is_file() and target.read_bytes() == path.read_bytes(), str(target)
                baseline_count += 1
    assert baseline_count > 0
    report[name] = {"version": version, "pluginFiles": count, "launcherBytes": (output / "TongaPilotLauncher.exe").stat().st_size,
                    "baselineFiles": baseline_count, "launcherSha256": sha(output / "TongaPilotLauncher.exe"),
                    "runtimeSha256": sha(runtime_dll)}
manifest = root / "dist" / "delivery-verification.json"
manifest.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(json.dumps(report, ensure_ascii=False, indent=2))
print("PASS delivery packages contain matching integrated and upstream baseline sources and the approved runtime")
