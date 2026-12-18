# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Moholo Inc.
"""Generate a standalone UPM starter from the tested Orbit Dots package."""
import argparse
import json
from pathlib import Path
import re
import uuid


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("package_id", help="com.example.splats")
    cli.add_argument("extension", help="unique extension without a dot")
    cli.add_argument("output", type=Path, help="parent folder for the new package")
    args = cli.parse_args()
    name, ext = args.package_id, args.extension
    if not re.fullmatch(r"[a-z][a-z0-9-]*(?:\.[a-z][a-z0-9-]*){2,}", name) or len(name) > 100:
        cli.error("Choose a lowercase reverse-domain ID up to 100 characters.")
    if not re.fullmatch(r"[a-z][a-z0-9]{1,23}", ext):
        cli.error("Choose a 2 to 24 character lowercase extension.")
    if name in ("co.moholo.splats.example", "co.moholo.universalgaussiansplatting") or ext in {
        "orbitdots", "ply", "spz", "sog", "splat", "splatv", "ksplat", "json", "glb",
        "gltf", "usd", "usda", "usdc", "usdz", "cs", "dll", "meta", "prefab", "unity"
    }:
        cli.error("Use a distinct plugin ID and an unclaimed file extension.")
    source = Path(__file__).resolve().parents[1] / "Plugins/co.moholo.splats.example"
    dest = args.output / name
    if dest.exists():
        cli.error(f"Destination already exists: {dest}")
    namespace = "SplatPlugin." + "".join(x.capitalize() for x in re.split(r"[.-]", name))
    label = ext.upper() + " Splats"
    manifest = json.loads((source / "package.json").read_text())
    version = "0.1.0"
    manifest.update(name=name, displayName=label, version=version,
                    description="Animated format plugin starter for Universal Gaussian Splatting.")
    del manifest["author"]
    # Copy only the template assets, never the caller's working directory.
    paths = ["package.json", "README.md", "LICENSE", "Runtime", "Editor",
             "Runtime/DotsPlugin.cs", "Editor/DotsImporter.cs",
             "Runtime/Moholo.ExampleDots.asmdef", "Editor/Moholo.ExampleDots.Editor.asmdef"]
    dest.mkdir(parents=True)
    for path in paths:
        target = dest / path.replace("Moholo.ExampleDots", namespace)
        if path in ("Runtime", "Editor"):
            target.mkdir()
        elif path == "package.json":
            target.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf8")
        else:
            text = (source / path).read_text(encoding="utf8")
            text = text.replace("Moholo.ExampleDots", namespace).replace("co.moholo.splats.example", name)
            text = text.replace("orbitdots", ext).replace("Orbit Dots", label)
            if path.endswith(".cs"):
                text = re.sub(r'public string Version => "[^"]+";', f'public string Version => "{version}";', text)
            # Each starter recognizes its own sample data, even alongside the original plugin.
            text = text.replace("ORBIT ", ext.upper() + " ")
            target.write_text(text, encoding="utf8")
        meta = (source / (path + ".meta")).read_text(encoding="utf8")
        Path(str(target) + ".meta").write_text(re.sub(r"guid: [0-9a-f]{32}", "guid: " + uuid.uuid4().hex, meta), encoding="utf8")
    print(f"Created {dest}. See README.md for a sample file.")


if __name__ == "__main__":
    main()
