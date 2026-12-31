"""Installer source and upgrade invariants; Windows compilation remains in CI."""
from pathlib import Path
import struct
import unittest

ROOT=Path(__file__).resolve().parents[1]
INSTALLER=ROOT/'windows/installer'
SOURCE=(INSTALLER/'NativeBrowser.iss').read_text()
WORKFLOW=(ROOT/'.github/workflows/build.yml').read_text()

class InstallerDesign(unittest.TestCase):
    def test_branded_high_dpi_assets_and_system_theme(self):
        self.assertIn('WizardStyle=modern dynamic',SOURCE)
        for directive,expected in [
            ('WizardImageFile',(492,942)),
            ('WizardImageFileDynamicDark',(492,942)),
            ('WizardSmallImageFile',(256,256)),
            ('WizardSmallImageFileDynamicDark',(256,256)),
        ]:
            path=next(line.split('=',1)[1] for line in SOURCE.splitlines() if line.startswith(directive+'='))
            image=(INSTALLER/path.replace('\\','/')).read_bytes()
            self.assertEqual(image[:8],b'\x89PNG\r\n\x1a\n')
            self.assertEqual(struct.unpack('>II',image[16:24]),expected)
    def test_review_uses_live_setup_options(self):
        self.assertIn('CreateCustomPage(wpSelectTasks',SOURCE)
        self.assertIn('ReviewLocation.Text := WizardDirValue',SOURCE)
        self.assertIn("WizardIsTaskSelected('desktopicon')",SOURCE)
        self.assertIn('WizardForm.PrevAppDir',SOURCE)
        self.assertIn('if HasWebView2() then',SOURCE)
        self.assertIn('CurInstallProgressChanged(CurProgress, MaxProgress: Integer)',SOURCE)
        self.assertIn('Int64(CurProgress) * 100',SOURCE)
        self.assertIn('if WizardSilent then Exit;',SOURCE)
    def test_updates_and_existing_data(self):
        self.assertIn('AppId={{65E4C996-32FF-40D0-BC28-57C93A1B7083}',SOURCE)
        self.assertIn('UsePreviousAppDir=yes',SOURCE)
        self.assertIn('PrivilegesRequired=lowest',SOURCE)
        self.assertIn('skipifnotsilent; Check: IsInAppUpdate',SOURCE)
        self.assertNotIn('[UninstallDelete]',SOURCE)
        self.assertNotIn('[InstallDelete]',SOURCE)
        self.assertIn('choco upgrade innosetup --version=6.6.1',WORKFLOW)
        self.assertIn('Installer did not retain the previous custom installation path',WORKFLOW)
        self.assertIn('Installer modified existing browser data',WORKFLOW)
        self.assertIn('windows-repair.log',WORKFLOW)

if __name__=='__main__':
    unittest.main()
