"""Update only the released plugin using GitHub's content SHA as a write guard."""
import base64
import json
import os
import time
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path
from zipfile import ZipFile

NAME = "WeTypeImeCompat"
SOURCE = f"ssssdj/{NAME}"
INDEX = "ssssdj/DalamudPluginRepo"


def api(path, body=None):
    req = urllib.request.Request("https://api.github.com/repos/" + path, headers={
        "Authorization": "Bearer " + os.environ["PLUGIN_REPO_TOKEN"],
        "Content-Type": "application/json",
    }, data=json.dumps(body).encode() if body else None, method="PUT" if body else "GET")
    with urllib.request.urlopen(req, timeout=30) as response:
        return json.load(response)


def merge(entries, entry):
    if not isinstance(entries, list):
        raise ValueError("Invalid index")
    matches = [i for i, e in enumerate(entries) if e["InternalName"].casefold() == NAME.casefold()]
    if len(matches) > 1:
        raise ValueError("Duplicate plugin")
    if matches:
        i = matches[0]
        if tuple(map(int, entries[i]["AssemblyVersion"].split("."))) > tuple(map(int, entry["AssemblyVersion"].split("."))):
            raise ValueError("Refusing downgrade")
        entries[i].update(entry)
    else:
        entries.append(entry)
    return entries


def sync(entry):
    path = INDEX + "/contents/repo.json"
    for attempt in range(5):
        current = api(path + "?ref=main")
        data = json.loads(base64.b64decode(current["content"]))
        updated = merge(data, entry)
        content = json.dumps(updated, ensure_ascii=False, indent=2, allow_nan=False) + "\n"
        try:
            api(path, {"branch": "main", "sha": current["sha"],
                       "message": f"Update {NAME} v{entry['AssemblyVersion']}",
                       "content": base64.b64encode(content.encode()).decode()})
            break
        except urllib.error.HTTPError as exc:
            if exc.code not in (409, 422) or attempt == 4:
                raise
            time.sleep(2 ** attempt)
    latest = json.loads(base64.b64decode(api(path + "?ref=main")["content"]))
    if not any(entry.items() <= row.items() for row in latest):
        raise RuntimeError("Index readback failed")


if __name__ == "__main__":
    version = os.environ["VERSION"]
    tag = "v" + version
    filename = f"{NAME}-{tag}.zip"
    release = json.loads(Path("artifacts/release.json").read_text(encoding="utf-8-sig"))
    url = f"https://github.com/{SOURCE}/releases/download/{tag}/{filename}"
    if (release["tag_name"] != tag or release["draft"] or release["prerelease"] or
            not any(a["browser_download_url"] == url and a["state"] == "uploaded"
                    for a in release["assets"])):
        raise ValueError("Release not published")
    with ZipFile(Path("artifacts") / filename) as package:
        manifest = json.loads(package.read(NAME + ".json"))
    entry = {key: manifest[key] for key in (
        "Author Name InternalName AssemblyVersion DalamudApiLevel ApplicableVersion "
        "Punchline Description RepoUrl IconUrl").split()}
    entry.update(DownloadLinkInstall=url, DownloadLinkUpdate=url,
                 LastUpdate=int(datetime.fromisoformat(release["published_at"].replace("Z", "+00:00")).timestamp()))
    sync(entry)
