#!/usr/bin/env python3
"""
Computes the next LeLo release tag and .NET/Inno Setup versions automatically from git tags.
No manual JSON files or version bumping required.

Rules:
- If GITHUB_REF is refs/tags/v*, use that exact tag verbatim (e.g., v2, v3, v1.2.3).
- Otherwise inspect existing v* git tags sorted numerically:
  - No existing tags -> v0.1 (0.1.0 / 0.1.0.0)
  - Existing v0.1 -> v0.2
  - Existing v0.9 -> v0.10
  - Existing v2 -> v3
  - Existing v1.2.3 -> v1.2.4
"""

import os
import re
import subprocess
import sys
from typing import Optional, Tuple, List

TAG_RE = re.compile(r"^[vV](\d+(?:\.\d+){0,2})$")


def parse_tag(tag: str) -> Optional[Tuple[int, ...]]:
    m = TAG_RE.match(tag.strip())
    if not m:
        return None
    return tuple(int(p) for p in m.group(1).split("."))


def padded_sort_key(parts: Tuple[int, ...]) -> Tuple[int, int, int]:
    return (
        parts[0],
        parts[1] if len(parts) > 1 else 0,
        parts[2] if len(parts) > 2 else 0,
    )


def format_numeric(parts: Tuple[int, ...]) -> Tuple[str, str]:
    maj = parts[0]
    min_ = parts[1] if len(parts) > 1 else 0
    pat = parts[2] if len(parts) > 2 else 0
    return f"{maj}.{min_}.{pat}", f"{maj}.{min_}.{pat}.0"


def compute_next_from_tags(tags: List[str], explicit_ref: str = "") -> Tuple[str, str, str]:
    if explicit_ref.startswith("refs/tags/"):
        raw_tag = explicit_ref[len("refs/tags/"):].strip()
        parsed = parse_tag(raw_tag)
        if parsed:
            display = "v" + ".".join(str(p) for p in parsed)
            semver, assembly = format_numeric(parsed)
            return display, semver, assembly
        # Non-standard manual tag fallback
        return raw_tag, "1.0.0", "1.0.0.0"

    parsed_tags = [p for t in tags if (p := parse_tag(t)) is not None]
    if not parsed_tags:
        return "v0.1", "0.1.0", "0.1.0.0"

    latest = max(parsed_tags, key=padded_sort_key)
    bumped = list(latest)
    bumped[-1] += 1
    bumped_tuple = tuple(bumped)

    display = "v" + ".".join(str(p) for p in bumped_tuple)
    semver, assembly = format_numeric(bumped_tuple)
    return display, semver, assembly


def read_git_tags() -> List[str]:
    result = subprocess.run(
        ["git", "tag", "--list", "v*", "V*"],
        capture_output=True,
        text=True,
        check=False,
    )
    if result.returncode != 0:
        return []
    return [line.strip() for line in result.stdout.splitlines() if line.strip()]


def main() -> int:
    explicit_ref = os.environ.get("GITHUB_REF", "")
    tags = read_git_tags()
    display_tag, semver, assembly = compute_next_from_tags(tags, explicit_ref)

    github_output = os.environ.get("GITHUB_OUTPUT")
    if github_output:
        with open(github_output, "a", encoding="utf-8") as f:
            f.write(f"display_tag={display_tag}\n")
            f.write(f"semver={semver}\n")
            f.write(f"assembly_version={assembly}\n")
            f.write(f"release_title=LeLo {display_tag}\n")

    print(f"DISPLAY_TAG={display_tag}")
    print(f"SEMVER={semver}")
    print(f"ASSEMBLY_VERSION={assembly}")
    print(f"RELEASE_TITLE=LeLo {display_tag}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
