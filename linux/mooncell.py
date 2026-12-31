#!/usr/bin/env python3
"""Mooncell's Linux GTK 4 frontend. Browser metadata is owned by the Rust core."""
import ctypes
import json
import os
from pathlib import Path
import sys
import tempfile
import threading
import app_updates
import time
from urllib.parse import urlsplit

APP_ID = "com.mooncell.Mooncell"
VERSION = "0.8.35"
CORE = Path(os.environ.get("MOONCELL_CORE", Path(__file__).with_name("libbrowser_core.so")))
DATA = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share")) / "mooncell"
CACHE = Path(os.environ.get("XDG_CACHE_HOME", Path.home() / ".cache")) / "mooncell"


class Core:
    def __init__(self, directory):
        directory.mkdir(parents=True, exist_ok=True, mode=0o700)
        self.path = os.fsencode(directory / "browser.sqlite")
        self.lib = ctypes.CDLL(str(CORE))
        self.lib.browser_call.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
        self.lib.browser_call.restype = ctypes.c_void_p
        self.lib.browser_free.argtypes = [ctypes.c_void_p]
        self.lib.browser_free.restype = None

    def call(self, op, **args):
        ptr = self.lib.browser_call(self.path, json.dumps(dict(op=op, **args)).encode())
        if not ptr:
            raise RuntimeError("Rust core returned no response")
        try:
            result = json.loads(ctypes.string_at(ptr))
            if not result["ok"]:
                raise RuntimeError(result["error"])
            return result["value"]
        finally:
            self.lib.browser_free(ptr)


def self_test():
    with tempfile.TemporaryDirectory() as tmp:
        core = Core(Path(tmp))
        a = core.call("profiles")[0]["id"]
        b = core.call("create_profile", name="Work")
        first = core.call("new_tab", profile=a, url="https://example.org/", activate=True)
        second = core.call("new_tab", profile=b, url="https://example.com/", activate=True)
        core.call("reorder_tabs", ids=[second, first])
        reopened = Core(Path(tmp))
        assert [t["id"] for t in reopened.call("all_tabs")] == [second, first]
        assert reopened.call("workspace_selection") == {"profile": b, "id": second}
        assert reopened.call("tabs", profile=a)[0]["url"] == "https://example.org/"
        assert reopened.call("tabs", profile=b)[0]["url"] == "https://example.com/"
        print("Linux Rust core smoke passed")


if "--self-test" in sys.argv:
    self_test()
    sys.exit(0)

import gi
gi.require_version("Gtk", "4.0")
gi.require_version("WebKit", "6.0")
from gi.repository import Gio, GLib, Gtk, Gdk, Pango, WebKit


