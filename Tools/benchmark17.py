"""Start one macOS RimMods menu profile with the installed Workshop RLO build."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
SUPPORT = Path.home() / "Library/Application Support"
SETTINGS = "Mod_3817423183_RLOMod.xml"


def profile(support, steam_running):
    if not steam_running:
        raise SystemExit("Steam is unavailable. Skipping launch to protect the Workshop texture cache.")
    bench = support / "RimMods/bench"
    if (bench / "current.json").exists() or any((bench / "queue").glob("*.json")):
        raise SystemExit("RimMods is busy. Wait until it is idle before checking Steam and launching.")
    config = support / "RimWorld/Config"
    tree = ET.parse(config / "ModsConfig.xml")
    mods = [node.text for node in tree.findall("activeMods/li")]
    if not tree.findtext("version", "").startswith("1.7.") or "aruclya.rimworldloadingoptimizer" not in mods:
        raise SystemExit("Expected a RimWorld 1.7 list with RLO enabled.")
    installed = support / "Steam/steamapps/workshop/content/294100/3817423183/1.7/Assemblies/RimWorldLoadingOptimizer.dll"
    if not installed.is_file() or installed.read_bytes() != (ROOT / "1.7/Assemblies" / installed.name).read_bytes():
        raise SystemExit("The installed Workshop DLL is missing or differs from the local 1.7 build.")
    settings = ET.parse(config / SETTINGS).getroot()
    options = settings.find("ModSettings")
    if options.find("startupReport") is None:
        ET.SubElement(options, "startupReport")
    options.find("startupReport").text = "True"
    return dict(mode="menu", label="RLO 1.7 warm startup profile", cache="warm", package_ids=mods,
                env={"RLO_PROFILE": "1", "RLO_CONSTRUCTOR_TIMING": "1"},
                settings_files={SETTINGS: ET.tostring(settings, encoding="unicode")})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runner", type=Path, default=ROOT.parent / "RimMods/target/release/rimmods-mcp")
    parser.add_argument("--check", action="store_true", help="check the configuration without starting the game")
    args = parser.parse_args()
    steam = subprocess.run(["/usr/bin/pgrep", "-u", str(os.getuid()), "-x", "steam_osx"],
                           stdout=subprocess.DEVNULL)
    config = profile(SUPPORT, steam.returncode == 0)
    if args.check:
        print(f"Steam running, matching 1.7 DLL, {len(config['package_ids'])} entries")
        return
    messages = [
        dict(id=1, method="initialize", params=dict(protocolVersion="2025-03-26", capabilities={},
                                                   clientInfo=dict(name="rlo", version="1"))),
        dict(method="notifications/initialized"),
        dict(id=2, method="tools/call", params=dict(name="start_benchmark", arguments=config)),
    ]
    data = "".join(json.dumps(dict(jsonrpc="2.0", **msg)) + "\n" for msg in messages)
    result = subprocess.run([args.runner], input=data, text=True, stdout=subprocess.PIPE, check=True)
    for line in result.stdout.splitlines():
        reply = json.loads(line)
        if reply.get("id") == 2:
            if "error" in reply or reply["result"].get("isError"):
                raise SystemExit(str(reply))
            print(reply["result"]["content"][0]["text"])
            return
    raise SystemExit("No RimMods reply. Check the queue before another launch.")


if __name__ == "__main__":
    main()
