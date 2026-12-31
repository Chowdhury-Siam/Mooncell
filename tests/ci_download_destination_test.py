"""Source contracts; device-level transfer/public storage checks are in native tests."""
import unittest
from pathlib import Path
import xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[1]

class DownloadDestinationContract(unittest.TestCase):
    def test_android_public_regular_private_internal(self):
        folder=ROOT/"android/app/src/main/java/com/mooncell"
        dest=(folder/"DownloadDestination.kt").read_text()
        transfer=(folder/"Downloads.kt").read_text()
        self.assertIn("MediaStore.Downloads.EXTERNAL_CONTENT_URI",dest)
        self.assertIn("Environment.DIRECTORY_DOWNLOADS",dest)
        self.assertIn("MediaStore.Downloads.IS_PENDING,1",dest)
        self.assertIn("MediaStore.Downloads.IS_PENDING,0",dest)
        self.assertIn("if(privateMode)check(file.renameTo(target))",transfer)
        self.assertIn("finalizeRegular(activity,profile,id",transfer)
        manifest=ET.parse(ROOT/"android/app/src/main/AndroidManifest.xml")
        ns="{http://schemas.android.com/apk/res/android}"
        permission=next(p for p in manifest.findall("uses-permission") if p.get(ns+"name")=="android.permission.WRITE_EXTERNAL_STORAGE")
        self.assertEqual(permission.get(ns+"maxSdkVersion"),"28")
    def test_windows_default_folder_and_native_transfer(self):
        folder=ROOT/"windows/NativeBrowser"
        window=(folder/"BrowserWindow.cs").read_text()
        native=window.split("private async Task Download(Tab",1)[1].split("private sealed record DownloadRow",1)[0]
        self.assertNotIn("FileSavePicker",native)
        self.assertIn("DownloadFolder.Publish(staged,name)",native)
        self.assertIn("DownloadFolder.Publish(j.Partial,j.Name)",(folder/"DirectDownloads.cs").read_text())
        self.assertIn("374DE290-123F-4565-9164-39C4925E467B",(folder/"DownloadFolder.cs").read_text())
    def test_rolling_ranges_and_resume_contract(self):
        android=(ROOT/"android/app/src/main/java/com/mooncell/RangeTransfer.kt").read_text()
        windows=(ROOT/"windows/NativeBrowser/DirectDownloads.cs").read_text()
        self.assertIn("pending.removeFirst()",android)
        self.assertIn("schedule();committed(position)",android)
        self.assertIn("pending.Dequeue()",windows)
        self.assertIn("ResumeStream(j,output,token)",windows)
        for source in (android,windows):
            self.assertIn("If-Range",source)
    def test_content_uri_backup(self):
        self.assertIn("download_content_files",(ROOT/"core/src/workspace_backup.rs").read_text())
        self.assertIn("download_content_records",(ROOT/"core/src/lib.rs").read_text())

if __name__=="__main__":unittest.main()
