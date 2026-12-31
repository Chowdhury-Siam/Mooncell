"""Test release metadata and resumable transfer without contacting GitHub."""
import hashlib
import io
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/"scripts"),str(ROOT/"linux")]
import update_manifest
import app_updates

class Response(io.BytesIO):
    def __init__(self,data,status=200,headers=None):
        super().__init__(data)
        self.status=status
        self.headers=headers or {}

class Reliability(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.payload=b"mooncell installer test data"
        for name in ("Mooncell-Android-arm64-release.apk","Mooncell-0.8.32-Windows-x64-Setup.exe",app_updates.ASSET):
            (self.root/name).write_bytes(self.payload)
        self.data=update_manifest.manifest(self.root,"v0.8.32","Release notes")
        self.release=app_updates.parse(self.data,"0.8.31")
        self.folder=self.root/"downloads"
        self.folder.mkdir()
        self.part=self.folder/f".Mooncell-0.8.32-{self.release['digest']}.part"

    def test_manifest(self):
        self.assertEqual(len(self.data["assets"]),3)
        self.assertEqual(self.release["digest"],hashlib.sha256(self.payload).hexdigest())
        self.assertEqual(self.release["size"],len(self.payload))
        self.assertEqual(self.release["notes"],"Release notes")
        self.assertIsNone(app_updates.parse(self.data,"0.8.32"))
        self.assertIsNone(app_updates.parse(self.data,"0.9.0"))
        (self.root/app_updates.ASSET).unlink()
        with self.assertRaises(ValueError):update_manifest.manifest(self.root,"v0.8.32")

    def test_untrusted_metadata(self):
        for field,value in (("browser_download_url","https://evil.example/f.flatpak"),("digest",""),("size",0)):
            data=update_manifest.manifest(self.root,"v0.8.32")
            data["assets"][2][field]=value
            with self.assertRaises(ValueError):app_updates.parse(data,"0.8.31")
        self.data["prerelease"]=True
        with self.assertRaises(ValueError):app_updates.parse(self.data,"0.8.31")
        self.assertFalse(app_updates.trusted("https://github.com.evil.example/"))
        self.assertFalse(app_updates.trusted("https://github.com:444/"))

    def test_resume_and_reuse(self):
        self.part.write_bytes(self.payload[:8])
        progress=[]
        with patch.object(app_updates,"open_url",return_value=Response(self.payload[8:],206,{"Content-Range":f"bytes 8-{len(self.payload)-1}/{len(self.payload)}"})) as request:
            result=app_updates.download(self.release,self.folder,progress.append)
            request.assert_called_once_with(self.release["url"],8)
        self.assertEqual(result.read_bytes(),self.payload)
        self.assertFalse(self.part.exists())
        self.assertEqual(progress[-1],len(self.payload))
        with patch.object(app_updates,"open_url",side_effect=AssertionError("network unnecessary")):
            self.assertEqual(app_updates.download(self.release,self.folder),result)

    def test_range_ignored(self):
        self.part.write_bytes(self.payload[:8])
        with patch.object(app_updates,"open_url",return_value=Response(self.payload)):
            result=app_updates.download(self.release,self.folder)
        self.assertEqual(result.read_bytes(),self.payload)

    def test_retry_after_partial(self):
        responses=[Response(self.payload[:8]),Response(self.payload[8:],206,{"Content-Range":f"bytes 8-{len(self.payload)-1}/{len(self.payload)}"})]
        with patch.object(app_updates,"open_url",side_effect=responses) as request,patch.object(app_updates.time,"sleep"):
            result=app_updates.download(self.release,self.folder)
            self.assertEqual([c.args[1] for c in request.call_args_list],[0,8])
        self.assertEqual(result.read_bytes(),self.payload)

    def test_bad_hash_rejected(self):
        with patch.object(app_updates,"open_url",return_value=Response(b"x"*len(self.payload))):
            with self.assertRaisesRegex(ValueError,"SHA-256"):app_updates.download(self.release,self.folder)
        self.assertFalse(self.part.exists())
        self.assertEqual(list(self.folder.iterdir()),[])

    def test_metadata_fallback(self):
        import json
        with patch.object(app_updates,"open_url",side_effect=[OSError("older release"),Response(json.dumps(self.data).encode())]) as request,patch.object(app_updates.time,"sleep"):
            self.assertEqual(app_updates.check("0.8.31"),self.release)
            self.assertEqual([c.args[0] for c in request.call_args_list],[app_updates.LATEST,app_updates.API])

if __name__=="__main__":unittest.main()
