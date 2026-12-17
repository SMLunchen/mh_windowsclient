#!/usr/bin/env python3
"""One source for the version number: MeshhessenClient/MeshhessenClient.csproj.

The website (docs/index.html) and the handbook start pages name the version they describe. They
used to be edited by hand and drifted apart: the website still said 1.6.4.7 while the handbook
said 1.7.4.1.

    python tools/sync_version.py            write the csproj version into those files
    python tools/sync_version.py --check    exit 1 and list the files that differ (CI)

Run it after every version bump. The test suite checks the same thing (VersionConsistencyTests),
so a forgotten run fails the build before a release is made.
"""
import io
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CSPROJ = os.path.join(ROOT, "MeshhessenClient", "MeshhessenClient.csproj")
VERSION = r"[0-9]+(?:\.[0-9]+){1,3}"

# file -> patterns; group 1 and 3 stay, group 2 is the version
TARGETS = {
    "docs/index.html": [
        r'("softwareVersion":\s*")(%s)(")' % VERSION,
        r'(<span class="vbadge">v)(%s)(</span>)' % VERSION,
    ],
    "docs/index.md": [r"(\*\*Meshhessen Client v)(%s)(\*\*)" % VERSION],
    "docs/en/index.md": [r"(\*\*Meshhessen Client v)(%s)(\*\*)" % VERSION],
}


def csproj_version():
    text = io.open(CSPROJ, encoding="utf-8").read()
    found = re.search(r"<Version>(%s)</Version>" % VERSION, text)
    if not found:
        sys.exit("no <Version> in " + CSPROJ)
    return found.group(1)


def main():
    check = "--check" in sys.argv[1:]
    version = csproj_version()
    stale = []
    for rel, patterns in TARGETS.items():
        path = os.path.join(ROOT, *rel.split("/"))
        # bytes in, bytes out: line endings and every other character stay as they are
        data = io.open(path, "rb").read()
        text = data.decode("utf-8")
        new = text
        for pattern in patterns:
            if not re.search(pattern, new):
                sys.exit("%s: no version found for pattern %s" % (rel, pattern))
            new = re.sub(pattern, lambda m: m.group(1) + version + m.group(3), new)
        if new != text:
            stale.append(rel)
            if not check:
                io.open(path, "wb").write(new.encode("utf-8"))
    if check and stale:
        print("version %s (csproj) is not in: %s" % (version, ", ".join(stale)))
        print("run: python tools/sync_version.py")
        sys.exit(1)
    print("version %s: %s" % (version, ("updated " + ", ".join(stale)) if stale else "all files agree"))


if __name__ == "__main__":
    main()
