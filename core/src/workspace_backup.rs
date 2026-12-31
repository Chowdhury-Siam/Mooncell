// Portable, authenticated workspace snapshot. All imported database rows are
// inserted in a single transaction, with new identities and remapped references.
use super::{backup, Result, str_arg, valid_setting, web_url};
use base64::{Engine as _, engine::general_purpose::STANDARD};
use rusqlite::{Connection, params, types::ValueRef};
use serde_json::{json, Value};
use std::{collections::{HashMap, HashSet}, fs, io::Write, path::PathBuf};
const MAGIC: &str = "MooncellWorkspaceBackup/2";
const MAX: usize = 32 * 1024 * 1024;
const FILE_MAX: usize = 12 * 1024 * 1024;
const SECTIONS: &[&str] = &["tabs","bookmarks","history","shortcuts","settings","filters","downloads","files","cookies","logins","site_preferences"];
const TABLES: &[(&str, &str, &str)] = &[
    ("tabs","tabs","SELECT id,profile,url,title FROM tabs ORDER BY id"),
    ("tabs","tab_meta","SELECT tab,group_name,pinned FROM tab_meta"),
    ("tabs","tab_order","SELECT t.id,ROW_NUMBER() OVER (ORDER BY COALESCE(m.pinned,0) DESC,o.position IS NULL,o.position,t.id)-1 FROM tabs t LEFT JOIN tab_meta m ON m.tab=t.id LEFT JOIN tab_order o ON o.tab=t.id"),
    ("tabs","active_tabs","SELECT profile,tab FROM active_tabs"),
    ("tabs","workspace_selection","SELECT tab FROM workspace_selection"),
    ("bookmarks","bookmarks","SELECT profile,url,title FROM bookmarks ORDER BY id"),
    ("history","history","SELECT profile,url,title,visited FROM history ORDER BY id"),
    ("shortcuts","shortcuts","SELECT profile,url,title FROM shortcuts ORDER BY id"),
    ("settings","preferences","SELECT profile,key,value FROM preferences"),
    ("filters","filter_lists","SELECT profile,rules FROM filter_lists"),
    ("filters","filter_subscriptions","SELECT profile,url,body,updated FROM filter_subscriptions"),
    ("downloads","downloads","SELECT d.id,d.profile,d.name,d.status,d.received,d.total,COALESCE(x.source,''),COALESCE(x.final_url,''),COALESCE(x.mime,''),COALESCE(x.server,''),COALESCE(x.connections,0),COALESCE(x.limit_kib,0) FROM downloads d LEFT JOIN download_details x ON d.id=x.id ORDER BY d.id"),
];
fn rows(db:&Connection,sql:&str)->Result<Value>{
    let mut stmt=db.prepare(sql)?;
    let n=stmt.column_count();
    let rows=stmt.query_map([],|r|{
        let mut vals=Vec::with_capacity(n);
        for i in 0..n {vals.push(match r.get_ref(i)?{
            ValueRef::Integer(x)=>json!(x), ValueRef::Text(x)=>json!(String::from_utf8_lossy(x)),
            ValueRef::Null=>Value::Null,_=>return Err(rusqlite::Error::InvalidQuery)
        });} Ok(vals)
    })?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(rows))
}
fn selection(req:&Value)->Result<HashSet<String>>{
    let set:HashSet<String>=match req.get("sections"){
        Some(v)=>v.as_array().ok_or("Invalid sections")?.iter().map(|x|x.as_str().unwrap_or("").to_owned()).collect(),
        None=>SECTIONS.iter().filter(|&&s|s!="files"&&s!="cookies"&&s!="logins"&&s!="site_preferences").map(|s|s.to_string()).collect()
    };
    if set.iter().any(|s|!SECTIONS.contains(&s.as_str())){return Err("Unknown backup section".into())}
    if set.contains("files")&&!set.contains("downloads"){return Err("Include download history to include files".into())} Ok(set)
}
fn arr<'a>(v:&'a Value,k:&str)->Result<&'a Vec<Value>>{Ok(v[k].as_array().ok_or("Missing backup section")?)}
fn num(v:&Value,i:usize)->Result<i64>{Ok(v[i].as_i64().ok_or("Invalid numeric field")?)}
fn string(v:&Value,i:usize)->Result<&str>{Ok(v[i].as_str().ok_or("Invalid text field")?)}
fn mapped(m:&HashMap<i64,i64>,v:&Value,i:usize)->Result<i64>{Ok(*m.get(&num(v,i)?).ok_or("Invalid backup reference")?)}
fn portable_url(value:&str)->bool{
    value.len()<=65536 && url::Url::parse(value).is_ok_and(|u|matches!(u.scheme(),"http"|"https")&&u.host_str().is_some()&&u.username().is_empty()&&u.password().is_none())
}
fn snapshot(db:&Connection,req:&Value)->Result<Value>{
    let selected=selection(req)?;
    let tx=db.unchecked_transaction()?;
    let mut v=json!({"kind":MAGIC,"sections":SECTIONS.iter().filter(|s|selected.contains(**s)).collect::<Vec<_>>(),"profiles":rows(&tx,"SELECT p.id,p.name FROM profiles p LEFT JOIN profile_order o ON o.profile=p.id ORDER BY o.position IS NULL,o.position,p.id")?});
    for &(section,table,sql) in TABLES {if selected.contains(section){v[table]=rows(&tx,sql)?;}}
    if selected.contains("files"){
        let mut stmt=tx.prepare("SELECT id,path FROM downloads WHERE status='Completed'")?;
        let records=stmt.query_map([],|r|Ok((r.get::<_,i64>(0)?,r.get::<_,String>(1)?)))?.collect::<rusqlite::Result<Vec<_>>>()?;
        let mut found=Vec::new();let mut used=0;let mut missing=0;
        let supplemental=req.get("download_content_files").and_then(Value::as_array);
        let content:HashMap<i64,&str>=supplemental.into_iter().flatten().filter_map(|row|Some((row[0].as_i64()?,row[1].as_str()?))).collect();
        for (id,path) in records {
            if path.starts_with("content://media/"){
                if let Some(encoded)=content.get(&id){
                    let data=STANDARD.decode(encoded)?;
                    used+=data.len();if used>FILE_MAX{return Err("Downloaded files exceed the backup limit".into())}
                    found.push(json!([id,encoded]));
                }else{missing+=1;}
                continue
            }
            let Ok(meta)=fs::symlink_metadata(&path) else {missing+=1;continue};
            if !meta.is_file(){missing+=1;continue}
            if meta.len()>((FILE_MAX-used) as u64){return Err("Downloaded files exceed the 12 MiB portable-file limit; deselect files".into())}
            use std::io::Read;
            let mut data=Vec::new();fs::File::open(&path)?.take((FILE_MAX-used+1) as u64).read_to_end(&mut data)?;
            used+=data.len();if used>FILE_MAX{return Err("Downloaded files exceed the backup limit".into())}
            found.push(json!([id,STANDARD.encode(data)]));
        }
        v["files"]=json!(found);v["missing_files"]=json!(missing);
    }
    for section in ["cookies","logins","site_preferences"]{if selected.contains(section){v[section]=req.get(section).cloned().unwrap_or(json!([]));}}
    tx.commit()?;validate(&v)?;Ok(v)
}
fn validate(v:&Value)->Result<HashSet<String>>{
    if v["kind"]!=MAGIC{return Err("Unsupported workspace backup".into())}
    let s=selection(v)?;
    let profiles=arr(v,"profiles")?;
    if profiles.is_empty(){return Err("Backup has no profiles".into())}
    let mut ids=HashSet::new();let mut names=HashSet::new();
    for p in profiles{let name=string(p,1)?;if num(p,0)?<=0||!ids.insert(num(p,0)?)||name.trim().is_empty()||name.chars().count()>64||!names.insert(name){return Err("Invalid or duplicate profile".into())}}
    for &(section,table,_) in TABLES{if s.contains(section){arr(v,table)?;}}
    if s.contains("files"){arr(v,"files")?;}
    for section in ["cookies","logins","site_preferences"]{if s.contains(section){let mut seen=HashSet::new();for c in arr(v,section)?{
        if !ids.contains(&num(c,0)?)||!seen.insert(num(c,0)?)||!c[1].is_array(){return Err("Invalid supplemental profile data".into())}
    }}}
    Ok(s)
}
pub(super) fn export(db:&Connection,req:&Value)->Result<Value>{Ok(json!(backup::encrypt_format(&snapshot(db,req)?,str_arg(req,"password")?,MAGIC,MAX)?))}
fn read(req:&Value)->Result<Value>{backup::decrypt_format(str_arg(req,"backup")?,str_arg(req,"password")?,MAGIC,MAX)}
pub(super) fn preview(req:&Value)->Result<Value>{
    let v=read(req)?;let selected=validate(&v)?;
    // Validate row types, ownership, references and constraints against an
    // isolated in-memory database before displaying a confirmation.
    let check=super::open(":memory:")?;
    let dry_sections=selected.iter().filter(|s|!matches!(s.as_str(),"files"|"cookies"|"logins"|"site_preferences")).cloned().collect::<Vec<_>>();
    restore_snapshot(&check,&v,&json!({"sections":dry_sections}),&mut vec![])?;
    if selected.contains("files"){
        let download_ids=arr(&v,"downloads")?.iter().map(|r|num(r,0)).collect::<Result<HashSet<_>>>()?;
        let mut seen=HashSet::new();let mut bytes=0;
        for r in arr(&v,"files")?{let id=num(r,0)?;if !download_ids.contains(&id)||!seen.insert(id){return Err("Invalid file reference".into())}
            bytes+=STANDARD.decode(string(r,1)?)?.len();if bytes>FILE_MAX{return Err("Downloaded files exceed restore limit".into())}
        }
    }
    let mut counts=json!({});
    for &(section,table,_) in TABLES {if selected.contains(section){counts[table]=json!(arr(&v,table)?.len());}}
    let files=v["files"].as_array().map_or(0,Vec::len);
    let cookies=v["cookies"].as_array().map_or(0,|a|a.iter().map(|r|r[1].as_array().map_or(0,Vec::len)).sum::<usize>());
    let logins=v["logins"].as_array().map_or(0,|a|a.iter().map(|r|r[1].as_array().map_or(0,Vec::len)).sum::<usize>());
    let site_preferences=v["site_preferences"].as_array().map_or(0,|a|a.iter().map(|r|r[1].as_array().map_or(0,Vec::len)).sum::<usize>());
    Ok(json!({"logins":logins,"site_preferences":site_preferences,"sections":v["sections"],"profiles":arr(&v,"profiles")?.iter().map(|p|p[1].clone()).collect::<Vec<_>>(),"counts":counts,"files":files,"missing_files":v["missing_files"].as_u64().unwrap_or(0),"cookies":cookies}))
}
fn restore_snapshot(db:&Connection,v:&Value,req:&Value,created:&mut Vec<PathBuf>)->Result<Value>{
    let available=validate(v)?;
    let selected=selection(req)?;let has=|s:&str|selected.contains(s)&&available.contains(s);
    let tx=db.unchecked_transaction()?;
    // Always create new database and engine identities, even after a reinstall.
    // Remove the empty factory placeholder after success only if it has no saved data.
    let mut profiles=HashMap::new();let mut tabs=HashMap::new();let mut owners=HashMap::new();let mut downloads=HashMap::new();
    let fresh:bool=tx.query_row("SELECT (SELECT COUNT(*) FROM profiles)=1 AND EXISTS(SELECT 1 FROM profiles WHERE id=1 AND name='Personal') AND NOT EXISTS(SELECT 1 FROM tabs WHERE url!='about:blank') AND NOT EXISTS(SELECT 1 FROM history) AND NOT EXISTS(SELECT 1 FROM bookmarks) AND NOT EXISTS(SELECT 1 FROM preferences) AND NOT EXISTS(SELECT 1 FROM shortcuts) AND NOT EXISTS(SELECT 1 FROM downloads) AND NOT EXISTS(SELECT 1 FROM filter_lists) AND NOT EXISTS(SELECT 1 FROM filter_subscriptions) AND NOT EXISTS(SELECT 1 FROM tab_meta WHERE pinned!=0 OR group_name!='')",[],|r|r.get(0))?;
    // Do not recycle profile 1's engine identity. Platform must explicitly opt in
    // to removing the pristine placeholder only after a known fresh installation.
    let remove_placeholder=fresh&&req["replace_empty"].as_bool().unwrap_or(false);
    if remove_placeholder{tx.execute("DELETE FROM profiles WHERE id=1",[])?;}
    // Keep existing profiles first on merge, then append the imported visual order.
    // Allocate imported identities in old ID order to preserve the protected default.
    let existing=rows(&tx,"SELECT p.id FROM profiles p LEFT JOIN profile_order o ON o.profile=p.id ORDER BY o.position IS NULL,o.position,p.id")?;
    let mut incoming=arr(v,"profiles")?.iter().collect::<Vec<_>>();
    incoming.sort_by_key(|p|p[0].as_i64().unwrap_or_default());
    for p in incoming{
        let name=string(p,1)?;let mut unique=name.to_string();let mut i=1;
        while tx.query_row("SELECT EXISTS(SELECT 1 FROM profiles WHERE name=?)",[&unique],|r|r.get::<_,bool>(0))?{
            let suffix=format!(" (restored {i})");unique=format!("{}{}",name.chars().take(64-suffix.chars().count()).collect::<String>(),suffix);i+=1;
        }
        tx.execute("INSERT INTO profiles(name) VALUES(?)",[unique])?;
        profiles.insert(num(p,0)?,tx.last_insert_rowid());
    }
    tx.execute("DELETE FROM profile_order",[])?;
    let mut position=0i64;
    for row in existing.as_array().ok_or("Invalid existing profiles")?{
        tx.execute("INSERT INTO profile_order(profile,position) VALUES(?,?)",params![num(row,0)?,position])?;position+=1;
    }
    for row in arr(v,"profiles")?{
        tx.execute("INSERT INTO profile_order(profile,position) VALUES(?,?)",params![mapped(&profiles,row,0)?,position])?;position+=1;
    }
    if has("tabs"){
        // Materialize the existing visual order before adding imported tabs.
        let order=rows(&tx,"SELECT t.id,ROW_NUMBER() OVER (ORDER BY COALESCE(m.pinned,0) DESC,o.position IS NULL,o.position,t.id)-1 FROM tabs t LEFT JOIN tab_meta m ON m.tab=t.id LEFT JOIN tab_order o ON o.tab=t.id")?;
        for r in order.as_array().ok_or("Invalid existing order")?{tx.execute("INSERT INTO tab_order(tab,position) VALUES(?,?) ON CONFLICT(tab) DO UPDATE SET position=excluded.position",params![num(r,0)?,num(r,1)?])?;}
        for r in arr(v,"tabs")?{
            let p=mapped(&profiles,r,1)?;let url=string(r,2)?;
            if url!="about:blank"&&!portable_url(url){return Err("Unsafe tab URL in backup".into())}
            tx.execute("INSERT INTO tabs(profile,url,title) VALUES(?,?,?)",params![p,url,string(r,3)?])?;
            let old=num(r,0)?;if tabs.insert(old,tx.last_insert_rowid()).is_some(){return Err("Duplicate tab".into())}owners.insert(old,num(r,1)?);
        }
        let offset:i64=tx.query_row("SELECT COALESCE(MAX(position),-1)+1 FROM tab_order",[],|r|r.get(0))?;
        for r in arr(v,"tab_order")?{let position=num(r,1)?;if position<0{return Err("Invalid tab order".into())}tx.execute("INSERT INTO tab_order(tab,position) VALUES(?,?)",params![mapped(&tabs,r,0)?,offset.checked_add(position).ok_or("Tab order overflow")?])?;}
        for r in arr(v,"tab_meta")?{let pin=num(r,2)?;if !(0..=1).contains(&pin){return Err("Invalid pinned state".into())}tx.execute("INSERT INTO tab_meta(tab,group_name,pinned) VALUES(?,?,?)",params![mapped(&tabs,r,0)?,string(r,1)?,pin])?;}
        for r in arr(v,"active_tabs")?{
            if owners.get(&num(r,1)?)!=Some(&num(r,0)?){return Err("Active tab belongs to another profile".into())}
            tx.execute("INSERT INTO active_tabs(profile,tab) VALUES(?,?)",params![mapped(&profiles,r,0)?,mapped(&tabs,r,1)?])?;
        }
        for r in arr(v,"workspace_selection")?{tx.execute("INSERT INTO workspace_selection(singleton,tab) VALUES(1,?) ON CONFLICT(singleton) DO UPDATE SET tab=excluded.tab",[mapped(&tabs,r,0)?])?;}
    }
    for (section,table) in [("bookmarks","bookmarks"),("history","history"),("shortcuts","shortcuts")]{
        if !has(section){continue}for r in arr(v,table)?{let p=mapped(&profiles,r,0)?;let url=string(r,1)?;if !portable_url(url){return Err("Unsafe saved URL".into())}
            match table{
                "bookmarks"=>tx.execute("INSERT INTO bookmarks(profile,url,title) VALUES(?,?,?)",params![p,url,string(r,2)?])?,
                "history"=>tx.execute("INSERT INTO history(profile,url,title,visited) VALUES(?,?,?,?)",params![p,url,string(r,2)?,num(r,3)?])?,
                _=>tx.execute("INSERT INTO shortcuts(profile,url,title) VALUES(?,?,?)",params![p,url,string(r,2)?])?,
            };
        }
    }
    if has("settings"){for r in arr(v,"preferences")?{let key=string(r,1)?;let val=string(r,2)?;if !valid_setting(key,val){return Err("Unsupported setting in backup".into())}tx.execute("INSERT INTO preferences(profile,key,value) VALUES(?,?,?)",params![mapped(&profiles,r,0)?,key,val])?;}}
    // A merge must not overwrite the destination's global chrome configuration.
    // Materialize the imported global style into inherited imported profiles.
    if has("settings")&&!remove_placeholder{
        let preferences=arr(v,"preferences")?;
        let source_global=preferences.iter().find(|r|r[1]=="ui_global").and_then(|r|r[2].as_str());
        if let Some(global)=source_global {
            for (&old,&new) in &profiles {
                let independent=preferences.iter().any(|r|r[0].as_i64()==Some(old)&&r[1]=="ui_inherit"&&r[2]=="false");
                if !independent{
                    tx.execute("INSERT INTO preferences(profile,key,value) VALUES(?,'ui_profile',?) ON CONFLICT(profile,key) DO UPDATE SET value=excluded.value",params![new,global])?;
                    tx.execute("INSERT INTO preferences(profile,key,value) VALUES(?,'ui_inherit','false') ON CONFLICT(profile,key) DO UPDATE SET value=excluded.value",[new])?;
                }
                tx.execute("DELETE FROM preferences WHERE profile=? AND key='ui_global'",[new])?;
            }
        }
    }
    if has("filters"){for r in arr(v,"filter_lists")?{tx.execute("INSERT INTO filter_lists(profile,rules) VALUES(?,?)",params![mapped(&profiles,r,0)?,string(r,1)?])?;}
        for r in arr(v,"filter_subscriptions")?{let url=string(r,1)?;let body=string(r,2)?;if !web_url(url)||!url.starts_with("https://")||body.len()>2*1024*1024{return Err("Invalid filter subscription".into())}tx.execute("INSERT INTO filter_subscriptions(profile,url,body,updated) VALUES(?,?,?,?)",params![mapped(&profiles,r,0)?,url,body,num(r,3)?])?;}
    }
    if has("downloads"){for r in arr(v,"downloads")?{
        let previous=string(r,3)?;let status=if previous=="Completed"{"Completed (file not restored)"}else if previous=="In progress"||previous=="Paused"||previous=="Queued"{"Interrupted"}else{previous};
        tx.execute("INSERT INTO downloads(profile,name,path,status,received,total) VALUES(?,?, '',?,?,?)",params![mapped(&profiles,r,1)?,string(r,2)?,status,num(r,4)?,num(r,5)?])?;
        let id=tx.last_insert_rowid();
        if downloads.insert(num(r,0)?,id).is_some(){return Err("Duplicate download".into())}
        // Older backup rows end at total; the added columns are optional.
        if r.as_array().is_some_and(|a|a.len()>6){
            if r.as_array().unwrap().len()!=12{return Err("Invalid download details".into())}
            let source=string(r,6)?;let final_url=string(r,7)?;
            if (!source.is_empty()&&!portable_url(source))||(!final_url.is_empty()&&!portable_url(final_url)){return Err("Unsafe download URL".into())}
            tx.execute("INSERT INTO download_details(id,source,final_url,mime,server,connections,limit_kib) VALUES(?,?,?,?,?,?,?)",params![id,source,final_url,super::download_text(string(r,8)?),super::download_text(string(r,9)?),num(r,10)?.clamp(0,4),num(r,11)?.clamp(0,102400)])?;
        }
    }}
    if has("files")&&has("downloads"){
        let root=PathBuf::from(str_arg(req,"download_root")?);fs::create_dir_all(&root)?;
        let mut used=0;let mut seen=HashSet::new();
        for r in arr(v,"files")?{
            let id=mapped(&downloads,r,0)?;if !seen.insert(id){return Err("Duplicate file".into())}
            let bytes=STANDARD.decode(string(r,1)?)?;used+=bytes.len();if used>FILE_MAX{return Err("Downloaded files exceed restore limit".into())}
            let name:String=tx.query_row("SELECT name FROM downloads WHERE id=?",[id],|r|r.get(0))?;
            let safe:String=name.chars().map(|c|if c.is_ascii_alphanumeric()||matches!(c,'.'|'_'|'-'){c}else{'_'}).take(100).collect();
            let path=root.join(format!("restored-{:016x}-{}",rand::random::<u64>(),safe));
            let mut file=fs::OpenOptions::new().create_new(true).write(true).open(&path)?;created.push(path.clone());file.write_all(&bytes)?;file.sync_all()?;
            tx.execute("UPDATE downloads SET path=?,status='Completed',received=?,total=? WHERE id=?",params![path.to_string_lossy(),bytes.len() as i64,bytes.len() as i64,id])?;
        }
    }
    let supplemental=|section:&str|->Result<Vec<Value>>{let mut values=Vec::new();if has(section){for c in arr(v,section)?{values.push(json!([mapped(&profiles,c,0)?,c[1]]));}}Ok(values)};
    let cookies=supplemental("cookies")?;let logins=supplemental("logins")?;let site_preferences=supplemental("site_preferences")?;
    let first=mapped(&profiles,&arr(v,"profiles")?[0],0)?;
    let active=if has("tabs"){arr(v,"workspace_selection")?.first().map(|r|mapped(&tabs,r,0)).transpose()?}else{None};
    let active_profile=if let Some(tab)=active {tx.query_row("SELECT profile FROM tabs WHERE id=?",[tab],|r|r.get::<_,i64>(0))?}else{first};
    tx.commit()?;Ok(json!({"profiles":profiles.len(),"active_profile":active_profile,"active_tab":active,"cookies":cookies,"logins":logins,"site_preferences":site_preferences,"files":created.len()}))
}
pub(super) fn restore(db:&Connection,req:&Value)->Result<Value>{
    let v=read(req)?;let mut created=Vec::new();let result=restore_snapshot(db,&v,req,&mut created);
    if result.is_err(){for p in created{let _=fs::remove_file(p);}}result
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test] fn encrypted_workspace_preview_and_wrong_password(){
        let db=super::super::open(":memory:").unwrap();
        db.execute("INSERT INTO bookmarks(profile,url,title) VALUES(1,'https://example.org/','Private title')",[]).unwrap();
        let archive=export(&db,&json!({"password":"workspace-passphrase"})).unwrap();
        assert!(!archive.as_str().unwrap().contains("Private title"));
        let valid=json!({"password":"workspace-passphrase","backup":archive});
        let summary=preview(&valid).unwrap();assert_eq!(summary["counts"]["bookmarks"],1);
        let mut bad=valid.clone();bad["password"]=json!("wrong-passphrase");assert!(preview(&bad).is_err());
        let dest=super::super::open(":memory:").unwrap();assert!(restore(&dest,&bad).is_err());
        assert_eq!(dest.query_row("SELECT COUNT(*) FROM bookmarks",[],|r|r.get::<_,i64>(0)).unwrap(),0);
    }
    #[test] fn selective_files_and_factory_replacement(){
        let base=std::env::temp_dir().join(format!("mooncell-backup-test-{:016x}",rand::random::<u64>()));
        fs::create_dir_all(&base).unwrap();let input=base.join("source.bin");fs::write(&input,b"test file").unwrap();
        let src=super::super::open(":memory:").unwrap();
        src.execute("UPDATE profiles SET name='My profile' WHERE id=1",[]).unwrap();
        src.execute("INSERT INTO downloads(profile,name,path,status,received,total) VALUES(1,'../../unsafe.bin',?,'Completed',9,9)",[input.to_string_lossy().as_ref()]).unwrap();
        src.execute("INSERT INTO bookmarks(profile,url,title) VALUES(1,'https://example.org/','Example')",[]).unwrap();
        let req=json!({"sections":["downloads","files"],"replace_empty":true,"download_root":base.join("restored")});
        let snap=snapshot(&src,&req).unwrap();
        let db_path=base.join("target.sqlite");let dst=super::super::open(db_path.to_str().unwrap()).unwrap();
        let mut created=vec![];let result=restore_snapshot(&dst,&snap,&req,&mut created).unwrap();
        assert_eq!(result["files"],1);assert_eq!(fs::read(&created[0]).unwrap(),b"test file");
        assert!(created[0].starts_with(base.join("restored")));
        assert_eq!(dst.query_row("SELECT COUNT(*) FROM bookmarks",[],|r|r.get::<_,i64>(0)).unwrap(),0);
        drop(dst);let dst=super::super::open(db_path.to_str().unwrap()).unwrap();
        assert_eq!(dst.query_row("SELECT COUNT(*) FROM profiles",[],|r|r.get::<_,i64>(0)).unwrap(),1);
        assert_eq!(dst.query_row("SELECT name FROM profiles",[],|r|r.get::<_,String>(0)).unwrap(),"My profile");
        drop(dst);fs::remove_dir_all(base).unwrap();
    }
    #[test] fn android_content_downloads_are_portable(){
        let src=super::super::open(":memory:").unwrap();
        src.execute("INSERT INTO downloads(profile,name,path,status,received,total) VALUES(1,'test.txt','content://media/external_primary/downloads/42','Completed',3,3)",[]).unwrap();
        let id=src.last_insert_rowid();
        let encoded=STANDARD.encode(b"abc");
        let req=json!({"sections":["downloads","files"],"download_content_files":[[id,encoded]]});
        let snap=snapshot(&src,&req).unwrap();
        assert_eq!(snap["files"][0][0],id);
        assert_eq!(snap["files"][0][1],STANDARD.encode(b"abc"));
        assert_eq!(snap["missing_files"],0);
        let missing=snapshot(&src,&json!({"sections":["downloads","files"]})).unwrap();
        assert_eq!(missing["missing_files"],1);
    }
    #[test] fn profile_order_roundtrip(){
        let src=super::super::open(":memory:").unwrap();
        src.execute_batch("INSERT INTO profiles(id,name) VALUES(2,'Work'),(3,'School'); INSERT INTO profile_order VALUES(3,0),(1,1),(2,2);").unwrap();
        let snap=snapshot(&src,&json!({})).unwrap();
        let dst=super::super::open(":memory:").unwrap();
        restore_snapshot(&dst,&snap,&json!({"replace_empty":true}),&mut vec![]).unwrap();
        let names=rows(&dst,"SELECT p.name FROM profiles p LEFT JOIN profile_order o ON o.profile=p.id ORDER BY o.position IS NULL,o.position,p.id").unwrap();
        assert_eq!(names,json!([["School"],["Personal"],["Work"]]));
        assert_eq!(dst.query_row("SELECT name FROM profiles ORDER BY id LIMIT 1",[],|r|r.get::<_,String>(0)).unwrap(),"Personal");
    }
    #[test] fn customization_roundtrip(){
        let src=super::super::open(":memory:").unwrap();
        src.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')",[]).unwrap();
        super::super::dispatch(&src,&json!({"op":"customization_save","profile":1,"scope":"global","values":{"theme":"amoled","toolbar_position":"bottom"}})).unwrap();
        super::super::dispatch(&src,&json!({"op":"customization_save","profile":2,"scope":"profile","values":{"theme":"light","overview":"list"}})).unwrap();
        super::super::dispatch(&src,&json!({"op":"customization_presets","profile":2,"presets":{"Daily":{"theme":"dark"}}})).unwrap();
        let snap=snapshot(&src,&json!({})).unwrap();
        for fresh in [true,false]{
            let dst=super::super::open(":memory:").unwrap();
            restore_snapshot(&dst,&snap,&json!({"replace_empty":fresh}),&mut vec![]).unwrap();
            let work:i64=dst.query_row("SELECT id FROM profiles WHERE name='Work'",[],|r|r.get(0)).unwrap();
            let personal:i64=dst.query_row("SELECT id FROM profiles WHERE name=?",[if fresh{"Personal"}else{"Personal (restored 1)"}],|r|r.get(0)).unwrap();
            let data=super::super::dispatch(&dst,&json!({"op":"customization_get","profile":work})).unwrap();
            assert_eq!(data["effective"]["overview"],"list");assert_eq!(data["presets"]["Daily"]["theme"],"dark");
            let restored=super::super::dispatch(&dst,&json!({"op":"customization_get","profile":personal})).unwrap();
            assert_eq!(restored["effective"]["theme"],"amoled");assert_eq!(restored["effective"]["toolbar_position"],"bottom");
        }
    }
    #[test] fn roundtrip_isolation_and_rollback(){
        let src=super::super::open(":memory:").unwrap();
        src.execute_batch("INSERT INTO profiles(id,name) VALUES(2,'Work'); INSERT INTO tabs(id,profile,url,title) VALUES(10,1,'https://example.com/','One'),(20,2,'https://example.org/','Two'); INSERT INTO tab_order VALUES(20,0),(10,1); INSERT INTO tab_meta VALUES(20,'Group',1); INSERT INTO active_tabs VALUES(1,10),(2,20); INSERT INTO workspace_selection VALUES(1,20); INSERT INTO history(profile,url,title,visited) VALUES(2,'https://example.org/','Two',123); INSERT INTO preferences VALUES(2,'theme','dark');").unwrap();
        let snap=snapshot(&src,&json!({})).unwrap();let dst=super::super::open(":memory:").unwrap();
        let result=restore_snapshot(&dst,&snap,&json!({}),&mut vec![]).unwrap();
        assert_eq!(result["profiles"],2); let p=result["active_profile"].as_i64().unwrap();assert_ne!(p,2);
        assert_eq!(dst.query_row("SELECT name FROM profiles WHERE id=?",[p],|r|r.get::<_,String>(0)).unwrap(),"Work");
        assert_eq!(dst.query_row("SELECT visited FROM history WHERE profile=?",[p],|r|r.get::<_,i64>(0)).unwrap(),123);
        assert_eq!(super::super::all_tabs(&dst).unwrap()[0]["url"],"https://example.org/");
        let mut invalid=snap.clone();invalid["active_tabs"][0][1]=json!(20);
        assert!(restore_snapshot(&dst,&invalid,&json!({}),&mut vec![]).is_err());
        assert_eq!(dst.query_row("SELECT COUNT(*) FROM profiles",[],|r|r.get::<_,i64>(0)).unwrap(),3);
    }
}
