"""Exercise the actual SQL strings in the Rust workspace implementation without native toolchains."""
import pathlib, re, sqlite3, tempfile, multiprocessing, os
ROOT = pathlib.Path(__file__).resolve().parents[1]
source = (ROOT / "core/src/lib.rs").read_text()
# The connection PRAGMAs and versioned schema are separate batches.
# Select the actual schema by its WAL/CREATE TABLE content, not the first execute_batch.
connection_sql = re.search(r'db.execute_batch\("(PRAGMA foreign_keys=ON;[^"]+)"\)\?;', source).group(1)
schema_sql = re.search(r'db.execute_batch\("(PRAGMA journal_mode=WAL;\s*CREATE TABLE IF NOT EXISTS profiles[^"]+)"\)\?;', source, re.S).group(1)
schema = connection_sql + "\n" + schema_sql
global_query = re.search(r'fn all_tabs.*?db.prepare(?:_cached)?\("([^"]+)"\)', source, re.S).group(1)
selection_sql = re.search(r'fn select_workspace.*?db.execute\("([^"]+)"', source, re.S).group(1)
workspace_sql = re.search(r'fn select_workspace.*?db.execute\("INSERT INTO workspace_selection([^"]+)"',source,re.S).group(1)
workspace_sql = "INSERT INTO workspace_selection" + workspace_sql
def select(db, owner, tab):
    with db:
        if db.execute(selection_sql, (owner, tab)).rowcount:
            db.execute(workspace_sql,(tab,))
            return True
        return False
def abrupt(path):
    db = sqlite3.connect(path)
    db.executescript(schema)
    with db:
        tab = db.execute("INSERT INTO tabs(profile,url) VALUES(?,?)",(2,"https://example.com/new")).lastrowid
        assert db.execute(selection_sql, (2,tab)).rowcount
        db.execute(workspace_sql,(tab,))
    os._exit(0)
