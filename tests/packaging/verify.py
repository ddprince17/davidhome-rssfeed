"""Guard the dependency boundary in the restored projects and the packages sent to NuGet."""
import json
import sys
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[2]
RSS = "DavidHome.RssFeed"
LOGGER = "DavidHome.Optimizely.JobLogger."
PORTABLE = {LOGGER + "Contracts", LOGGER + "Models"}
ADAPTERS = {RSS + ".Optimizely.CMS12": "CMS12", RSS + ".Optimizely.CMS13": "CMS13"}


def check_dependencies(project, tfm, dependencies):
    loggers = {name for name in dependencies if name.startswith(LOGGER)}
    if project in ADAPTERS:
        adapters = {name for name in loggers if name.startswith(LOGGER + "CMS")}
        if adapters != {LOGGER + ADAPTERS[project]}:
            raise ValueError(f"{project} ({tfm}) has the wrong JobLogger adapter: {adapters}")
        return

    native = {name for name in dependencies if name.lower().startswith(("episerver.", "optimizely.cms"))}
    forbidden = native | (loggers - PORTABLE)
    if forbidden:
        raise ValueError(f"{project} ({tfm}) introduces CMS or JobLogger runtime dependencies: {forbidden}")
    if project == RSS and LOGGER + "Contracts" not in dependencies:
        raise ValueError(f"{project} ({tfm}) is missing the portable JobLogger contracts")


def verify(output):
    for path in sorted((ROOT / "src").glob("*/*.csproj")):
        project = path.stem
        targets = json.loads((path.parent / "obj/project.assets.json").read_text())["targets"]
        for tfm, libraries in targets.items():
            check_dependencies(project, tfm, {key.split("/")[0] for key in libraries})

        version = json.loads((path.parent / "obj/gitversion.json").read_text())["SemVer"]
        with ZipFile(output / f"{project}.{version}.nupkg") as package:
            spec = ElementTree.fromstring(package.read(project + ".nuspec"))
        groups = spec.findall("./{*}metadata/{*}dependencies/{*}group")
        if {group.attrib["targetFramework"] for group in groups} != set(targets):
            raise ValueError(f"{project} package frameworks differ from the restored project")
        for group in groups:
            check_dependencies(project, group.attrib["targetFramework"], {item.attrib["id"] for item in group})
        print(f"Verified dependencies for {project} {version}")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
