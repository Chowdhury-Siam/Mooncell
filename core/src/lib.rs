use rusqlite::{params, Connection, OptionalExtension};
mod backup;
mod workspace_backup;
mod customization;
mod filters;
mod advanced;
mod app_lock;
use serde_json::{json, Value};
use std::{ffi::{c_char, CStr, CString}, panic::catch_unwind};
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

fn open(path: &str) -> Result<Connection> {
    let db = Connection::open(path)?;
    db.busy_timeout(std::time::Duration::from_secs(3))?;
    db.execute_batch("PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL;")?;
    // Schema is installed once per database, not on every address/title event.
    let installed:i64=db.pragma_query_value(None,"user_version",|r|r.get(0))?;
    if installed>=6{return Ok(db)}
    if installed==5{upgrade_security(&db)?;return Ok(db)}
    if installed==4{
        db.execute_batch("BEGIN IMMEDIATE; CREATE TABLE IF NOT EXISTS download_details(id INTEGER PRIMARY KEY REFERENCES downloads(id) ON DELETE CASCADE,source TEXT NOT NULL DEFAULT '',final_url TEXT NOT NULL DEFAULT '',mime TEXT NOT NULL DEFAULT '',server TEXT NOT NULL DEFAULT '',connections INTEGER NOT NULL DEFAULT 0,limit_kib INTEGER NOT NULL DEFAULT 0); PRAGMA user_version=5; COMMIT;")?;upgrade_security(&db)?;return Ok(db)
    }
    if installed==3{
        db.execute_batch("BEGIN IMMEDIATE; CREATE TABLE IF NOT EXISTS app_lock(singleton INTEGER PRIMARY KEY CHECK(singleton=1),salt BLOB NOT NULL,digest BLOB NOT NULL,failures INTEGER NOT NULL DEFAULT 0,retry_after INTEGER NOT NULL DEFAULT 0); CREATE INDEX IF NOT EXISTS history_profile_url ON history(profile,url,id); CREATE TABLE IF NOT EXISTS download_details(id INTEGER PRIMARY KEY REFERENCES downloads(id) ON DELETE CASCADE,source TEXT NOT NULL DEFAULT '',final_url TEXT NOT NULL DEFAULT '',mime TEXT NOT NULL DEFAULT '',server TEXT NOT NULL DEFAULT '',connections INTEGER NOT NULL DEFAULT 0,limit_kib INTEGER NOT NULL DEFAULT 0); PRAGMA user_version=5; COMMIT;")?;
        upgrade_security(&db)?;return Ok(db)
    }
    db.execute_batch("PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS profiles(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL UNIQUE);
        CREATE TABLE IF NOT EXISTS profile_order(profile INTEGER PRIMARY KEY REFERENCES profiles(id) ON DELETE CASCADE,position INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS tabs(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,title TEXT NOT NULL DEFAULT '');
        CREATE TABLE IF NOT EXISTS history(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,title TEXT NOT NULL DEFAULT '', visited INTEGER NOT NULL DEFAULT (unixepoch()));
        CREATE TABLE IF NOT EXISTS bookmarks(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,title TEXT NOT NULL DEFAULT '',UNIQUE(profile,url));
        CREATE TABLE IF NOT EXISTS shortcuts(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,title TEXT NOT NULL,UNIQUE(profile,url));
        CREATE TABLE IF NOT EXISTS preferences(profile INTEGER REFERENCES profiles(id) ON DELETE CASCADE,key TEXT NOT NULL,value TEXT NOT NULL,PRIMARY KEY(profile,key));
        CREATE TABLE IF NOT EXISTS active_tabs(profile INTEGER PRIMARY KEY REFERENCES profiles(id) ON DELETE CASCADE,tab INTEGER NOT NULL REFERENCES tabs(id) ON DELETE CASCADE);
        CREATE TABLE IF NOT EXISTS workspace_selection(singleton INTEGER PRIMARY KEY CHECK(singleton=1),tab INTEGER NOT NULL REFERENCES tabs(id) ON DELETE CASCADE);
        CREATE TABLE IF NOT EXISTS tab_meta(tab INTEGER PRIMARY KEY REFERENCES tabs(id) ON DELETE CASCADE,group_name TEXT NOT NULL DEFAULT '',pinned INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS tab_order(tab INTEGER PRIMARY KEY REFERENCES tabs(id) ON DELETE CASCADE,position INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS downloads(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,name TEXT NOT NULL,path TEXT NOT NULL,status TEXT NOT NULL,received INTEGER NOT NULL DEFAULT 0,total INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS filter_subscriptions(profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,body TEXT NOT NULL,updated INTEGER NOT NULL,PRIMARY KEY(profile,url));
        CREATE TABLE IF NOT EXISTS filter_lists(profile INTEGER PRIMARY KEY REFERENCES profiles(id) ON DELETE CASCADE,rules TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS download_details(id INTEGER PRIMARY KEY REFERENCES downloads(id) ON DELETE CASCADE,source TEXT NOT NULL DEFAULT '',final_url TEXT NOT NULL DEFAULT '',mime TEXT NOT NULL DEFAULT '',server TEXT NOT NULL DEFAULT '',connections INTEGER NOT NULL DEFAULT 0,limit_kib INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS download_resume(id INTEGER PRIMARY KEY REFERENCES downloads(id) ON DELETE CASCADE,url TEXT NOT NULL,etag TEXT NOT NULL,partial TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS tabs_profile ON tabs(profile,id);
        CREATE INDEX IF NOT EXISTS history_profile ON history(profile,id);
        CREATE INDEX IF NOT EXISTS history_profile_url ON history(profile,url,id);
        CREATE TABLE IF NOT EXISTS app_lock(singleton INTEGER PRIMARY KEY CHECK(singleton=1),salt BLOB NOT NULL,digest BLOB NOT NULL,failures INTEGER NOT NULL DEFAULT 0,retry_after INTEGER NOT NULL DEFAULT 0);
        INSERT INTO profiles(name) SELECT 'Personal' WHERE NOT EXISTS(SELECT 1 FROM profiles);")?;
    // Remove only the retired sync metadata, never the actual profiles,
    // preferences, bookmarks or tabs. Backups keep their original format.
    let version:i64=db.pragma_query_value(None,"user_version",|r|r.get(0))?;
    if version<1 {
        db.execute_batch("BEGIN IMMEDIATE; DROP TABLE IF EXISTS sync_pending; DROP TABLE IF EXISTS sync_state; PRAGMA user_version=1; COMMIT;")?;
    }
    upgrade_security(&db)?;
    db.pragma_update(None,"user_version",6)?;
    Ok(db)
}
fn upgrade_security(db:&Connection)->Result<()>{
    db.execute_batch("BEGIN IMMEDIATE; CREATE TABLE IF NOT EXISTS app_lock_policy(singleton INTEGER PRIMARY KEY CHECK(singleton=1),max_attempts INTEGER NOT NULL DEFAULT 5,minutes INTEGER NOT NULL DEFAULT 10,progressive INTEGER NOT NULL DEFAULT 1); CREATE TABLE IF NOT EXISTS builtin_filter_cache(url TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL); PRAGMA user_version=6; COMMIT;")?;
    Ok(())
}
fn str_arg<'a>(v: &'a Value, key: &str) -> Result<&'a str> {
    v[key].as_str().ok_or_else(|| format!("Missing string: {key}").into())
}
fn int_arg(v: &Value, key: &str) -> Result<i64> {
    v[key].as_i64().ok_or_else(|| format!("Missing integer: {key}").into())
}
// Single authoritative catalog used by both native clients and backup validation.
const SEARCH_ENGINES:&[(&str,&str,&str,&str)]=&[
    ("duckduckgo","DuckDuckGo","https://duckduckgo.com/","q"),
    ("google","Google","https://www.google.com/search","q"),
    ("bing","Bing","https://www.bing.com/search","q"),
    ("yahoo","Yahoo","https://search.yahoo.com/search","p"),
    ("brave","Brave Search","https://search.brave.com/search","q"),
    ("ecosia","Ecosia","https://www.ecosia.org/search","q"),
    ("startpage","Startpage","https://www.startpage.com/sp/search","query"),
    ("qwant","Qwant","https://www.qwant.com/","q"),
    ("mojeek","Mojeek","https://www.mojeek.com/search","q"),
    ("yandex","Yandex","https://yandex.com/search/","text"),
    ("custom","Custom","",""),
];
fn address(input: &str) -> String { resolve(input,"duckduckgo", "") }
fn resolve(input: &str, engine: &str, custom: &str) -> String {
    let s = input.trim();
    if s.is_empty() || s == "about:blank" { return "about:blank".into(); }
    let candidate = if s.contains("://") { s.to_owned() } else if !s.contains(char::is_whitespace) && (s.contains('.') || s.starts_with("localhost")) { format!("https://{s}") } else { String::new() };
    if let Ok(u) = url::Url::parse(&candidate) {
        if matches!(u.scheme(), "http" | "https") && u.host_str().is_some() { return u.to_string(); }
    }
    if engine=="custom" {
        if let Some((left,right)) = custom.split_once("{query}") {
            let encoded:String=url::form_urlencoded::byte_serialize(s.as_bytes()).collect();
            let candidate=format!("{left}{encoded}{right}");
            if let Ok(u)=url::Url::parse(&candidate) {if u.scheme()=="https"&&u.host_str().is_some()&&u.username().is_empty()&&u.password().is_none(){return u.into();}}
        }
    }
    let (_,_,base,key)=SEARCH_ENGINES.iter().find(|(id,_,_,_)|*id==engine&&*id!="custom").copied().unwrap_or(SEARCH_ENGINES[0]);
    let mut u = url::Url::parse(base).unwrap();
    u.query_pairs_mut().append_pair(key, s);
    u.into()
}
fn rows(db: &Connection, sql: &str, p: i64) -> Result<Value> {
    let mut stmt = db.prepare_cached(sql)?;
    let values = stmt.query_map([p], |r| Ok(json!({"id":r.get::<_,i64>(0)?,"url":r.get::<_,String>(1)?,"title":r.get::<_,String>(2)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(values))
}
fn default_preference(key:&str)->String{ match key {"search"=>"duckduckgo","theme"=>"system","tracking"=>"true","ad_block"=>"true","advanced_block"=>"true","builtin_filters"=>"true","filter_exceptions"=>"","javascript"=>"true","tab_limit"=>"3","https_only"=>"false","toolbar"=>"bottom","passwords"=>"false","download_connections"=>"4","download_limit_kib"=>"0",_=>""}.into() }
fn preference(db:&Connection,p:i64,key:&str)->Result<String>{
    Ok(db.prepare_cached("SELECT value FROM preferences WHERE profile=? AND key=?")?.query_row(params![p,key],|r|r.get(0)).optional()?.unwrap_or_else(||default_preference(key)))
}
fn valid_setting(key:&str,value:&str)->bool {
    match key {
        "search"=>SEARCH_ENGINES.iter().any(|(id,_,_,_)|*id==value),
        "theme"=>matches!(value,"light"|"dark"|"system"),
        "tracking"|"ad_block"|"advanced_block"|"builtin_filters"|"javascript"|"https_only"|"passwords"=>matches!(value,"true"|"false"),
        "filter_exceptions"=>value.len()<=16_384 && value.lines().all(filters::valid_exception),
        "download_connections"=>value.parse::<u8>().is_ok_and(|n|(1..=4).contains(&n)),
        "download_limit_kib"=>value.parse::<u32>().is_ok_and(|n|n<=102400),
        "tab_limit"=>value.parse::<u8>().is_ok_and(|n|(1..=12).contains(&n)),
        "toolbar"=>matches!(value,"top"|"bottom"),
        "homepage"=>value.is_empty() || web_url(value),
        "custom_search"=>value.len()<2048 && value.contains("{query}") && url::Url::parse(&value.replace("{query}","test")).is_ok_and(|u|u.scheme()=="https"&&u.host_str().is_some()&&u.username().is_empty()&&u.password().is_none()),
        _=>customization::valid_preference(key,value)
    }
}
fn web_url(value:&str)->bool {
    value.len()<=8192 && url::Url::parse(value).is_ok_and(|u|matches!(u.scheme(),"http"|"https")&&u.host_str().is_some()&&u.username().is_empty()&&u.password().is_none())
}
fn tabs(db:&Connection,p:i64)->Result<Value>{
    let mut stmt=db.prepare_cached("SELECT t.id,t.url,t.title,COALESCE(m.group_name,''),COALESCE(m.pinned,0) FROM tabs t LEFT JOIN tab_meta m ON m.tab=t.id LEFT JOIN tab_order o ON o.tab=t.id WHERE t.profile=? ORDER BY COALESCE(m.pinned,0) DESC,o.position IS NULL,o.position,t.id")?;
    let values=stmt.query_map([p],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"url":r.get::<_,String>(1)?,"title":r.get::<_,String>(2)?,"group":r.get::<_,String>(3)?,"pinned":r.get::<_,i64>(4)?!=0})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(values))
}
fn all_tabs(db:&Connection)->Result<Value>{
    let mut stmt=db.prepare_cached("SELECT t.id,t.profile,p.name,t.url,t.title,COALESCE(m.group_name,''),COALESCE(m.pinned,0),COALESCE(w.tab=t.id,0) FROM tabs t JOIN profiles p ON p.id=t.profile LEFT JOIN tab_meta m ON m.tab=t.id LEFT JOIN tab_order o ON o.tab=t.id LEFT JOIN workspace_selection w ON w.singleton=1 ORDER BY COALESCE(m.pinned,0) DESC,o.position IS NULL,o.position,t.id")?;
    let values=stmt.query_map([],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"profile":r.get::<_,i64>(1)?,"profile_name":r.get::<_,String>(2)?,"url":r.get::<_,String>(3)?,"title":r.get::<_,String>(4)?,"group":r.get::<_,String>(5)?,"pinned":r.get::<_,bool>(6)?,"active":r.get::<_,bool>(7)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(values))
}
fn select_workspace(db:&Connection,p:i64,id:i64)->Result<bool>{
    let n=db.execute("INSERT INTO active_tabs(profile,tab) SELECT profile,id FROM tabs WHERE profile=? AND id=? ON CONFLICT(profile) DO UPDATE SET tab=excluded.tab",params![p,id])?;
    if n==0{return Ok(false)}
    db.execute("INSERT INTO workspace_selection(singleton,tab) VALUES(1,?) ON CONFLICT(singleton) DO UPDATE SET tab=excluded.tab",[id])?;
    Ok(true)
}
fn download_url(value:&str)->&str{
    if value.len()<=65536&&url::Url::parse(value).is_ok_and(|u|matches!(u.scheme(),"http"|"https")&&u.host_str().is_some()&&u.username().is_empty()&&u.password().is_none()){value}else{""}
}
fn download_text(value:&str)->String{value.chars().filter(|c|!c.is_control()).take(300).collect()}
fn downloads(db:&Connection,p:i64)->Result<Value>{
    let mut stmt=db.prepare_cached("SELECT d.id,d.name,d.path,d.status,d.received,d.total,r.id IS NOT NULL,COALESCE(NULLIF(x.source,''),r.url,''),COALESCE(x.final_url,''),COALESCE(x.mime,''),COALESCE(x.server,''),COALESCE(x.connections,0),COALESCE(x.limit_kib,0) FROM downloads d LEFT JOIN download_resume r ON d.id=r.id LEFT JOIN download_details x ON d.id=x.id WHERE d.profile=? ORDER BY d.id DESC LIMIT 500")?;
    let values=stmt.query_map([p],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?,"path":r.get::<_,String>(2)?,"status":r.get::<_,String>(3)?,"received":r.get::<_,i64>(4)?,"total":r.get::<_,i64>(5)?,"can_resume":r.get::<_,bool>(6)?,"source":r.get::<_,String>(7)?,"final_url":r.get::<_,String>(8)?,"mime":r.get::<_,String>(9)?,"server":r.get::<_,String>(10)?,"connections":r.get::<_,i64>(11)?,"limit_kib":r.get::<_,i64>(12)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(values))
}
// Only a completed record belonging to the selected profile is eligible.
fn completed_download_path(db:&Connection,profile:i64,id:i64,expected:&str)->Result<String>{
    let path=db.query_row("SELECT path FROM downloads WHERE profile=? AND id=? AND status='Completed'",params![profile,id],|r|r.get::<_,String>(0)).optional()?.ok_or("Download is no longer completed")?;
    if path.is_empty()||path!=expected{return Err("Download location changed or is unavailable".into())}
    Ok(path)
}
fn delete_download_file(path:&str)->Result<()>{
    let file=std::path::Path::new(path);
    if !file.is_absolute(){return Err("Invalid local download path".into())}
    match std::fs::symlink_metadata(file){
        Ok(meta) if meta.is_file()=>std::fs::remove_file(file)?,
        Ok(_)=>return Err("Only individual downloaded files can be deleted".into()),
        Err(e) if e.kind()==std::io::ErrorKind::NotFound=>{},
        Err(e)=>return Err(e.into()),
    }
    Ok(())
}
fn dispatch(db: &Connection, v: &Value) -> Result<Value> {
    let op = str_arg(v,"op")?;
    match op {
        "app_lock_status"|"app_lock_details"|"app_lock_verify"|"app_lock_set"|"app_lock_disable"|"app_lock_configure"=>app_lock::dispatch(db,v),
        "search_engines" => Ok(json!(SEARCH_ENGINES.iter().map(|(id,name,_,_)|json!({"id":id,"name":name})).collect::<Vec<_>>())),
        "resolve" => {
            let input=str_arg(v,"input")?;
            if let Some(p)=v["profile"].as_i64() {
                let mut result=resolve(input,&preference(db,p,"search")?,&preference(db,p,"custom_search")?);
                if preference(db,p,"https_only")?=="true" && result.starts_with("http://"){result=result.replacen("http://","https://",1);}
                Ok(json!(result))
            } else {Ok(json!(address(input)))}
        },
        "block_hosts" => Ok(serde_json::from_str(include_str!("../../android/app/src/main/assets/blocker/hosts.json"))?),
        "customization_get"|"customization_save"|"customization_inherit"|"customization_presets"=>customization::dispatch(db,v),
        "download_content_records" => {
            let mut stmt=db.prepare("SELECT id,path FROM downloads WHERE status='Completed' AND path LIKE 'content://media/%'")?;
            let records=stmt.query_map([],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"path":r.get::<_,String>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
            Ok(json!(records))
        },
        "export_workspace" => workspace_backup::export(db,v),
        "preview_workspace" => workspace_backup::preview(v),
        "restore_workspace" => workspace_backup::restore(db,v),
        "all_tabs" => all_tabs(db),
        "reorder_tabs" => {
            // The complete ID permutation is validated in the same SQLite
            // transaction as the order write. Ownership and URLs never change.
            let order=v["ids"].as_array().ok_or("Missing tab order")?;
            let tx=db.unchecked_transaction()?;
            let existing:std::collections::HashSet<i64>={
                let mut query=tx.prepare("SELECT id FROM tabs")?;
                let result=query.query_map([],|r|r.get::<_,i64>(0))?.collect::<rusqlite::Result<_>>()?;
                result
            };
            let mut ids=std::collections::HashSet::new();
            if order.len()!=existing.len(){return Err("Tab list changed; retry reorder".into());}
            for entry in order {
                let id=entry.as_i64().ok_or("Invalid tab ID")?;
                if !existing.contains(&id)||!ids.insert(id){return Err("Invalid or duplicate tab ID".into());}
            }
            tx.execute("DELETE FROM tab_order",[])?;
            {
                let mut insert=tx.prepare("INSERT INTO tab_order(tab,position) VALUES(?,?)")?;
                for (position,entry) in order.iter().enumerate(){insert.execute(params![entry.as_i64().unwrap(),position as i64])?;}
            }
            tx.commit()?;Ok(json!(true))
        },
        "workspace_selection" => {
            let row=db.query_row("SELECT t.profile,t.id FROM workspace_selection w JOIN tabs t ON t.id=w.tab WHERE w.singleton=1",[],|r|Ok(json!({"profile":r.get::<_,i64>(0)?,"id":r.get::<_,i64>(1)?}))).optional()?;
            Ok(row.unwrap_or(json!({"profile":0,"id":0})))
        }
        "profiles" => {
            let mut s = db.prepare("SELECT p.id,p.name FROM profiles p LEFT JOIN profile_order o ON o.profile=p.id ORDER BY o.position IS NULL,o.position,p.id")?;
            let values = s.query_map([], |r| Ok(json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
            Ok(json!(values))
        }
        "reorder_profiles" => {
            let order=v["ids"].as_array().ok_or("Missing profile order")?;
            let tx=db.unchecked_transaction()?;
            let existing:std::collections::HashSet<i64>={
                let mut query=tx.prepare("SELECT id FROM profiles")?;
                let result=query.query_map([],|r|r.get::<_,i64>(0))?.collect::<rusqlite::Result<_>>()?;
                result
            };
            let mut ids=std::collections::HashSet::new();
            if order.len()!=existing.len(){return Err("Profile list changed; retry reorder".into());}
            for entry in order {
                let id=entry.as_i64().ok_or("Invalid profile ID")?;
                if !existing.contains(&id)||!ids.insert(id){return Err("Invalid or duplicate profile ID".into());}
            }
            tx.execute("DELETE FROM profile_order",[])?;
            {
                let mut insert=tx.prepare("INSERT INTO profile_order(profile,position) VALUES(?,?)")?;
                for (position,entry) in order.iter().enumerate(){insert.execute(params![entry.as_i64().unwrap(),position as i64])?;}
            }
            tx.commit()?;Ok(json!(true))
        },
        "create_profile" => {
            let name = str_arg(v,"name")?.trim();
            if name.is_empty() || name.chars().count()>64 { return Err("Profile name must be 1–64 characters".into()); }
            db.execute("INSERT INTO profiles(name) VALUES(?)",[name])?;
            Ok(json!(db.last_insert_rowid()))
        }
        _ => {
            let p = int_arg(v,"profile")?;
            match op {
                "rename_profile" => {
                    let name=str_arg(v,"name")?.trim();
                    if name.is_empty()||name.chars().count()>64{return Err("Invalid name".into());}
                    db.execute("UPDATE profiles SET name=? WHERE id=?",params![name,p])?;Ok(json!(true))
                }
                "delete_profile" => {
                    if db.query_row("SELECT MIN(id) FROM profiles",[],|r|r.get::<_,i64>(0))?==p{return Err("Keep the default profile".into());}
                    db.execute("DELETE FROM profiles WHERE id=?",[p])?;Ok(json!(true))
                }
                "settings" => {
                    let mut result=serde_json::Map::new();
                    for key in ["search","custom_search","theme","tracking","ad_block","advanced_block","builtin_filters","filter_exceptions","javascript","tab_limit","https_only","homepage","toolbar","passwords","download_connections","download_limit_kib"] {
                        result.insert(key.into(),json!(default_preference(key)));
                    }
                    let mut stmt=db.prepare_cached("SELECT key,value FROM preferences WHERE profile=?")?;
                    let rows=stmt.query_map([p],|r|Ok((r.get::<_,String>(0)?,r.get::<_,String>(1)?)))?;
                    for row in rows{let (key,value)=row?;if result.contains_key(&key){result.insert(key,json!(value));}}
                    Ok(Value::Object(result))
                }
                "set_setting" => {
                    let key=str_arg(v,"key")?;let value=str_arg(v,"value")?;
                    if !valid_setting(key,value){return Err("Invalid setting value".into());}
                    db.execute("INSERT INTO preferences(profile,key,value) VALUES(?,?,?) ON CONFLICT(profile,key) DO UPDATE SET value=excluded.value",params![p,key,value])?;
                    Ok(json!(true))
                }
                "tabs" => tabs(db,p),
                "tab_meta" => {
                    let id=int_arg(v,"id")?;let group=str_arg(v,"group")?;
                    if group.chars().count()>48{return Err("Group name too long".into());}
                    let n=db.execute("INSERT INTO tab_meta(tab,group_name,pinned) SELECT id,?,? FROM tabs WHERE profile=? AND id=? ON CONFLICT(tab) DO UPDATE SET group_name=excluded.group_name,pinned=excluded.pinned",params![group,v["pinned"].as_bool().unwrap_or(false),p,id])?;Ok(json!(n!=0))
                }
                "filter_source" => filters::source(db,p),
                "filter_bundle" => filters::bundle(db,p),
                "filter_add_cosmetic" => filters::add_cosmetic(db,p,str_arg(v,"domain")?,str_arg(v,"selector")?),
                "builtin_filter_status" => filters::builtin_status(db),
                "builtin_filter_set" => filters::builtin_set(db,str_arg(v,"url")?,str_arg(v,"body")?),
                "filter_subscriptions" => filters::subscriptions(db,p),
                "filter_subscription_set" => filters::subscription_set(db,p,str_arg(v,"url")?,str_arg(v,"body")?),
                "filter_subscription_remove" => {db.execute("DELETE FROM filter_subscriptions WHERE profile=? AND url=?",params![p,str_arg(v,"url")?])?;Ok(json!(true))}
                "filter_get" => filters::get(db,p),
                "filter_set" => filters::set(db,p,str_arg(v,"rules")?),
                "downloads" => downloads(db,p),
                "download_add" => {
                    let tx=db.unchecked_transaction()?;
                    tx.execute("INSERT INTO downloads(profile,name,path,status,total) VALUES(?,?,?,'In progress',?)",params![p,str_arg(v,"name")?,str_arg(v,"path")?,v["total"].as_i64().unwrap_or(0).max(0)])?;
                    let id=tx.last_insert_rowid();
                    tx.execute("INSERT INTO download_details(id,source,mime,connections,limit_kib) VALUES(?,?,?,?,?)",params![id,download_url(v["source"].as_str().unwrap_or("")),download_text(v["mime"].as_str().unwrap_or("")),v["connections"].as_i64().unwrap_or(0).clamp(0,4),v["limit_kib"].as_i64().unwrap_or(0).clamp(0,102400)])?;
                    tx.commit()?;Ok(json!(id))
                }
                "download_details_set" => {
                    db.execute("INSERT INTO download_details(id,final_url,mime,server) SELECT id,?,?,? FROM downloads WHERE profile=? AND id=? ON CONFLICT(id) DO UPDATE SET final_url=excluded.final_url,mime=excluded.mime,server=excluded.server",params![download_url(v["final_url"].as_str().unwrap_or("")),download_text(v["mime"].as_str().unwrap_or("")),download_text(v["server"].as_str().unwrap_or("")),p,int_arg(v,"id")?])?;
                    Ok(json!(true))
                }
                "download_limits_set" => {
                    db.execute("INSERT INTO download_details(id,connections,limit_kib) SELECT id,?,? FROM downloads WHERE profile=? AND id=? ON CONFLICT(id) DO UPDATE SET connections=excluded.connections,limit_kib=excluded.limit_kib",params![int_arg(v,"connections")?.clamp(0,4),int_arg(v,"limit_kib")?.clamp(0,102400),p,int_arg(v,"id")?])?;
                    Ok(json!(true))
                }
                "download_metadata" => {
                    db.execute("UPDATE downloads SET name=?,path=? WHERE profile=? AND id=? AND status='In progress'",params![str_arg(v,"name")?,str_arg(v,"path")?,p,int_arg(v,"id")?])?;Ok(json!(true))
                }
                "download_update" => {
                    db.execute("UPDATE downloads SET status=?,received=?,total=? WHERE profile=? AND id=?",params![str_arg(v,"status")?,int_arg(v,"received")?.max(0),int_arg(v,"total")?.max(0),p,int_arg(v,"id")?])?;Ok(json!(true))
                }
                "download_resume_set" => {
                    db.execute("INSERT INTO download_resume(id,url,etag,partial) SELECT id,?,?,? FROM downloads WHERE profile=? AND id=? ON CONFLICT(id) DO UPDATE SET url=excluded.url,etag=excluded.etag,partial=excluded.partial",params![str_arg(v,"url")?,str_arg(v,"etag")?,str_arg(v,"partial")?,p,int_arg(v,"id")?])?;Ok(json!(true))
                }
                "download_resume_get" => {
                    let v=db.query_row("SELECT r.url,r.etag,r.partial,d.path,d.total,d.name,COALESCE(x.mime,'') FROM download_resume r JOIN downloads d ON d.id=r.id LEFT JOIN download_details x ON d.id=x.id WHERE d.profile=? AND d.id=?",params![p,int_arg(v,"id")?],|r|Ok(json!({"url":r.get::<_,String>(0)?,"etag":r.get::<_,String>(1)?,"partial":r.get::<_,String>(2)?,"path":r.get::<_,String>(3)?,"total":r.get::<_,i64>(4)?,"name":r.get::<_,String>(5)?,"mime":r.get::<_,String>(6)?}))).optional()?;Ok(json!(v))
                }
                "download_resume_clear" => {db.execute("DELETE FROM download_resume WHERE id IN (SELECT id FROM downloads WHERE profile=? AND id=?)",params![p,int_arg(v,"id")?])?;Ok(json!(true))}
                "download_completed_path" => Ok(json!(completed_download_path(db,p,int_arg(v,"id")?,str_arg(v,"path")?)?)),
                // Android deletes content URIs through the platform first, then clears this exact record.
                "download_remove_completed" => {
                    let id=int_arg(v,"id")?;let path=str_arg(v,"path")?;
                    let n=db.execute("DELETE FROM downloads WHERE profile=? AND id=? AND path=? AND status='Completed'",params![p,id,path])?;
                    Ok(json!(n==1))
                }
                // Desktop removes the actual filesystem file first; failure retains history.
                "download_delete_file" => {
                    let id=int_arg(v,"id")?;let tx=db.unchecked_transaction()?;
                    let path=completed_download_path(&tx,p,id,str_arg(v,"path")?)?;
                    delete_download_file(&path)?;
                    tx.execute("DELETE FROM downloads WHERE profile=? AND id=? AND path=? AND status='Completed'",params![p,id,path])?;
                    tx.commit()?;Ok(json!(true))
                }
                "download_remove" => { db.execute("DELETE FROM downloads WHERE profile=? AND id=?",params![p,int_arg(v,"id")?])?;Ok(json!(true)) }
                "downloads_recover" => { db.execute("UPDATE downloads SET status='Interrupted' WHERE profile=? AND status IN ('In progress','Queued')",[p])?;Ok(json!(true)) }
                "export_backup" => backup::export(db,p,str_arg(v,"password")?),
                "import_backup" => backup::import(db,p,str_arg(v,"backup")?,str_arg(v,"password")?),

                "new_tab" => {
                    let url=v["url"].as_str().unwrap_or("about:blank");
                    if url.is_empty()||url.len()>65536{return Err("Invalid tab URL".into())}
                    let tx=db.unchecked_transaction()?;
                    tx.execute("INSERT INTO tabs(profile,url) VALUES(?,?)",params![p,url])?;
                    let id=tx.last_insert_rowid();
                    if v["activate"].as_bool()==Some(true){select_workspace(&tx,p,id)?;}
                    tx.commit()?;Ok(json!(id))
                }
                "active_tab" => {
                    let id:Option<i64>=db.query_row("SELECT tab FROM active_tabs WHERE profile=?",[p],|r|r.get(0)).optional()?;
                    Ok(json!(id.unwrap_or(0)))
                }
                "select_tab" => {
                    let tx=db.unchecked_transaction()?;
                    let selected=select_workspace(&tx,p,int_arg(v,"id")?)?;
                    tx.commit()?;Ok(json!(selected))
                }
                "clear_tabs" => {db.execute("DELETE FROM tabs WHERE profile=?",[p])?;Ok(json!(true))}
                "close_tab" => { db.execute("DELETE FROM tabs WHERE profile=? AND id=?",params![p,int_arg(v,"id")?])?; Ok(json!(true)) }
                "tab_url_intent" => {
                    let url=str_arg(v,"url")?;
                    if url.is_empty()||url.len()>65536{return Err("Invalid tab URL".into())}
                    let n=db.execute("UPDATE tabs SET url=?,title='' WHERE profile=? AND id=?",params![url,p,int_arg(v,"id")?])?;
                    Ok(json!(n!=0))
                }
                "update_tab" => {
                    let id = int_arg(v,"id")?;
                    let url = str_arg(v,"url")?;
                    let title = str_arg(v,"title")?;
                    let tx=db.unchecked_transaction()?;
                    let exists:bool=tx.query_row("SELECT EXISTS(SELECT 1 FROM tabs WHERE profile=? AND id=?)",params![p,id],|r|r.get(0))?;
                    if !exists{return Ok(json!(false))}
                    tx.execute("UPDATE tabs SET url=?,title=? WHERE profile=? AND id=? AND (url<>? OR title<>?)",params![url,title,p,id,url,title])?;
                    if v["visit"].as_bool()==Some(true) && (url.starts_with("https://") || url.starts_with("http://")) {
                        tx.execute("INSERT INTO history(profile,url,title) VALUES(?,?,?)",params![p,url,title])?;
                    } else if !title.is_empty() {
                        tx.execute("UPDATE history SET title=? WHERE id=(SELECT id FROM history WHERE profile=? AND url=? ORDER BY id DESC LIMIT 1) AND title<>?",params![title,p,url,title])?;
                    }
                    tx.commit()?;Ok(json!(true))
                }
                "history" => rows(db,"SELECT id,url,title FROM history WHERE profile=? ORDER BY id DESC LIMIT 500",p),
                "shortcuts" => customization::ordered_shortcuts(db,p,rows(db,"SELECT id,url,title FROM shortcuts WHERE profile=? ORDER BY id",p)?),
                "shortcut_move" => customization::move_shortcut(db,p,int_arg(v,"id")?,int_arg(v,"direction")?),
                "shortcut_add" => {
                    let title=str_arg(v,"title")?.trim();let url=str_arg(v,"url")?.trim();
                    if title.is_empty()||title.chars().count()>64||!web_url(url){return Err("Enter a name (1–64 characters) and HTTP(S) URL".into())}
                    let tx=db.unchecked_transaction()?;
                    let count:i64=tx.query_row("SELECT count(*) FROM shortcuts WHERE profile=? AND url<>?",params![p,url],|r|r.get(0))?;
                    if count>=24{return Err("Maximum 24 shortcuts per profile".into())}
                    tx.execute("INSERT INTO shortcuts(profile,url,title) VALUES(?,?,?) ON CONFLICT(profile,url) DO UPDATE SET title=excluded.title",params![p,url,title])?;tx.commit()?;Ok(json!(true))
                }
                "shortcut_remove" => {db.execute("DELETE FROM shortcuts WHERE profile=? AND id=?",params![p,int_arg(v,"id")?])?;Ok(json!(true))}
                "bookmarks" => rows(db,"SELECT id,url,title FROM bookmarks WHERE profile=? ORDER BY id DESC",p),
                "bookmark" => { db.execute("INSERT INTO bookmarks(profile,url,title) VALUES(?,?,?) ON CONFLICT(profile,url) DO UPDATE SET title=excluded.title",params![p,str_arg(v,"url")?,str_arg(v,"title")?])?; Ok(json!(true)) }
                "remove_bookmark" => { db.execute("DELETE FROM bookmarks WHERE profile=? AND id=?",params![p,int_arg(v,"id")?])?; Ok(json!(true)) }
                "clear_history" => { db.execute("DELETE FROM history WHERE profile=?",[p])?; Ok(json!(true)) }
                _ => Err(format!("Unknown operation: {op}").into())
            }
        }
    }
}
// Each checked-out connection is exclusively owned by the caller. Limit the
// idle pool; no global database mutex is held while a query or backup runs.
static DB_POOL:std::sync::Mutex<Vec<(String,Connection)>>=std::sync::Mutex::new(Vec::new());
fn call_db(path:&str,v:&Value)->Result<Value>{
    if !std::path::Path::new(path).is_absolute() || !path.ends_with("browser.sqlite"){return dispatch(&open(path)?,v)}
    let cached={
        let mut pool=DB_POOL.lock().unwrap_or_else(|e|e.into_inner());
        pool.iter().rposition(|(name,_)|name==path).map(|index|pool.swap_remove(index).1)
    };
    let db=match cached{Some(db)=>db,None=>open(path)?};
    db.set_prepared_statement_cache_capacity(32);
    let result=dispatch(&db,v);
    if result.is_ok()&&db.is_autocommit(){
        let mut pool=DB_POOL.lock().unwrap_or_else(|e|e.into_inner());
        if pool.len()>=4{pool.remove(0);}
        pool.push((path.to_owned(),db));
    }
    result
}
fn call(path: &str, request: &str) -> String {
    let result = catch_unwind(|| -> Result<Value> {
        let v: Value = serde_json::from_str(request)?;
        if v["op"].as_str().is_some_and(|op|op.starts_with("engine_")) {advanced::dispatch(&v)} else {call_db(path,&v)}
    });
    match result {
        Ok(Ok(v)) => json!({"ok":true,"value":v}).to_string(),
        Ok(Err(e)) => json!({"ok":false,"error":e.to_string()}).to_string(),
        Err(_) => json!({"ok":false,"error":"Internal error"}).to_string()
    }
}
/// Both arguments must point to valid NUL-terminated UTF-8 strings. Free result with browser_free.
#[no_mangle]
pub unsafe extern "C" fn browser_call(path: *const c_char, req: *const c_char) -> *mut c_char {
    if path.is_null() || req.is_null() { return std::ptr::null_mut(); }
    let out = match (CStr::from_ptr(path).to_str(), CStr::from_ptr(req).to_str()) {
        (Ok(p),Ok(r)) => call(p,r), _ => json!({"ok":false,"error":"Invalid UTF-8"}).to_string()
    };
    CString::new(out).unwrap().into_raw()
}
#[no_mangle]
pub unsafe extern "C" fn browser_free(ptr: *mut c_char) {
    if !ptr.is_null() { drop(CString::from_raw(ptr)); }
}
#[cfg(target_os="android")]
mod android {
    use super::call;
    use jni::{JNIEnv, objects::{JObject,JString},sys::jstring};
    #[no_mangle]
    pub extern "system" fn Java_com_mooncell_NativeCore_invoke(mut env: JNIEnv, _: JObject, path: JString, req: JString) -> jstring {
        let p: String = match env.get_string(&path) { Ok(s)=>s.into(),Err(_)=>return std::ptr::null_mut() };
        let r: String = match env.get_string(&req) { Ok(s)=>s.into(),Err(_)=>return std::ptr::null_mut() };
        env.new_string(call(&p,&r)).map(|s|s.into_raw()).unwrap_or(std::ptr::null_mut())
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn urls() {
        assert_eq!(address("example.com"),"https://example.com/");
        assert!(address("hello world").contains("q=hello+world"));
        assert!(address("javascript:alert(1)").starts_with("https://duckduckgo.com/"));
    }
    #[test] fn every_search_engine_encodes_queries_and_validates(){
        for (id,_,base,key) in SEARCH_ENGINES.iter().copied().filter(|e|e.0!="custom") {
            assert!(valid_setting("search",id));
            let u=url::Url::parse(&resolve("a b & c",id,"")).unwrap();
            assert_eq!(u.host_str(),url::Url::parse(base).unwrap().host_str());
            assert!(u.query_pairs().any(|(k,v)|k==key&&v=="a b & c"));
        }
        assert!(!valid_setting("search","unknown"));
        assert_eq!(resolve("https://example.com","yahoo",""),"https://example.com/");
    }
    #[test] fn start_page_shortcuts_are_profile_local(){
        let db=open(":memory:").unwrap();
        let other=dispatch(&db,&json!({"op":"create_profile","name":"Work"})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"shortcut_add","profile":1,"url":"https://example.org","title":"Example"})).unwrap(),true);
        assert!(dispatch(&db,&json!({"op":"shortcut_add","profile":1,"url":"javascript:alert(1)","title":"Bad"})).is_err());
        let list=dispatch(&db,&json!({"op":"shortcuts","profile":1})).unwrap();
        let id=&list[0]["id"];
        assert_eq!(list[0]["title"],"Example");
        assert_eq!(dispatch(&db,&json!({"op":"shortcuts","profile":other})).unwrap(),json!([]));
        dispatch(&db,&json!({"op":"shortcut_remove","profile":other,"id":id})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"shortcuts","profile":1})).unwrap().as_array().unwrap().len(),1);
        dispatch(&db,&json!({"op":"shortcut_add","profile":1,"url":"https://example.org","title":"Updated"})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"shortcuts","profile":1})).unwrap()[0]["title"],"Updated");
        dispatch(&db,&json!({"op":"shortcut_remove","profile":1,"id":id})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"shortcuts","profile":1})).unwrap(),json!([]));
    }
    #[test] fn global_workspace_survives_reopen(){
        let path=std::env::temp_dir().join(format!("browser-workspace-{}-{}.sqlite",std::process::id(),rand::random::<u64>()));
        let work;
        let first;
        let second;
        {
            let db=open(path.to_str().unwrap()).unwrap();
            work=dispatch(&db,&json!({"op":"create_profile","name":"Work"})).unwrap().as_i64().unwrap();
            first=dispatch(&db,&json!({"op":"new_tab","profile":1,"url":"https://example.org/","activate":true})).unwrap();
            second=dispatch(&db,&json!({"op":"new_tab","profile":work,"url":"https://example.com/","activate":true})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"select_tab","profile":1,"id":second})).unwrap(),false);
        }
        {
            let db=open(path.to_str().unwrap()).unwrap();
            let all=dispatch(&db,&json!({"op":"all_tabs"})).unwrap();
            assert_eq!(all.as_array().unwrap().len(),2);
            assert_eq!(all[1]["profile_name"],"Work");
            assert_eq!(dispatch(&db,&json!({"op":"workspace_selection"})).unwrap(),json!({"profile":work,"id":second}));
            dispatch(&db,&json!({"op":"select_tab","profile":1,"id":first})).unwrap();
            dispatch(&db,&json!({"op":"close_tab","profile":work,"id":second})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"all_tabs"})).unwrap().as_array().unwrap().len(),1);
        }
        let _=std::fs::remove_file(path);
    }
    #[test] fn tab_order_persists_and_preserves_ownership(){
        let path=std::env::temp_dir().join(format!("mooncell-order-{}-{}.sqlite",std::process::id(),rand::random::<u64>()));
        let (a,b,c,p);
        {
            let db=open(path.to_str().unwrap()).unwrap();
            p=dispatch(&db,&json!({"op":"create_profile","name":"Reorder"})).unwrap();
            a=dispatch(&db,&json!({"op":"new_tab","profile":1})).unwrap();
            b=dispatch(&db,&json!({"op":"new_tab","profile":p})).unwrap();
            c=dispatch(&db,&json!({"op":"new_tab","profile":1,"activate":true})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"reorder_tabs","ids":[c,b,a]})).unwrap(),true);
            assert!(dispatch(&db,&json!({"op":"reorder_tabs","ids":[c,c,a]})).is_err());
            assert!(dispatch(&db,&json!({"op":"reorder_tabs","ids":[b,a]})).is_err());
        }
        {
            let db=open(path.to_str().unwrap()).unwrap();
            let all=dispatch(&db,&json!({"op":"all_tabs"})).unwrap();
            assert_eq!(all[0]["id"],c);assert_eq!(all[1]["id"],b);assert_eq!(all[1]["profile"],p);assert_eq!(all[2]["id"],a);
            let own=dispatch(&db,&json!({"op":"tabs","profile":1})).unwrap();
            assert_eq!(own[0]["id"],c);assert_eq!(own[1]["id"],a);
            assert_eq!(dispatch(&db,&json!({"op":"workspace_selection"})).unwrap()["id"],c);
            let d=dispatch(&db,&json!({"op":"new_tab","profile":1})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"all_tabs"})).unwrap()[3]["id"],d);
            dispatch(&db,&json!({"op":"tab_meta","profile":1,"id":a,"group":"","pinned":true})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"all_tabs"})).unwrap()[0]["id"],a);
            dispatch(&db,&json!({"op":"close_tab","profile":p,"id":b})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"all_tabs"})).unwrap().as_array().unwrap().len(),3);
        }
        let _=std::fs::remove_file(path);
    }
    #[test] fn profile_order_persists_without_changing_identity() {
        let path=std::env::temp_dir().join(format!("mooncell-profiles-{}-{}.sqlite",std::process::id(),rand::random::<u64>()));
        let (work,other);
        {
            let db=open(path.to_str().unwrap()).unwrap();
            work=dispatch(&db,&json!({"op":"create_profile","name":"Work"})).unwrap();
            other=dispatch(&db,&json!({"op":"create_profile","name":"Other"})).unwrap();
            dispatch(&db,&json!({"op":"new_tab","profile":work,"url":"https://example.org","activate":true})).unwrap();
            dispatch(&db,&json!({"op":"reorder_profiles","ids":[other,work,1]})).unwrap();
            assert!(dispatch(&db,&json!({"op":"reorder_profiles","ids":[work,work,1]})).is_err());
            assert!(dispatch(&db,&json!({"op":"reorder_profiles","ids":[work,1]})).is_err());
            assert!(dispatch(&db,&json!({"op":"reorder_profiles","ids":[work,999,1]})).is_err());
            assert!(dispatch(&db,&json!({"op":"delete_profile","profile":1})).is_err());
        }
        {
            let db=open(path.to_str().unwrap()).unwrap();
            let profiles=dispatch(&db,&json!({"op":"profiles"})).unwrap();
            assert_eq!(profiles[0]["id"],other);assert_eq!(profiles[1]["id"],work);assert_eq!(profiles[2]["id"],1);
            assert_eq!(dispatch(&db,&json!({"op":"workspace_selection"})).unwrap()["profile"],work);
            let new=dispatch(&db,&json!({"op":"create_profile","name":"New"})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"profiles"})).unwrap()[3]["id"],new);
            dispatch(&db,&json!({"op":"rename_profile","profile":work,"name":"Renamed"})).unwrap();
            dispatch(&db,&json!({"op":"delete_profile","profile":other})).unwrap();
            assert_eq!(dispatch(&db,&json!({"op":"profiles"})).unwrap()[0]["name"],"Renamed");
        }
        let _=std::fs::remove_file(path);
    }
    #[test] fn v3_migration_preserves_workspace_and_adds_app_lock(){
        let path=std::env::temp_dir().join(format!("mooncell-v3-{}.sqlite",rand::random::<u64>()));
        let filename=path.to_str().unwrap();
        {let db=open(filename).unwrap();db.execute_batch("INSERT INTO tabs(profile,url,title) VALUES(1,'https://example.org/','Saved'); DROP TABLE app_lock; DROP INDEX history_profile_url; PRAGMA user_version=3;").unwrap();}
        {let db=open(filename).unwrap();assert_eq!(tabs(&db,1).unwrap()[0]["title"],"Saved");assert_eq!(app_lock::dispatch(&db,&json!({"op":"app_lock_status"})).unwrap(),false);}
        let _=std::fs::remove_file(path);
    }
    #[test] fn permanent_download_deletion_is_scoped_and_keeps_failed_records(){
        let db=open(":memory:").unwrap();
        let root=std::env::temp_dir().join(format!("mooncell-delete-{}",rand::random::<u64>()));
        std::fs::create_dir_all(&root).unwrap();
        let file=root.join("download.txt");let sibling=root.join("unrelated.txt");
        std::fs::write(&file,b"download").unwrap();std::fs::write(&sibling,b"keep").unwrap();
        let path=file.to_str().unwrap();
        db.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')",[]).unwrap();
        db.execute("INSERT INTO downloads(profile,name,path,status) VALUES(1,'download.txt',?,'Completed')",[path]).unwrap();
        let id=db.last_insert_rowid();
        let request=|profile,path:&str|json!({"op":"download_delete_file","profile":profile,"id":id,"path":path});
        assert!(dispatch(&db,&request(2,path)).is_err());
        assert!(dispatch(&db,&request(1,sibling.to_str().unwrap())).is_err());
        assert!(file.exists()&&sibling.exists());
        db.execute("UPDATE downloads SET status='In progress' WHERE id=?",[id]).unwrap();
        assert!(dispatch(&db,&request(1,path)).is_err());assert!(file.exists());
        db.execute("UPDATE downloads SET status='Completed' WHERE id=?",[id]).unwrap();
        assert_eq!(dispatch(&db,&request(1,path)).unwrap(),true);
        assert!(!file.exists()&&sibling.exists());
        assert_eq!(db.query_row("SELECT COUNT(*) FROM downloads WHERE id=?",[id],|r|r.get::<_,i64>(0)).unwrap(),0);
        db.execute("INSERT INTO downloads(profile,name,path,status) VALUES(1,'folder',?,'Completed')",[root.to_str().unwrap()]).unwrap();
        let dir_id=db.last_insert_rowid();
        assert!(dispatch(&db,&json!({"op":"download_delete_file","profile":1,"id":dir_id,"path":root.to_str().unwrap()})).is_err());
        assert!(sibling.exists());
        assert_eq!(db.query_row("SELECT COUNT(*) FROM downloads WHERE id=?",[dir_id],|r|r.get::<_,i64>(0)).unwrap(),1);
        std::fs::remove_dir_all(root).unwrap();
    }
    #[test] fn download_details_are_profile_scoped_and_v4_migration_is_additive(){
        let path=std::env::temp_dir().join(format!("mooncell-v4-download-{}.sqlite",rand::random::<u64>()));
        let filename=path.to_str().unwrap();
        {let db=open(filename).unwrap();db.execute_batch("INSERT INTO downloads(profile,name,path,status,total) VALUES(1,'old.zip','/old.zip','Completed',42); DROP TABLE download_details; PRAGMA user_version=4;").unwrap();}
        {
            let db=open(filename).unwrap();assert_eq!(downloads(&db,1).unwrap()[0]["name"],"old.zip");
            let owner=dispatch(&db,&json!({"op":"create_profile","name":"Work"})).unwrap().as_i64().unwrap();
            let id=dispatch(&db,&json!({"op":"download_add","profile":owner,"name":"file.zip","path":"/test","source":"https://example.org/a?token=fixture","total":100,"connections":3,"limit_kib":256})).unwrap().as_i64().unwrap();
            dispatch(&db,&json!({"op":"download_details_set","profile":1,"id":id,"final_url":"https://wrong.example/","mime":"text/plain"})).unwrap();
            assert_eq!(downloads(&db,owner).unwrap()[0]["final_url"],"");
            dispatch(&db,&json!({"op":"download_details_set","profile":owner,"id":id,"final_url":"https://cdn.example.org/b","mime":"application/zip","server":"fixture"})).unwrap();
            assert_eq!(downloads(&db,owner).unwrap()[0]["final_url"],"https://cdn.example.org/b");
            assert_eq!(downloads(&db,1).unwrap().as_array().unwrap().len(),1);
            assert!(valid_setting("download_connections","4")&&!valid_setting("download_connections","5"));
            assert!(valid_setting("download_limit_kib","1024")&&!valid_setting("download_limit_kib","-1"));
            let backup=workspace_backup::export(&db,&json!({"password":"test-download-password"})).unwrap();
            let fresh=open(":memory:").unwrap();
            workspace_backup::restore(&fresh,&json!({"password":"test-download-password","backup":backup})).unwrap();
            let work=dispatch(&fresh,&json!({"op":"profiles"})).unwrap().as_array().unwrap().iter().find(|x|x["name"]=="Work").unwrap()["id"].as_i64().unwrap();
            let saved=downloads(&fresh,work).unwrap();
            assert_eq!(saved[0]["source"],"https://example.org/a?token=fixture");assert_eq!(saved[0]["limit_kib"],256);
            dispatch(&db,&json!({"op":"download_remove","profile":owner,"id":id})).unwrap();
            assert_eq!(db.query_row("SELECT count(*) FROM download_details WHERE id=?",[id],|r|r.get::<_,i64>(0)).unwrap(),0);
        }
        let _=std::fs::remove_file(path);
    }
    #[test] fn startup_migrates_v0_v1_v2_databases_without_losing_profiles_or_tabs(){
        for old_version in [0,1,2] {
            let path=std::env::temp_dir().join(format!("mooncell-schema-{}-{}.sqlite",std::process::id(),rand::random::<u64>()));
            let filename=path.to_str().unwrap();
            {
                let old=Connection::open(filename).unwrap();
                old.execute_batch("CREATE TABLE profiles(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL UNIQUE);
                    CREATE TABLE tabs(id INTEGER PRIMARY KEY AUTOINCREMENT,profile INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,url TEXT NOT NULL,title TEXT NOT NULL DEFAULT '');
                    CREATE TABLE active_tabs(profile INTEGER PRIMARY KEY REFERENCES profiles(id) ON DELETE CASCADE,tab INTEGER NOT NULL REFERENCES tabs(id) ON DELETE CASCADE);
                    INSERT INTO profiles(id,name) VALUES(1,'Personal'),(2,'Work');
                    INSERT INTO tabs(id,profile,url,title) VALUES(10,2,'https://example.org/','Saved');
                    INSERT INTO active_tabs(profile,tab) VALUES(2,10);").unwrap();
                if old_version==0 {
                    old.execute_batch("CREATE TABLE sync_state(dummy TEXT); CREATE TABLE sync_pending(dummy TEXT);").unwrap();
                }
                old.pragma_update(None,"user_version",old_version).unwrap();
            }
            {
                let db=open(filename).unwrap();
                assert_eq!(db.pragma_query_value(None,"user_version",|r|r.get::<_,i64>(0)).unwrap(),6);
                assert_eq!(db.query_row("SELECT COUNT(*) FROM profiles",[],|r|r.get::<_,i64>(0)).unwrap(),2);
                assert_eq!(db.query_row("SELECT name FROM profiles WHERE id=2",[],|r|r.get::<_,String>(0)).unwrap(),"Work");
                assert_eq!(db.query_row("SELECT title FROM tabs WHERE id=10 AND profile=2",[],|r|r.get::<_,String>(0)).unwrap(),"Saved");
                assert_eq!(db.query_row("SELECT COUNT(*) FROM sqlite_master WHERE name IN ('sync_state','sync_pending')",[],|r|r.get::<_,i64>(0)).unwrap(),0);
                assert_eq!(dispatch(&db,&json!({"op":"select_tab","profile":2,"id":10})).unwrap(),true);
            }
            {
                let db=open(filename).unwrap();
                assert_eq!(dispatch(&db,&json!({"op":"workspace_selection"})).unwrap(),json!({"profile":2,"id":10}));
                assert_eq!(db.query_row("SELECT COUNT(*) FROM profiles",[],|r|r.get::<_,i64>(0)).unwrap(),2);
            }
            let _=std::fs::remove_file(path);
        }
    }
    #[test] fn profile_isolation() {
        let db=open(":memory:").unwrap();
        let p=dispatch(&db,&json!({"op":"create_profile","name":"Work"})).unwrap();
        let t=dispatch(&db,&json!({"op":"new_tab","profile":1})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"tabs","profile":p})).unwrap(),json!([]));
        assert_eq!(dispatch(&db,&json!({"op":"update_tab","profile":p,"id":t,"url":"https://example.com","title":"x","visit":true})).unwrap(),json!(false));
        assert_eq!(dispatch(&db,&json!({"op":"history","profile":p})).unwrap(),json!([]));
        dispatch(&db,&json!({"op":"bookmark","profile":1,"url":"https://example.com","title":"Example"})).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"bookmarks","profile":p})).unwrap(),json!([]));
        assert_eq!(dispatch(&db,&json!({"op":"bookmarks","profile":1})).unwrap().as_array().unwrap().len(),1);
    }
}