def main():
    with tempfile.TemporaryDirectory() as tmp:
        path=str(pathlib.Path(tmp)/"test.sqlite")
        db=sqlite3.connect(path)
        # Simulate old v0.5 schema and records before applying the new schema.
        db.executescript(re.sub(r'CREATE TABLE IF NOT EXISTS (workspace_selection|shortcuts)[^;]+;', '', schema))
        with db:
            db.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')")
            t=db.execute("INSERT INTO tabs(profile,url,title) VALUES(1,'https://example.org/','Personal page')").lastrowid
            db.execute("INSERT INTO active_tabs(profile,tab) VALUES(1,?)",(t,))
        db.executescript(schema)
        db.executescript("CREATE TABLE sync_state(dummy TEXT); CREATE TABLE sync_pending(dummy TEXT);")
        migration = re.search(r'db.execute_batch\("(BEGIN IMMEDIATE; DROP TABLE IF EXISTS sync_pending;[^"]+)"\)',source).group(1)
        db.executescript(migration)
        assert db.execute("PRAGMA user_version").fetchone()==(1,)
        # Match the Rust v3 completion marker after the idempotent migration.
        version = int(re.search(r'db.pragma_update\(None,"user_version",(\d+)\)\?;',source).group(1))
        security_migration=re.search(r'db.execute_batch\("(BEGIN IMMEDIATE; CREATE TABLE IF NOT EXISTS app_lock_policy[^"]+)"\)\?;',source).group(1)
        db.executescript(security_migration)
        db.execute(f"PRAGMA user_version={version}")
        assert db.execute("PRAGMA user_version").fetchone()==(6,)
        assert not db.execute("SELECT name FROM sqlite_master WHERE name IN ('sync_state','sync_pending')").fetchall()
        assert db.execute("SELECT url FROM tabs WHERE id=?",(t,)).fetchone()==("https://example.org/",)
        assert db.execute("SELECT name FROM profiles WHERE id=2").fetchone()==("Work",)
        profile_query = re.search(r'db.prepare\("(SELECT p.id,p.name FROM profiles[^"]+)"\)', source).group(1)
        profile_insert = re.search(r'tx.prepare\("(INSERT INTO profile_order[^"]+)"\)', source).group(1)
        with db:
            db.execute(profile_insert,(2,0))
            db.execute(profile_insert,(1,1))
        assert [r[0] for r in db.execute(profile_query)] == [2,1]
        # Actual Rust shortcut SQL: scoped additions, rename-by-URL, and scoped deletes.
        upsert=re.search(r'tx.execute\("(INSERT INTO shortcuts[^"]+)"',source).group(1)
        remove=re.search(r'db.execute\("(DELETE FROM shortcuts[^"]+)"',source).group(1)
        with db:
            db.execute(upsert,(1,"https://example.org","Example"))
            db.execute(upsert,(2,"https://example.org","Work site"))
            db.execute(upsert,(1,"https://example.org","Example updated"))
        assert db.execute("SELECT title FROM shortcuts WHERE profile=1").fetchall()==[("Example updated",)]
        assert db.execute("SELECT title FROM shortcuts WHERE profile=2").fetchall()==[("Work site",)]
        shortcut=db.execute("SELECT id FROM shortcuts WHERE profile=1").fetchone()[0]
        with db: db.execute(remove,(2,shortcut))
        assert db.execute("SELECT count(*) FROM shortcuts WHERE profile=1").fetchone()==(1,)
        assert select(db,1,t)
        assert not select(db,2,t)
        with db:
            db.execute("INSERT INTO bookmarks(profile,url,title) VALUES(1,'https://example.org','Saved')")
            db.execute("INSERT INTO history(profile,url,title) VALUES(1,'https://example.org','Visited')")
            db.execute("INSERT INTO preferences(profile,key,value) VALUES(1,'theme','dark')")
            download_id=db.execute("INSERT INTO downloads(profile,name,path,status) VALUES(1,'saved.txt','/saved.txt','Complete')").lastrowid
            db.execute("INSERT INTO download_details(id,source,final_url,mime,connections,limit_kib) VALUES(?,?,?,?,?,?)",(download_id,"https://example.org/file","https://cdn.example.org/file","application/zip",2,256))
            db.execute("INSERT INTO app_lock(singleton,salt,digest,failures,retry_after) VALUES(1,?,?,3,2000000000)",(b'test-salt',b'test-digest'))
            db.execute("INSERT INTO app_lock_policy(singleton,max_attempts,minutes,progressive) VALUES(1,3,30,1)")
            db.execute("INSERT INTO builtin_filter_cache(url,body,updated) VALUES(?,?,?)",("https://easylist.to/easylist/easylist.txt","! Title: test",123))
        db.close()
        process=multiprocessing.Process(target=abrupt,args=(path,))
        process.start();process.join(10)
        assert process.exitcode==0, process.exitcode
        db=sqlite3.connect(path)
        db.executescript(schema)
        assert db.execute("SELECT title FROM bookmarks WHERE profile=1").fetchall()==[("Saved",)]
        assert db.execute("SELECT title FROM history WHERE profile=1").fetchall()==[("Visited",)]
        assert db.execute("SELECT value FROM preferences WHERE profile=1 AND key='theme'").fetchone()==("dark",)
        assert db.execute("SELECT name FROM downloads WHERE profile=1").fetchall()==[("saved.txt",)]
        assert db.execute("SELECT source,final_url,connections,limit_kib FROM download_details").fetchone()==("https://example.org/file","https://cdn.example.org/file",2,256)
        with db:
            db.execute("INSERT INTO downloads(profile,name,path,status) VALUES(1,'queued.bin','/queued.bin','Queued')")
            db.execute("INSERT INTO downloads(profile,name,path,status) VALUES(2,'work.bin','/work.bin','Queued')")
            recovery=re.search(r'"downloads_recover" => \{ db.execute\("([^"]+)"',source).group(1)
            db.execute(recovery,(1,))
        assert db.execute("SELECT status FROM downloads WHERE name='queued.bin'").fetchone()==("Interrupted",)
        assert db.execute("SELECT status FROM downloads WHERE name='work.bin'").fetchone()==("Queued",)
        assert db.execute("SELECT status FROM downloads WHERE name='saved.txt'").fetchone()==("Complete",)
        assert db.execute("SELECT salt,digest,failures,retry_after FROM app_lock").fetchone()==(b'test-salt',b'test-digest',3,2000000000)
        assert db.execute("SELECT max_attempts,minutes,progressive FROM app_lock_policy").fetchone()==(3,30,1)
        assert db.execute("SELECT body FROM builtin_filter_cache").fetchone()==("! Title: test",)
        rows=db.execute(global_query).fetchall()
        assert len(rows)==2 and rows[0][2]=="Personal" and rows[1][2]=="Work"
        assert rows[1][3]=="https://example.com/new" and rows[1][-1]==1
        with db:
            db.execute("DELETE FROM profiles WHERE id=2")
        assert len(db.execute(global_query).fetchall())==1
        assert db.execute("SELECT count(*) FROM shortcuts WHERE profile=2").fetchone()==(0,)
        assert db.execute("SELECT profile FROM profile_order").fetchall()==[(1,)]
        assert not db.execute("SELECT * FROM workspace_selection").fetchall()
        assert db.execute("PRAGMA integrity_check").fetchone()==("ok",)
        db.close()
    print("PASS: additive migration, profile ownership, atomic creation/selection, abrupt process exit, cascade deletion, scoped shortcut migration")
if __name__=="__main__": main()
