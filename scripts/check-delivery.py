"""Verify bundled bot assets and record reproducible delivery hashes."""
from pathlib import Path
import hashlib
import json
import sys
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
project = ET.parse(root / "src" / "TongaPilot.App" / "TongaPilot.App.csproj").getroot()
version = project.findtext("./PropertyGroup/Version")
assert version, "App project version is missing"
expected_runtime = "F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1"
def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()
report = {}
names = sys.argv[1:] or ["Tonga-Pilot", "Tonga-Pilot-selfcontained"]
for name in names:
    output = root / "dist" / name
    assert (output / "TongaPilotLauncher.exe").is_file()
    assert sha(output / "Tonga.dll") == expected_runtime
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
    assert (output / "Bot行为控制.md").is_file()
    assert (output / "Bot行为滑块指南.md").is_file()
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
                    "runtimeSha256": sha(output / "Tonga.dll")}
manifest = root / "dist" / "delivery-verification.json"
manifest.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(json.dumps(report, ensure_ascii=False, indent=2))
print("PASS both delivery packages contain matching integrated and upstream baseline sources with unchanged runtime")
