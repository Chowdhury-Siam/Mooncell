"""Official, integrity-checked Linux release downloads; installation belongs to Flatpak."""
import hashlib
import json
import re
import time
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import Request, build_opener, HTTPRedirectHandler

REPO = "Chowdhury-Siam/Mooncell"
LATEST = f"https://github.com/{REPO}/releases/latest/download/Mooncell-update.json"
API = f"https://api.github.com/repos/{REPO}/releases/latest"
ASSET = "Mooncell-linux-x64.flatpak"
HOSTS = {"github.com","api.github.com","release-assets.githubusercontent.com","objects.githubusercontent.com","github-releases.githubusercontent.com"}
VERSION = re.compile(r"(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})")

def trusted(url):
    u=urlsplit(url)
    return u.scheme=="https" and u.hostname in HOSTS and u.port in (None,443) and u.username is None and u.password is None

class Redirects(HTTPRedirectHandler):
    def redirect_request(self,req,fp,code,msg,headers,newurl):
        if not trusted(newurl):raise ValueError("Untrusted update redirect")
        return super().redirect_request(req,fp,code,msg,headers,newurl)

def open_url(url,offset=0):
    if not trusted(url):raise ValueError("Untrusted update server")
    headers={"User-Agent":"Mooncell-Updater","Accept-Encoding":"identity"}
    if offset:headers["Range"]=f"bytes={offset}-"
    return build_opener(Redirects()).open(Request(url,headers=headers),timeout=30)

def parse(data,installed):
    if data.get("draft") is not False or data.get("prerelease") is not False:raise ValueError("Release is not stable")
    tag=data["tag_name"];version=tag[1:]
    if not tag.startswith("v") or not VERSION.fullmatch(version) or not VERSION.fullmatch(installed):raise ValueError("Invalid version")
    if tuple(map(int,version.split(".")))<=tuple(map(int,installed.split("."))):return None
    matches=[asset for asset in data["assets"] if asset.get("name")==ASSET]
    if len(matches)!=1:raise ValueError("Linux installer is missing")
    asset=matches[0];url=f"https://github.com/{REPO}/releases/download/{tag}/{ASSET}"
    size=asset["size"];digest=asset.get("digest","")
    if asset.get("browser_download_url")!=url or asset.get("state")!="uploaded" or type(size)!=int or not 0<size<=1024**3 or not re.fullmatch(r"sha256:[0-9a-fA-F]{64}",digest):
        raise ValueError("Invalid installer metadata")
    return dict(version=version,size=size,digest=digest[7:].lower(),url=url,notes=str(data.get("body") or "")[:12000])

def check(installed):
    failure=None
    for url in (LATEST,API,API):
        try:
            with open_url(url) as r:
                raw=r.read(2*1024*1024+1)
                if len(raw)>2*1024*1024:raise ValueError("Update metadata too large")
            return parse(json.loads(raw),installed)
        except (OSError,ValueError,KeyError,TypeError) as e:
            failure=e;time.sleep(.5)
    raise RuntimeError(f"Could not check for updates: {failure}")

def verified(path,release):
    if not path.is_file() or path.stat().st_size!=release["size"]:return False
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()==release["digest"]

def download(release,folder,progress=lambda n:None):
    folder.mkdir(parents=True,exist_ok=True)
    size=release["size"];digest=release["digest"]
    dest=folder/f"Mooncell-{release['version']}-linux-x64.flatpak"
    part=folder/f".Mooncell-{release['version']}-{digest}.part"
    if dest.is_symlink() or part.is_symlink():raise OSError("Unsafe update file path")
    if verified(dest,release):progress(size);return dest
    failure=None
    for attempt in range(4):
        offset=part.stat().st_size if part.exists() else 0
        if offset>size:part.unlink();offset=0
        if offset==size:break
        try:
            progress(offset)
            with open_url(release["url"],offset) as r:
                if r.status==206:
                    if r.headers.get("Content-Range")!=f"bytes {offset}-{size-1}/{size}":
                        part.unlink(missing_ok=True);raise OSError("Invalid resume range")
                elif r.status==200:offset=0
                else:raise OSError(f"Unexpected HTTP status {r.status}")
                with part.open("ab" if offset else "wb") as f:
                    total=offset;reported=offset
                    while chunk:=r.read(65536):
                        total+=len(chunk)
                        if total>size:raise OSError("Update too large")
                        f.write(chunk)
                        if total-reported>=262144 or total==size:progress(total);reported=total
                if total!=size:raise OSError("Incomplete download")
            break
        except OSError as e:
            failure=e;time.sleep(2**attempt)
    if not part.exists() or part.stat().st_size!=size:raise OSError("Download incomplete; retry to resume") from failure
    if not verified(part,release):
        part.unlink();raise ValueError("Update SHA-256 validation failed")
    # Do not overwrite unrelated user files. Reuse only a matching verified bundle.
    if dest.exists():
        dest=folder/f"Mooncell-{release['version']}-{digest[:12]}-linux-x64.flatpak"
        if dest.is_symlink() or (dest.exists() and not verified(dest,release)):raise FileExistsError("Update destination already exists")
    part.replace(dest)
    progress(size)
    return dest