class Browser(Gtk.Application):
    def __init__(self, smoke=False):
        super().__init__(application_id=APP_ID if not smoke else APP_ID+".Smoke",
                         flags=Gio.ApplicationFlags.NON_UNIQUE if smoke else Gio.ApplicationFlags.HANDLES_OPEN)
        self.smoke = smoke
        self.test_dir = tempfile.TemporaryDirectory() if smoke else None
        self.data = Path(self.test_dir.name) if smoke else DATA
        self.cache = self.data / "cache" if smoke else CACHE
        self.core = Core(self.data)
        self.sessions = {}
        self.private_sessions = {}
        self.views = {}
        self.models = {}
        self.prefs = {}
        self.private = []
        self.active = None
        self.next_private = -1
        self.downloads = {}
        self.smoke_passed = False

    def button(self, title, fn, icon=None):
        box = Gtk.Button(icon_name=icon) if icon else Gtk.Button(label=title)
        box.set_tooltip_text(title)
        box.connect("clicked", lambda *_: self.safe(fn))
        return box

    def safe(self, fn):
        try:
            return fn()
        except Exception as exc:
            self.message("Mooncell", str(exc))

    def message(self, title, message):
        d = Gtk.MessageDialog(transient_for=self.win, modal=True, text=title, secondary_text=message,
                              buttons=Gtk.ButtonsType.CLOSE)
        d.connect("response", lambda *_: d.destroy())
        d.present()

    def dialog(self, title, body, accept=None, label="Save"):
        d = Gtk.Dialog(title=title, transient_for=self.win, modal=True, use_header_bar=True)
        d.set_default_size(min(560, max(300, self.win.get_width()-64)), -1)
        content = d.get_content_area()
        content.set_spacing(10)
        for side in ("top", "bottom", "start", "end"):
            getattr(content, "set_margin_"+side)(14)
        content.append(body)
        d.add_button("Close", Gtk.ResponseType.CANCEL)
        if accept:
            d.add_button(label, Gtk.ResponseType.OK).add_css_class("suggested-action")
        def done(_, response):
            if response == Gtk.ResponseType.OK and accept:
                d.destroy()
                self.safe(accept)
            else:
                d.destroy()
        d.connect("response", done)
        d.present()
        return d

    def vertical(self):
        return Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=7)

    def rows_dialog(self, title, rows):
        box = self.vertical()
        scroll = Gtk.ScrolledWindow(min_content_height=120, max_content_height=480,
                                    propagate_natural_height=True, hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.set_child(box)
        d = self.dialog(title, scroll)
        for label, fn in rows:
            b = self.button(label, lambda f=fn: (d.destroy(), f()))
            box.append(b)
        if not rows:
            box.append(Gtk.Label(label="Nothing here yet"))
        return d

    def do_activate(self):
        if hasattr(self, "win"):
            self.win.present()
            return
        self.win = Gtk.ApplicationWindow(application=self, title="Mooncell", default_width=1100, default_height=760)
        root = self.vertical()
        root.set_spacing(4)
        self.win.set_child(root)
        # Compact desktop toolbar and global tab strip; no per-profile filtering.
        header = Gtk.Box(spacing=5, margin_start=7, margin_end=7, margin_top=6)
        root.append(header)
        header.append(self.button("All tabs", self.overview, "view-grid-symbolic"))
        self.strip = Gtk.Box(spacing=4, homogeneous=True, hexpand=True)
        self.tab_scroll = Gtk.ScrolledWindow(hexpand=True, hscrollbar_policy=Gtk.PolicyType.AUTOMATIC,
                                              vscrollbar_policy=Gtk.PolicyType.NEVER)
        self.tab_scroll.set_child(self.strip)
        header.append(self.tab_scroll)
        header.append(self.button("New tab", self.request_tab, "list-add-symbolic"))
        self.profile_button = self.button("Profiles", self.profiles)
        header.append(self.profile_button)
        header.append(self.button("Browser menu", self.menu, "open-menu-symbolic"))
        bar = Gtk.Box(spacing=5, margin_start=7, margin_end=7)
        root.append(bar)
        for title, icon, handler in (("Back","go-previous-symbolic",lambda:self.view().go_back()),
                                     ("Forward","go-next-symbolic",lambda:self.view().go_forward()),
                                     ("Home","go-home-symbolic",lambda:self.navigate("about:blank"))):
            bar.append(self.button(title, handler, icon))
        self.address = Gtk.Entry(hexpand=True, placeholder_text="Search or enter URL")
        self.address.connect("activate", lambda *_: self.safe(lambda:self.navigate(self.address.get_text())))
        focus = Gtk.EventControllerFocus()
        focus.connect("enter", lambda *_: self.address.select_region(0,-1))
        self.address.add_controller(focus)
        bar.append(self.address)
        bar.append(self.button("Reload", lambda:self.view().reload(), "view-refresh-symbolic"))
        bar.append(self.button("Go", lambda:self.navigate(self.address.get_text()), "go-next-symbolic"))
        self.progress = Gtk.ProgressBar()
        self.progress.set_visible(False)
        root.append(self.progress)
        self.stack = Gtk.Stack(hexpand=True, vexpand=True, transition_type=Gtk.StackTransitionType.CROSSFADE,
                               transition_duration=150 if Gtk.Settings.get_default().get_property("gtk-enable-animations") else 0)
        root.append(self.stack)
        self.home=self.vertical();self.stack.add_named(self.home,"home")
        self.status = Gtk.Label(xalign=0, margin_start=9, margin_bottom=5, ellipsize=Pango.EllipsizeMode.END)
        root.append(self.status)
        keys = Gtk.EventControllerKey()
        keys.connect("key-pressed", self.keys)
        self.win.add_controller(keys)
        self.win.present()
        profiles = self.core.call("profiles")
        for p in profiles:
            self.core.call("downloads_recover", profile=p["id"])
        rows = self.core.call("all_tabs")
        if not rows:
            self.new_tab(profiles[0]["id"])
        else:
            self.select(next((t for t in rows if t["active"]),rows[0]))
        if self.smoke:
            def check():
                self.smoke_passed = self.active is not None and self.view().get_network_session() is not None
                self.quit()
                return False
            GLib.timeout_add(1500,check)

    def do_open(self, files, _count, _hint):
        self.activate()
        for file in files:
            if urlsplit(file.get_uri()).scheme in ("http","https"):
                self.safe(lambda f=file:self.new_tab(self.active["profile"], url=f.get_uri()))

    def keys(self, _, key, _code, mods):
        if mods & Gdk.ModifierType.CONTROL_MASK:
            if key == Gdk.KEY_l:
                self.address.grab_focus(); self.address.select_region(0,-1); return True
            if key == Gdk.KEY_t:
                self.safe(self.request_tab); return True
            if key == Gdk.KEY_w:
                self.safe(lambda:self.close_tab(self.active)); return True
            if key == Gdk.KEY_r:
                self.safe(lambda:self.view().reload()); return True
        return False

    def all_tabs(self):
        return self.core.call("all_tabs") + self.private

    def profile_name(self, owner):
        return next((p["name"] for p in self.core.call("profiles") if p["id"]==owner),"Profile")

    def request_tab(self, private=False):
        profiles = self.core.call("profiles")
        if len(profiles)==1:
            self.new_tab(profiles[0]["id"],private)
        else:
            self.rows_dialog("Open tab in", [(p["name"],lambda p=p:self.new_tab(p["id"],private)) for p in profiles])

    def new_tab(self, owner, private=False, url=None):
        if url is None:
            url = "about:blank" if private else self.core.call("settings",profile=owner).get("homepage") or "about:blank"
        if private:
            ident=self.next_private; self.next_private-=1
            tab=dict(id=ident,profile=owner,profile_name=self.profile_name(owner),url=url,title="",active=False)
            self.private.append(tab)
        else:
            ident=self.core.call("new_tab",profile=owner,url=url,activate=True)
            tab=next(t for t in self.core.call("all_tabs") if t["id"]==ident)
        self.select(tab)
        return self.view()

    def session(self, owner, private):
        cache = self.private_sessions if private else self.sessions
        if owner not in cache:
            if private:
                session=WebKit.NetworkSession.new_ephemeral()
            else:
                data=self.data/f"profile-{owner}"; data.mkdir(parents=True,exist_ok=True)
                session=WebKit.NetworkSession.new(str(data),str(self.cache/f"profile-{owner}"))
                session.get_cookie_manager().set_persistent_storage(str(data/"cookies.sqlite"),WebKit.CookiePersistentStorage.SQLITE)
            session.connect("download-started", lambda _,dl:self.safe(lambda:self.download_started(owner,private,dl)))
            cache[owner]=session
        return cache[owner]

    def view(self):
        return self.views[self.active["id"]]

    def select(self, tab):
        ident=tab["id"]; owner=tab["profile"]; private=ident<0
        if ident in self.models:
            self.models[ident].update(tab)
            tab=self.models[ident]
        else:self.models[ident]=tab
        self.active=tab
        if not private:
            self.core.call("select_tab",profile=owner,id=ident)
        if ident not in self.views:
            view=WebKit.WebView(network_session=self.session(owner,private))
            prefs=self.core.call("settings",profile=owner)
            self.prefs[owner]=prefs
            view.get_settings().set_enable_javascript(prefs["javascript"]=="true")
            view.connect("notify::uri",lambda obj,_:self.changed(tab,obj,True))
            view.connect("notify::title",lambda obj,_:self.changed(tab,obj,False))
            view.connect("notify::estimated-load-progress",lambda obj,_:self.loading(tab,obj))
            view.connect("load-changed",lambda obj,event:self.loading(tab,obj))
            view.connect("create",lambda *_:self.new_tab(owner,private,"about:blank"))
            view.connect("permission-request",lambda _,request:(request.deny(),True)[1])
            view.connect("decide-policy", lambda obj,decision,kind:self.policy(owner,obj,decision,kind))
            self.views[ident]=view
            self.stack.add_named(view,str(ident))
            view.load_uri(tab["url"])
        self.stack.set_visible_child_name(str(ident))
        if tab["url"]=="about:blank":self.show_home()
        self.address.set_text("" if tab["url"]=="about:blank" else tab["url"])
        self.profile_button.set_label(tab["profile_name"]+(" · Private" if private else ""))
        self.win.set_title("Mooncell — "+tab["profile_name"])
        self.refresh_strip()
        self.loading(tab,self.view())

    def show_home(self):
        child=self.home.get_first_child()
        while child:
            following=child.get_next_sibling();self.home.remove(child);child=following
        private=self.active["id"]<0
        card=self.vertical();card.set_halign(Gtk.Align.CENTER);card.set_valign(Gtk.Align.CENTER);card.set_vexpand(True)
        card.set_size_request(280,-1);card.set_spacing(14)
        icon=Gtk.Image.new_from_icon_name("web-browser-symbolic");icon.set_pixel_size(56);card.append(icon)
        heading=Gtk.Label(label="Private browsing" if private else "Mooncell");heading.add_css_class("title-1");card.append(heading)
        card.append(Gtk.Label(label="Private tabs are not restored." if private else self.active["profile_name"]))
        entry=Gtk.Entry(placeholder_text="Search or enter URL",hexpand=True)
        entry.connect("activate",lambda *_:self.safe(lambda:self.navigate(entry.get_text())))
        card.append(entry)
        if not private:
            actions=Gtk.Box(spacing=7,homogeneous=True)
            for title,fn in (("Bookmarks",lambda:self.records("bookmarks")),("History",lambda:self.records("history")),("Downloads",self.download_list)):
                actions.append(self.button(title,fn))
            card.append(actions)
            for shortcut in self.core.call("shortcuts",profile=self.active["profile"])[:12]:
                card.append(self.button(shortcut["title"],lambda url=shortcut["url"]:self.navigate(url)))
        scroll=Gtk.ScrolledWindow(vexpand=True,hexpand=True,hscrollbar_policy=Gtk.PolicyType.NEVER);scroll.set_child(card)
        self.home.append(scroll);self.stack.set_visible_child_name("home")

    def policy(self, owner, view, decision, kind):
        if kind == WebKit.PolicyDecisionType.RESPONSE and not decision.is_mime_type_supported():
            decision.download();return True
        if kind == WebKit.PolicyDecisionType.NAVIGATION_ACTION:
            uri=decision.get_navigation_action().get_request().get_uri()
            scheme=urlsplit(uri).scheme.lower()
            if scheme not in ("http","https","about","data","blob"):
                decision.ignore();return True
            if scheme=="http" and self.prefs.get(owner,{}).get("https_only")=="true":
                decision.ignore()
                GLib.idle_add(lambda: (view.load_uri("https:"+uri[5:]),False)[1])
                return True
        return False

    def changed(self, tab, view, visit):
        if tab["id"] not in self.views: return
        uri=view.get_uri()
        if not uri: return
        changed=uri!=tab["url"]
        title=view.get_title() or ""
        if not changed and title==tab["title"]:return
        tab.update(url=uri,title=title)
        if tab["id"]>0:
            self.core.call("update_tab",profile=tab["profile"],id=tab["id"],url=uri,title=tab["title"],visit=visit and changed)
        if self.active["id"]==tab["id"] and changed:
            self.address.set_text(uri if uri!="about:blank" else "")
            if uri=="about:blank":self.show_home()
            else:self.stack.set_visible_child_name(str(tab["id"]))
        self.refresh_strip()

    def loading(self,tab,view):
        if self.active["id"]!=tab["id"]:return
        self.progress.set_visible(view.is_loading())
        self.progress.set_fraction(view.get_estimated_load_progress())
        self.status.set_label("Loading…" if view.is_loading() else ("HTTPS connection" if tab["url"].startswith("https:") else "Ready"))

    def navigate(self,text):
        if not text.strip():return
        tab=self.active
        uri="about:blank" if text=="about:blank" else self.core.call("resolve",profile=tab["profile"],input=text)
        if tab["id"]>0:
            self.core.call("tab_url_intent",profile=tab["profile"],id=tab["id"],url=uri)
        if uri!="about:blank":self.stack.set_visible_child_name(str(tab["id"]))
        self.view().load_uri(uri)

    def refresh_strip(self):
        child=self.strip.get_first_child()
        while child:
            nxt=child.get_next_sibling();self.strip.remove(child);child=nxt
        for tab in self.all_tabs():
            active=tab["id"]==self.active["id"]
            item=Gtk.Box(spacing=1)
            title=Gtk.Label(label=tab["profile_name"]+(" · Private" if tab["id"]<0 else ""),ellipsize=Pango.EllipsizeMode.END,max_width_chars=14)
            b=self.button(tab["title"] or tab["url"],lambda t=tab:self.select(t))
            b.set_child(title);b.set_hexpand(True)
            if active:b.add_css_class("suggested-action")
            item.append(b)
            item.append(self.button("Close tab",lambda t=tab:self.close_tab(t),"window-close-symbolic"))
            self.strip.append(item)

    def close_tab(self,tab):
        ident=tab["id"]; owner=tab["profile"]
        if ident>0:self.core.call("close_tab",profile=owner,id=ident)
        else:self.private=[t for t in self.private if t["id"]!=ident]
        self.models.pop(ident,None)
        if ident in self.views:
            view=self.views.pop(ident);view.stop_loading();self.stack.remove(view)
        if ident<0 and not any(t["profile"]==owner for t in self.private):
            self.private_sessions.pop(owner,None)
            for dl,state in list(self.downloads.items()):
                if state.get("private") and state.get("owner")==owner:dl.cancel()
        if self.active["id"]==ident:
            rows=self.all_tabs()
            if rows:self.select(rows[-1])
            else:self.new_tab(owner)
        else:self.refresh_strip()

    def overview(self):
        self.rows_dialog("All tabs",[(t["profile_name"]+" — "+(t["title"] or t["url"]),lambda t=t:self.select(t)) for t in self.all_tabs()])

    def profiles(self):
        rows=[]
        for p in self.core.call("profiles"):
            rows.append((p["name"],lambda p=p:self.profile_actions(p)))
        rows.append(("Create profile",self.create_profile))
        self.rows_dialog("Profiles",rows)

    def profile_actions(self,p):
        def switch():
            tabs=[t for t in self.all_tabs() if t["profile"]==p["id"] and t["id"]>0]
            if tabs:self.select(tabs[-1])
            else:self.new_tab(p["id"])
        def rename():
            entry=Gtk.Entry(text=p["name"])
            def save():
                self.core.call("rename_profile",profile=p["id"],name=entry.get_text())
                for model in self.models.values():
                    if model["profile"]==p["id"]:model["profile_name"]=entry.get_text().strip()
                if self.active["profile"]==p["id"]:self.active["profile_name"]=entry.get_text().strip();self.profile_button.set_label(self.active["profile_name"])
                self.refresh_strip()
            self.dialog("Rename profile",entry,save)
        self.rows_dialog(p["name"],[("Switch profile",switch),("Rename profile",rename),("New tab",lambda:self.new_tab(p["id"]))])

    def create_profile(self):
        entry=Gtk.Entry(placeholder_text="Profile name")
        self.dialog("Create profile",entry,lambda:self.new_tab(self.core.call("create_profile",name=entry.get_text())),"Create")

    def menu(self):
        self.rows_dialog("Browser menu",[("Bookmarks",lambda:self.records("bookmarks")),("History",lambda:self.records("history")),
                        ("Downloads",self.download_list),("New tab",self.request_tab),("New private tab",lambda:self.request_tab(True)),
                        ("Page tools",self.page_tools),("Settings",self.settings)])

    def page_tools(self):
        self.rows_dialog("Page tools",[("Bookmark current page",self.bookmark),("Pin / group tab",self.tab_meta),
                                       ("Close tab",lambda:self.close_tab(self.active))])

    def bookmark(self):
        t=self.active
        if t["id"]>0 and t["url"]!="about:blank":
            self.core.call("bookmark",profile=t["profile"],url=t["url"],title=t["title"])
            self.status.set_label("Bookmark saved")

    def tab_meta(self):
        t=self.active
        if t["id"]<0:return
        box=self.vertical(); group=Gtk.Entry(placeholder_text="Group name",text=t.get("group",""))
        pin=Gtk.CheckButton(label="Pin tab",active=t.get("pinned",False));box.append(group);box.append(pin)
        self.dialog("Tab settings",box,lambda:(self.core.call("tab_meta",profile=t["profile"],id=t["id"],group=group.get_text(),pinned=pin.get_active()),self.refresh_strip()))

    def records(self,kind):
        if self.active["id"]<0:return self.message("Private browsing","Regular browsing records are hidden.")
        rows=self.core.call(kind,profile=self.active["profile"])
        self.rows_dialog(kind.title(),[(r["title"] or r["url"],lambda r=r:self.navigate(r["url"])) for r in rows])

    def settings(self):
        box=self.vertical();d=self.dialog("Settings",box)
        for heading,rows in (
            ("Browsing",[("Profiles",self.profiles),("Search engine",self.search_settings)]),
            ("Tools",[("Downloads",self.download_list),("Proton Pass web vault",lambda:self.new_tab(self.active["profile"],url="https://pass.proton.me/"))]),
            ("Privacy & data",[("Privacy & security",self.privacy),("Backup & Restore",self.backup)]),
            ("App",[("App updates",self.update_settings),("About Mooncell",lambda:self.message("Mooncell "+VERSION,"Linux · WebKitGTK"))])):
            label=Gtk.Label(label=heading,xalign=0);label.add_css_class("heading");box.append(label)
            for title,action in rows:box.append(self.button(title,lambda f=action:(d.destroy(),f())))


    def update_settings(self):
        box=self.vertical();feedback=Gtk.Label(label="Checking for updates…",wrap=True);box.append(feedback)
        progress=Gtk.ProgressBar(show_text=True);progress.set_visible(False);box.append(progress)
        install=Gtk.Button(label="Download update",sensitive=False);box.append(install)
        release=[None]
        dialog=self.dialog("App updates · "+VERSION,box)
        alive=[True]
        dialog.connect("close-request",lambda *_:(alive.__setitem__(0,False),False)[1])
        dialog.connect("response",lambda *_:alive.__setitem__(0,False))
        def on_main(fn):
            GLib.idle_add(lambda:(fn() if alive[0] else None,False)[1])
        def found(result):
            release[0]=result
            feedback.set_label("You are up to date." if result is None else f"Mooncell {result['version']} · {result['size']/1048576:.1f} MB")
            install.set_sensitive(result is not None)
        def failure(error):
            feedback.set_label(str(error));install.set_sensitive(release[0] is not None)
        def check():
            try:
                result=app_updates.check(VERSION);on_main(lambda:found(result))
            except Exception as e:on_main(lambda error=e:failure(error))
        def begin(*_):
            if getattr(self,"update_running",False):return
            available=release[0]
            if available is None:return
            self.update_running=True;install.set_sensitive(False);progress.set_visible(True)
            folder=Path(GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DOWNLOAD) or str(Path.home()/"Downloads"))
            def run():
                try:
                    path=app_updates.download(available,folder,lambda n:on_main(lambda n=n:progress.set_fraction(n/available["size"])))
                    def done():
                        feedback.set_label("Verified update downloaded. Install using your software center or run:\nflatpak install --user "+str(path))
                        install.set_label("Open downloaded bundle");install.set_sensitive(True)
                        install.disconnect(handler)
                        install.connect("clicked",lambda *_:self.safe(lambda:Gio.AppInfo.launch_default_for_uri(path.as_uri(),None)))
                    on_main(done)
                except Exception as e:on_main(lambda error=e:failure(error))
                finally:self.update_running=False
            threading.Thread(target=run,daemon=True).start()
        handler=install.connect("clicked",begin)
        threading.Thread(target=check,daemon=True).start()

    def search_settings(self):
        owner=self.active["profile"]
        self.rows_dialog("Search engine",[(row["name"],lambda row=row:self.core.call("set_setting",profile=owner,key="search",value=row["id"])) for row in self.core.call("search_engines") if row["id"]!="custom"])

    def privacy(self):
        owner=self.active["profile"];prefs=self.core.call("settings",profile=owner);box=self.vertical();controls={}
        for key,label in (("javascript","Enable JavaScript"),("https_only","HTTPS-only navigation")):
            control=Gtk.CheckButton(label=label,active=prefs[key]=="true");box.append(control);controls[key]=control
        def save():
            for key,control in controls.items(): self.core.call("set_setting",profile=owner,key=key,value=str(control.get_active()).lower())
            self.prefs[owner]=self.core.call("settings",profile=owner)
            for t in self.all_tabs():
                if t["profile"]==owner and t["id"] in self.views:
                    self.views[t["id"]].get_settings().set_enable_javascript(controls["javascript"].get_active())
        self.dialog("Privacy & security",box,save)

    def backup(self):
        if self.private:return self.message("Backup","Close private tabs before exporting or restoring.")
        self.rows_dialog("Backup & Restore",[("Export encrypted backup",lambda:self.backup_file(False)),("Import encrypted backup",lambda:self.backup_file(True))])

    def backup_file(self,restore):
        box=self.vertical(); password=Gtk.PasswordEntry(placeholder_text="Backup password",show_peek_icon=True)
        box.append(Gtk.Label(label="Portable browser records only. Website cookies, passwords and storage are not exported.",wrap=True))
        box.append(password)
        def choose():
            secret=password.get_text()
            if len(secret)<8:raise ValueError("Use at least 8 characters.")
            chooser=Gtk.FileChooserNative(title="Import backup" if restore else "Export backup",transient_for=self.win,
                action=Gtk.FileChooserAction.OPEN if restore else Gtk.FileChooserAction.SAVE)
            if not restore:chooser.set_current_name("Mooncell-backup.mcb")
            def selected(d,response):
                if response==Gtk.ResponseType.ACCEPT:
                    self.safe(lambda:self.transfer_backup(Path(d.get_file().get_path()),secret,restore))
                d.destroy()
            chooser.connect("response",selected);chooser.show()
        self.dialog("Import backup" if restore else "Export backup",box,choose,"Continue")

    def transfer_backup(self,path,password,restore):
        if restore:
            if path.stat().st_size>64*1024*1024:raise ValueError("Backup too large")
            data=path.read_text()
            preview=self.core.call("preview_workspace",password=password,backup=data)
            box=Gtk.Label(label="Merge backup into new profiles?\n"+", ".join(preview.get("profiles",[])),wrap=True)
            def apply():
                sections=[s for s in preview["sections"] if s not in ("cookies","logins","site_preferences")]
                self.core.call("restore_workspace",password=password,backup=data,sections=sections,replace_empty=False,download_root=str(self.data/"restored-downloads"))
                self.refresh_strip();self.message("Backup restored","Portable records merged into isolated profiles.")
            self.dialog("Review backup",box,apply,"Restore")
        else:
            data=self.core.call("export_workspace",password=password)
            with tempfile.NamedTemporaryFile(dir=path.parent,mode="w",delete=False) as f:
                f.write(data);temp=Path(f.name)
            try: os.replace(temp,path)
            finally: temp.unlink(missing_ok=True)
            self.message("Backup exported",str(path))

    def download_started(self,owner,private,download):
        state={"id":None,"status":"In progress","total":0,"last":0,"owner":owner,"private":private}
        self.downloads[download]=state
        def destination(dl,suggested):
            folder=Path(GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DOWNLOAD) or str(Path.home()/"Downloads"))
            folder.mkdir(parents=True,exist_ok=True)
            name=Path(suggested).name or "download";path=folder/name; counter=1
            while path.exists() or any(d.get("path")==str(path) for d in self.downloads.values()):
                path=folder/(Path(name).stem+f" ({counter})"+Path(name).suffix);counter+=1
            state["path"]=str(path);state["name"]=path.name
            response=dl.get_response()
            state["total"]=max(0,response.get_content_length()) if response else 0
            if not private:
                state["id"]=self.core.call("download_add",profile=owner,name=path.name,path=str(path),total=state["total"],source=dl.get_request().get_uri())
            dl.set_destination(str(path));return True
        def update(dl,status):
            state["status"]=status
            if state["id"] is not None:
                self.core.call("download_update",profile=owner,id=state["id"],status=status,received=dl.get_received_data_length(),total=state["total"])
        def progress(dl,_):
            now=time.monotonic()
            if now-state["last"]>=1:
                state["last"]=now;update(dl,"In progress")
        def failed(dl,error):
            self.safe(lambda:update(dl,"Failed"))
        def finished(dl):
            if state["status"]!="Failed":self.safe(lambda:update(dl,"Completed"))
            self.downloads.pop(dl,None)
            self.status.set_label("Download "+state["status"].lower())
        download.connect("decide-destination",destination)
        download.connect("received-data",progress)
        download.connect("failed",failed)
        download.connect("finished",finished)

    def download_list(self):
        if self.active["id"]<0:return self.message("Private downloads","Download history is not saved for private tabs.")
        owner=self.active["profile"]
        box=self.vertical()
        scroll=Gtk.ScrolledWindow(min_content_height=120,max_content_height=480,propagate_natural_height=True,hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.set_child(box)
        dialog=self.dialog("Downloads",scroll)
        rows=self.core.call("downloads",profile=owner)
        if not rows:box.append(Gtk.Label(label="No downloads"))
        for row in rows:
            line=Gtk.Box(spacing=8)
            details=self.button(row["name"]+" · "+row["status"],lambda r=row:self.message(r["name"],r["path"]))
            details.set_hexpand(True);line.append(details)
            if row["status"]=="Completed" and row["path"]:
                def confirm(r=row):
                    warning=Gtk.Label(label="Permanently delete "+r["name"]+" from this device and remove its record? This cannot be undone.\n"+r["path"],wrap=True)
                    def remove():
                        self.core.call("download_delete_file",profile=owner,id=r["id"],path=r["path"])
                        dialog.destroy();self.download_list()
                    prompt=self.dialog("Delete download?",warning,remove,"Delete permanently")
                    prompt.set_transient_for(dialog)
                    button=prompt.get_widget_for_response(Gtk.ResponseType.OK)
                    if button:
                        button.remove_css_class("suggested-action");button.add_css_class("destructive-action")
                button=self.button("Delete",confirm);button.add_css_class("destructive-action");line.append(button)
            box.append(line)



if __name__=="__main__":
    smoke="--smoke-test" in sys.argv
    app=Browser(smoke)
    result=app.run([sys.argv[0]] if smoke else sys.argv)
    if smoke and not app.smoke_passed:result=1
    sys.exit(result)
