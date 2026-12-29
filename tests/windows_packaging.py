"""Static deployment contract checks (actual Windows installation is tested in CI)."""
from pathlib import Path
import struct
import xml.etree.ElementTree as ET
import tomllib

ROOT = Path(__file__).resolve().parents[1]
project = ET.parse(ROOT / "windows/NativeBrowser/NativeBrowser.csproj")
version = tomllib.loads((ROOT / "core/Cargo.toml").read_text())["package"]["version"]
assert project.findtext(".//Version") == version
assert project.findtext(".//WindowsPackageType") == "None"
assert project.findtext(".//SelfContained") == "true"
assert project.findtext(".//WindowsAppSDKSelfContained") == "true"
icon = ROOT / "windows/NativeBrowser" / project.findtext(".//ApplicationIcon").replace("\\", "/")
data = icon.read_bytes()
reserved, kind, count = struct.unpack_from("<HHH", data)
assert (reserved, kind) == (0, 1)
sizes = set()
for i in range(count):
    width, height, _, _, _, _, size, offset = struct.unpack_from("<BBBBHHII", data, 6 + 16 * i)
    assert size > 0 and offset + size <= len(data)
    sizes.add((width or 256, height or 256))
assert {(16, 16), (32, 32), (48, 48), (256, 256)} <= sizes
assert project.findtext(".//ApplicationManifest") == "app.manifest"
ET.parse(ROOT / "windows/NativeBrowser/app.manifest")
setup = (ROOT / "windows/installer/NativeBrowser.iss").read_text()
assert f'#define AppVersion "{version}"' in setup
assert "SetupIconFile=" in setup and "PrepareToInstall" in setup and "MicrosoftEdgeWebview2Setup.exe" in setup
assert "DefaultDirName={localappdata}\\Programs\\Mooncell" in setup
assert "UsePreviousAppDir=yes" in setup
assert "AppId={{65E4C996-32FF-40D0-BC28-57C93A1B7083}" in setup
assert '"NativeBrowser"' in (ROOT / "windows/NativeBrowser/Core.cs").read_text()
assert "[UninstallDelete]" not in setup
workflow = (ROOT / ".github/workflows/build.yml").read_text()
assert "--self-contained true -p:WindowsAppSDKSelfContained=true" in workflow
assert "Get-AuthenticodeSignature" in workflow
assert workflow.index("Verify installed Mooncell starts") < workflow.index("name: Mooncell-Windows-installer")
assert "--startup-report" in workflow
print("PASS: Windows packaging, icon, version, installer/runtime and startup test contracts")

appearance = (ROOT / "windows/NativeBrowser/SystemAppearance.cs").read_text()
assert "Windows.UI.ViewManagement" not in appearance
assert "SetWindowSubclass" in appearance and "SystemParametersInfoW" in appearance
browser = (ROOT / "windows/NativeBrowser/BrowserWindow.cs").read_text()
assert "appearance.Subscribe(WinRT.Interop.WindowNative.GetWindowHandle(this),AppearanceChanged)" in browser
assert 'StartupDiagnostics.Mark("Create first WebView2 controller")' in browser
assert "windows-crash-events.txt" in workflow and "windows-startup.json.stage.json" in workflow
print("PASS: desktop appearance and crash-reporting contract")

# The unpackaged build must publish the generated application resource index,
# not merely the Windows App SDK framework resource indexes.
assert project.findtext(".//AppxGenerateProjectPriFile") == "true"
assert project.findtext(".//AppxPackage") == "false"
target = project.find(".//Target[@Name='PublishMooncellXamlResources']")
assert target is not None and target.attrib["AfterTargets"] == "Publish"
assert target.find("Error") is not None
copies = target.findall("Copy")
assert any(c.attrib.get("SourceFiles") == "$(MooncellAppPri)" and c.attrib.get("DestinationFiles") == "$(PublishDir)$(AssemblyName).pri" for c in copies)
assert any(c.attrib.get("DestinationFiles") == "$(PublishDir)resources.pri" for c in copies)
assert "'Mooncell.pri','resources.pri'" in workflow
assert "Get-FileHash -LiteralPath" in workflow
assert "Installer omitted $relative" in workflow
assert workflow.index("Verified $($publishedFiles.Count) installed payload files") < workflow.index("Start-Process $exe -WorkingDirectory")
print("PASS: generated app PRI publishing and installed resource integrity contracts")
