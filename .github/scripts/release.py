"""Build and release every plugin whose build.yaml version is not yet in manifest.json.

Usage: python3 .github/scripts/release.py [--dry-run]

Run from the repository root. In CI it needs GH_TOKEN (for `gh release create`),
GITHUB_REPOSITORY and GITHUB_SHA. With --dry-run it only lists the plugins that
would be released. Released tags are written to the file named by GITHUB_OUTPUT
(as `tags=`), for the manifest commit message.
"""

import hashlib
import json
import os
import re
import subprocess
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PLUGINS_DIR = ROOT / "plugins"
MANIFEST = ROOT / "manifest.json"


def read_build_yaml(path):
    """Read the scalar fields and the artifacts list from a plugin's build.yaml."""
    text = path.read_text()
    fields = {}
    for key in ("guid", "version", "framework", "targetAbi"):
        match = re.search(rf'^{key}:\s*"?([^"\n]+?)"?\s*$', text, re.MULTILINE)
        if not match:
            sys.exit(f"{path}: missing '{key}'")
        fields[key] = match.group(1)

    artifacts = []
    in_artifacts = False
    for line in text.splitlines():
        if line.startswith("artifacts:"):
            in_artifacts = True
        elif in_artifacts and line.lstrip().startswith("- "):
            artifacts.append(line.lstrip()[2:].strip().strip('"'))
        elif in_artifacts and line.strip():
            break
    if not artifacts:
        sys.exit(f"{path}: no artifacts listed")
    fields["artifacts"] = artifacts
    return fields


def release(plugin_dir, build, entry):
    """Build, zip and publish one plugin, then add the version to its manifest entry."""
    slug = plugin_dir.name
    version = build["version"]
    tag = f"{slug}-v{version}"
    zip_name = f"{slug}_{version}.zip"

    subprocess.run(
        ["dotnet", "build", "-c", "Release", f"-p:Version={version}"],
        cwd=plugin_dir,
        check=True,
    )

    out_dir = plugin_dir / "bin" / "Release" / build["framework"]
    artifacts_dir = ROOT / "artifacts"
    artifacts_dir.mkdir(exist_ok=True)
    zip_path = artifacts_dir / zip_name
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
        for name in build["artifacts"]:
            zf.write(out_dir / name, arcname=name)
    checksum = hashlib.md5(zip_path.read_bytes()).hexdigest()

    exists = subprocess.run(
        ["gh", "release", "view", tag], capture_output=True
    ).returncode == 0
    if exists:
        # An earlier run released this but failed before the manifest was committed.
        subprocess.run(["gh", "release", "upload", tag, str(zip_path), "--clobber"], check=True)
    else:
        subprocess.run(
            [
                "gh", "release", "create", tag, str(zip_path),
                "--target", os.environ["GITHUB_SHA"],
                "--title", tag,
                "--latest=false",
                "--notes", f"{entry['name']} {version}",
            ],
            check=True,
        )

    repo = os.environ["GITHUB_REPOSITORY"]
    entry["versions"].insert(0, {
        "version": version,
        "changelog": "",
        "targetAbi": build["targetAbi"],
        "sourceUrl": f"https://github.com/{repo}/releases/download/{tag}/{zip_name}",
        "checksum": checksum,
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    })
    return tag


def main():
    dry_run = "--dry-run" in sys.argv[1:]
    manifest = json.loads(MANIFEST.read_text())
    entries = {e["guid"]: e for e in manifest}

    pending = []
    for build_yaml in sorted(PLUGINS_DIR.glob("*/build.yaml")):
        build = read_build_yaml(build_yaml)
        entry = entries.get(build["guid"])
        if entry is None:
            sys.exit(
                f"{build_yaml}: no manifest.json entry with guid {build['guid']}; "
                "add one with \"versions\": [] (see README)"
            )
        if any(v["version"] == build["version"] for v in entry["versions"]):
            continue
        pending.append((build_yaml.parent, build, entry))

    if not pending:
        print("Nothing to release.")
        return

    for plugin_dir, build, _ in pending:
        print(f"Will release {plugin_dir.name} {build['version']}")
    if dry_run:
        return

    tags = []
    for plugin_dir, build, entry in pending:
        tags.append(release(plugin_dir, build, entry))
        # Write after each release, so a later failure keeps the earlier entries.
        MANIFEST.write_text(json.dumps(manifest, indent=4) + "\n")

    output = os.environ.get("GITHUB_OUTPUT")
    if output:
        with open(output, "a") as f:
            f.write(f"tags={' '.join(tags)}\n")


if __name__ == "__main__":
    main()
