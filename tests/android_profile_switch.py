"""On-device same-process profile switch test; runs on a dedicated CI emulator."""
import re
import subprocess
import time
import xml.etree.ElementTree as ET

PACKAGE = "com.mooncell"

def adb(*args, timeout=25):
    return subprocess.check_output(["adb", *args], text=True, stderr=subprocess.STDOUT, timeout=timeout)

def shell(*args, timeout=25):
    return adb("shell", *args, timeout=timeout)

def ui():
    shell("uiautomator", "dump", "/sdcard/mooncell-smoke.xml")
    return ET.fromstring(shell("cat", "/sdcard/mooncell-smoke.xml"))

def locate(root, label):
    for node in root.iter("node"):
        if node.get("package") != PACKAGE:
            continue
        for field in ("text", "content-desc"):
            value = node.get(field, "")
            if value == label or value.startswith(label + "\n") or value.startswith(label + ", "):
                return node
    return None

def wait_ui(predicate, label, seconds=45):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        try:
            result = predicate(ui())
            if result is not None and result is not False:
                return result
        except (subprocess.SubprocessError, ET.ParseError):
            pass
        time.sleep(.35)
    raise AssertionError("Timed out waiting for " + label)

def tap(label):
    node = wait_ui(lambda root: locate(root, label), label)
    bounds = list(map(int, re.findall(r"\d+", node.get("bounds", ""))))
    assert len(bounds) == 4, node.attrib
    shell("input", "tap", str((bounds[0] + bounds[2]) // 2), str((bounds[1] + bounds[3]) // 2))

def tap_tab(label):
    # Locate the strip using the two fixed controls; scroll horizontally if needed.
    for attempt in range(5):
        root=ui()
        node=locate(root,label)
        if node is not None:
            tap(label)
            return
        left=locate(root,"Manage profiles")
        right=locate(root,"All tabs")
        assert left is not None and right is not None, "Missing global tab strip"
        a=list(map(int,re.findall(r"\d+",left.get("bounds",""))))
        b=list(map(int,re.findall(r"\d+",right.get("bounds",""))))
        y=(a[1]+a[3])//2
        start,end=(a[2]+8,b[0]-8) if attempt<2 else (b[0]-8,a[2]+8)
        shell("input","swipe",str(start),str(y),str(end),str(y),"250")
    tap(label)

def pid():
    return shell("pidof", PACKAGE).strip()

def wait_browser(profile, old_pid=None):
    def check(root):
        if locate(root, "Active tab, " + profile) is None or locate(root, "Profiles") is not None or locate(root, "Open tab in") is not None:
            return False
        activities = shell("dumpsys", "activity", "activities")
        if not any(("mResumedActivity" in line or "topResumedActivity" in line) and PACKAGE in line and "MainActivity" in line for line in activities.splitlines()):
            return False
        current = pid()
        return current if current and current != old_pid else False
    return wait_ui(check, "foreground Mooncell profile " + profile, 60)

def main():
    # Dedicated emulator only: clear instrumentation fixture to get predictable
    # names, then launch once. No start command after this.
    shell("pm", "clear", PACKAGE)
    shell("am", "start", "-W", "-n", PACKAGE + "/.MainActivity", timeout=60)
    personal_pid = wait_browser("Personal")
    tap("Manage profiles")
    tap("New profile name")
    shell("input", "text", "WorkTest")
    shell("input", "keyevent", "4")
    tap("Create profile")
    work_pid = wait_browser("WorkTest")
    assert work_pid == personal_pid, "Blank profile creation restarted Mooncell"
    print("PASS: creating blank profile kept browser process", flush=True)
    tap_tab("Tab, Personal")
    next_pid = wait_browser("Personal")
    assert next_pid == work_pid, "Blank profile switch restarted Mooncell"
    print("PASS: switching blank profiles kept browser process", flush=True)
    tap("New tab")
    tap("WorkTest")
    target_pid = wait_browser("WorkTest")
    assert target_pid == next_pid, "New blank tab restarted Mooncell"
    print("PASS: creating blank tab in another profile kept browser process", flush=True)

    # Require a real WebView, independent of network connectivity.
    tap("Search or type URL")
    shell("input", "text", "http://127.0.0.1:9/mooncell-smoke")
    tap("Go")
    wait_ui(lambda root: locate(root, "Active tab, WorkTest"), "browser after navigation")
    tap_tab("Tab, Personal")
    assert wait_browser("Personal")==target_pid, "Active profile switch restarted Mooncell"
    tap_tab("Tab, WorkTest, Start page")
    assert wait_browser("WorkTest")==target_pid, "Returning to first Work tab restarted Mooncell"
    wait_ui(lambda root: locate(root, "Search or type URL"), "first Work start page")
    # Only the second Work tab is inactive; select it directly from the strip.
    tap_tab("Tab, WorkTest")
    wait_ui(lambda root:locate(root,"http://127.0.0.1:9/mooncell-smoke"),"second Work tab")
    assert wait_browser("WorkTest")==target_pid, "Returning to warm profile restarted Mooncell"
    print("PASS: global tab strip selects exact tabs across and within profiles", flush=True)
    shell("am","force-stop",PACKAGE)
    shell("am","start","-W","-n",PACKAGE+"/.MainActivity",timeout=60)
    wait_browser("WorkTest")
    wait_ui(lambda root:locate(root,"http://127.0.0.1:9/mooncell-smoke"),"restored URL")
    print("PASS: selected profile and URL survive force stop",flush=True)

if __name__ == "__main__":
    try:
        main()
    except Exception:
        print(adb("logcat", "-d", "-t", "250"), flush=True)
        raise
