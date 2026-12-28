"""Checks a finished package before it is pushed; exit code 1 says do not push.

  py Tools/check_package.py <package.nupkg> [commit]

- every file that its build files name under staticwebassets/ is in it, and in SpawnDev.SpawnJS there is at least one (SpawnJS.Blazor has none). `dotnet pack -o <folder>` has left the Javascript module out with "Successfully created package" and no warning
  (Lore, 2026-12-27, SDK 10.0.405); every app that uses such a package fails when it is published. The package that the build itself writes to bin/Release has it.
- the version in its name is the one inside, and it was built from the commit (default: HEAD).
"""
import re, subprocess, sys, zipfile
from pathlib import Path

path = Path(sys.argv[1])
commit = sys.argv[2] if len(sys.argv) > 2 else subprocess.run(["git", "rev-parse", "HEAD"], capture_output=True, text=True, check=True, cwd=Path(__file__).parent).stdout.strip()
wrong = []
with zipfile.ZipFile(path) as package:
    names = {n.replace("\\", "/") for n in package.namelist()}
    text = lambda n: package.read(n).decode("utf-8-sig", "replace")
    named = {m.replace("\\", "/") for n in package.namelist() if n.endswith((".props", ".targets")) for m in re.findall(r"staticwebassets[\\/][^\"'<>;)*$]*[^\\/\"'<>;)*$]", text(n))}
    wrong += [f"{n} is named in the build files and is not in the package" for n in sorted(named - names) if "." in n.rsplit("/", 1)[-1]]
    nuspec = text(next(n for n in package.namelist() if n.endswith(".nuspec")))
    name, version = (re.search(f"<{tag}>(.*?)</{tag}>", nuspec)[1] for tag in ("id", "version"))
    if name == "SpawnDev.SpawnJS" and not any(n.startswith("staticwebassets/") for n in names): wrong.append("there is no file in staticwebassets/")
    built = (re.search(r"<repository [^>]*commit=\"(\w+)\"", nuspec) or [None, None])[1]
if path.name.lower() != f"{name}.{version}.nupkg".lower(): wrong.append(f"it is {name} {version} inside")
if built != commit: wrong.append(f"it was built from {built}, not from {commit}")
for w in wrong: print("WRONG:", w)
print(f"{path.name}: {'DO NOT PUSH' if wrong else 'all right'}, {len(named)} static files named, commit {built}")
sys.exit(1 if wrong else 0)
