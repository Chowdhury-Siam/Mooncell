use super::{Result, str_arg, int_arg};
use serde_json::{json, Value, Map};
use rusqlite::{Connection, OptionalExtension, params};
use base64::{Engine as _, engine::general_purpose::STANDARD};
use std::collections::HashSet;

const GLOBAL: &str = "ui_global";
const LOCAL: &str = "ui_profile";
const INHERIT: &str = "ui_inherit";
const PRESETS: &str = "ui_presets";
const SHORTCUTS: &str = "ui_shortcut_order";
const MAX: usize = 400_000;
fn schema() -> Value { serde_json::from_str(include_str!("customization_schema.json")).expect("static customization schema") }
fn defaults() -> Map<String,Value> {
    schema().as_array().unwrap().iter().map(|f|(f["key"].as_str().unwrap().to_string(),f["default"].clone())).collect()
}
fn valid_field(f:&Value, v:&str)->bool {
    match f["kind"].as_str().unwrap_or("") {
        "choice" => f["choices"].as_array().unwrap().iter().any(|x|x.as_str()==Some(v)),
        "toggle" => matches!(v,"true"|"false"),
        "number" => v.parse::<i64>().is_ok_and(|n|n>=f["min"].as_i64().unwrap()&&n<=f["max"].as_i64().unwrap()),
        "color" => v.is_empty() || (v.len()==7&&v.starts_with('#')&&v[1..].bytes().all(|b|b.is_ascii_hexdigit())),
        "text" => v.chars().count()<=f["limit"].as_u64().unwrap() as usize && !v.chars().any(char::is_control),
        "key" => v.len()==1&&v.as_bytes()[0].is_ascii_uppercase(),
        "order" => {
            if f["key"]=="toolbar_buttons"&&v=="default" { return true; }
            let mut seen=HashSet::new();
            let allowed=f["choices"].as_array().unwrap();
            if !v.is_empty() && !v.split(',').all(|a|allowed.iter().any(|x|x.as_str()==Some(a))&&seen.insert(a)){return false}
            f["required"].as_array().unwrap().iter().all(|r|seen.contains(r.as_str().unwrap()))
        },
        "image" => v.is_empty() || (v.len()<=350_000 && STANDARD.decode(v).is_ok_and(|b|b.len()<=256*1024 && (b.starts_with(&[0xff,0xd8,0xff])||b.starts_with(b"\x89PNG\r\n\x1a\n")))),
        _=>false
    }
}
fn normalized(v:&Value)->Result<Value>{
    let map=v.as_object().ok_or("Customization must be an object")?;
    if v.to_string().len()>MAX{return Err("Customization exceeds size limit".into())}
    let fields=schema(); let fields=fields.as_array().unwrap();
    let mut result=defaults();
    for (key,value) in map {
        let field=fields.iter().find(|x|x["key"].as_str()==Some(key.as_str())).ok_or("Unknown customization field")?;
        let raw=value.as_str().ok_or("Customization values must be strings")?;
        let migrated;
        let raw=if key=="menu_actions"{migrated=raw.split(',').filter(|a|!matches!(*a,"extensions"|"backup"|"remote"|"subscriptions")).collect::<Vec<_>>().join(",");migrated.as_str()}else{raw};
        if !valid_field(field,raw){return Err(format!("Invalid customization: {key}").into())}
        result.insert(key.clone(),json!(raw));
    }
    let keys=["key_address","key_tab","key_close","key_reload"];
    let mut assigned=HashSet::new();
    if keys.iter().any(|k|!assigned.insert(result[*k].as_str().unwrap())) {return Err("Keyboard shortcuts must be different".into())}
    Ok(Value::Object(result))
}
fn valid_name(v:&str)->bool{!v.trim().is_empty()&&v.chars().count()<=48&&!v.chars().any(char::is_control)}
fn valid_presets(v:&Value)->bool{
    v.to_string().len()<=2_000_000&&v.as_object().is_some_and(|m|m.len()<=8&&m.iter().all(|(k,v)|valid_name(k)&&normalized(v).is_ok()))
}
pub(super) fn valid_preference(key:&str,value:&str)->bool{
    match key {
        INHERIT=>matches!(value,"true"|"false"),
        GLOBAL|LOCAL=>value.len()<=MAX&&serde_json::from_str::<Value>(value).is_ok_and(|v|normalized(&v).is_ok()),
        PRESETS=>value.len()<=2_000_000&&serde_json::from_str::<Value>(value).is_ok_and(|v|valid_presets(&v)),
        SHORTCUTS=>value.len()<=220_000&&serde_json::from_str::<Vec<String>>(value).is_ok_and(|a|a.len()<=24&&a.iter().all(|v|super::web_url(v))&&a.iter().collect::<HashSet<_>>().len()==a.len()),
        _=>false
    }
}
fn read(db:&Connection,p:i64,key:&str)->Result<Option<String>>{
    Ok(db.query_row("SELECT value FROM preferences WHERE profile=? AND key=?",params![p,key],|r|r.get(0)).optional()?)
}
fn store(db:&Connection,p:i64,key:&str,value:&str)->Result<()>{
    if !valid_preference(key,value){return Err("Invalid customization value".into())}
    db.execute("INSERT INTO preferences(profile,key,value) VALUES(?,?,?) ON CONFLICT(profile,key) DO UPDATE SET value=excluded.value",params![p,key,value])?;
    Ok(())
}
fn values(db:&Connection,p:i64,key:&str)->Result<Value>{
    match read(db,p,key)?{Some(v)=>normalized(&serde_json::from_str(&v)?),None=>Ok(Value::Object(defaults()))}
}
fn global_owner(db:&Connection)->Result<i64>{Ok(db.query_row("SELECT MIN(id) FROM profiles",[],|r|r.get(0))?)}
fn get(db:&Connection,p:i64)->Result<Value>{
    let owner=global_owner(db)?;
    let global=values(db,owner,GLOBAL)?;
    let inherit=read(db,p,INHERIT)?.as_deref()!=Some("false");
    let local=if read(db,p,LOCAL)?.is_some(){values(db,p,LOCAL)?}else{global.clone()};
    let effective=if inherit{global.clone()}else{local.clone()};
    let mut presets=read(db,p,PRESETS)?.map(|v|serde_json::from_str::<Value>(&v)).transpose()?.unwrap_or(json!({}));
    if let Some(map)=presets.as_object_mut(){for value in map.values_mut(){*value=normalized(value)?;}}
    let mut identities=Map::new();
    let mut stmt=db.prepare("SELECT id FROM profiles ORDER BY id")?;
    for id in stmt.query_map([],|r|r.get::<_,i64>(0))? {
        let id=id?;
        let style=if id==p{effective.clone()}else if read(db,id,INHERIT)?.as_deref()==Some("false"){values(db,id,LOCAL)?}else{global.clone()};
        identities.insert(id.to_string(),json!({"icon":style["profile_icon"],"accent":style["profile_accent"]}));
    }
    Ok(json!({"schema":schema(),"global":global,"local":local,"effective":effective,"inherit":inherit,"presets":presets,"identities":identities}))
}
pub(super) fn dispatch(db:&Connection,v:&Value)->Result<Value>{
    let p=int_arg(v,"profile")?;
    let exists:bool=db.query_row("SELECT EXISTS(SELECT 1 FROM profiles WHERE id=?)",[p],|r|r.get(0))?;
    if !exists{return Err("Profile not found".into())}
    match str_arg(v,"op")? {
        "customization_get"=>get(db,p),
        "customization_save"=>{
            let tx=db.unchecked_transaction()?;
            let data=normalized(&v["values"])?;
            match str_arg(v,"scope")?{
                "global"=>store(&tx,global_owner(&tx)?,GLOBAL,&data.to_string())?,
                "profile"=>{store(&tx,p,LOCAL,&data.to_string())?;store(&tx,p,INHERIT,"false")?;},
                _=>return Err("Unknown customization scope".into())
            }
            tx.commit()?;get(db,p)
        }
        "customization_inherit"=>{
            let inherit=v["inherit"].as_bool().ok_or("Missing inheritance flag")?;
            let tx=db.unchecked_transaction()?;
            if !inherit&&read(&tx,p,LOCAL)?.is_none(){let global=values(&tx,global_owner(&tx)?,GLOBAL)?;store(&tx,p,LOCAL,&global.to_string())?;}
            store(&tx,p,INHERIT,if inherit{"true"}else{"false"})?;tx.commit()?;get(db,p)
        }
        "customization_presets"=>{store(db,p,PRESETS,&v["presets"].to_string())?;get(db,p)}
        _=>Err("Unknown customization operation".into())
    }
}
pub(super) fn ordered_shortcuts(db:&Connection,p:i64,mut rows:Value)->Result<Value>{
    let order=read(db,p,SHORTCUTS)?.and_then(|v|serde_json::from_str::<Vec<String>>(&v).ok()).unwrap_or_default();
    if let Some(a)=rows.as_array_mut(){a.sort_by_key(|r|order.iter().position(|u|Some(u.as_str())==r["url"].as_str()).unwrap_or(usize::MAX));}
    Ok(rows)
}
pub(super) fn move_shortcut(db:&Connection,p:i64,id:i64,direction:i64)->Result<Value>{
    if !matches!(direction,-1|1){return Err("Invalid shortcut direction".into())}
    let rows=ordered_shortcuts(db,p,super::rows(db,"SELECT id,url,title FROM shortcuts WHERE profile=? ORDER BY id",p)?)?;
    let a=rows.as_array().unwrap();
    let index=a.iter().position(|r|r["id"].as_i64()==Some(id)).ok_or("Shortcut not found")?;
    let target=index as i64+direction;
    if target<0||target>=a.len() as i64{return Ok(json!(false))}
    let mut urls:Vec<&str>=a.iter().map(|r|r["url"].as_str().unwrap()).collect();urls.swap(index,target as usize);
    store(db,p,SHORTCUTS,&json!(urls).to_string())?;Ok(json!(true))
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test] fn isolation_and_validation(){
        let db=super::super::open(":memory:").unwrap();
        db.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')",[]).unwrap();
        dispatch(&db,&json!({"op":"customization_save","profile":1,"scope":"global","values":{"theme":"amoled"}})).unwrap();
        assert_eq!(get(&db,2).unwrap()["effective"]["theme"],"amoled");
        dispatch(&db,&json!({"op":"customization_save","profile":2,"scope":"profile","values":{"theme":"light"}})).unwrap();
        assert_eq!(get(&db,2).unwrap()["effective"]["theme"],"light");
        assert_eq!(get(&db,1).unwrap()["effective"]["theme"],"amoled");
        assert!(normalized(&json!({"toolbar_buttons":"home"})).is_err());
        assert!(normalized(&json!({"key_tab":"L"})).is_err());
        assert!(normalized(&json!({"wallpaper":"invalid"})).is_err());
        dispatch(&db,&json!({"op":"customization_inherit","profile":2,"inherit":true})).unwrap();
        assert_eq!(get(&db,2).unwrap()["effective"]["theme"],"amoled");
    }
}


#[cfg(test)]
mod organized_menu_tests {
    use super::*;
    #[test]
    fn legacy_menu_order_migrates_without_losing_other_customizations() {
        let old=json!({"menu_actions":"new_tab,extensions,backup,tab_meta,remote,subscriptions,settings,lock","font":"110"});
        let migrated=normalized(&old).unwrap();
        assert_eq!(migrated["menu_actions"],"new_tab,tab_meta,settings,lock");
        assert_eq!(migrated["font"],"110");
        assert!(valid_preference(GLOBAL,&old.to_string()));
    }
}
