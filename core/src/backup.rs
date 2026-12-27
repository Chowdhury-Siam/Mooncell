use super::{Result,web_url,valid_setting};
use aes_gcm::{Aes256Gcm, KeyInit, Nonce, aead::{Aead,Payload}};
use base64::{Engine as _,engine::general_purpose::STANDARD};
use pbkdf2::pbkdf2_hmac;
use rand::{rngs::OsRng,RngCore};
use rusqlite::{Connection,params};
use serde_json::{Value,json};
use sha2::Sha256;
use zeroize::Zeroizing;
const MAGIC:&str="NativeBrowserBackup/1";
const ITER:u32=600_000;
const MAX:usize=16*1024*1024;
fn cipher(password:&str,salt:&[u8])->Result<Aes256Gcm>{
    if password.chars().count()<8{return Err("Use a password of at least eight characters".into());}
    let mut key=Zeroizing::new([0u8;32]);
    pbkdf2_hmac::<Sha256>(password.as_bytes(),salt,ITER,&mut *key);
    Ok(Aes256Gcm::new_from_slice(&*key).map_err(|_|"Cannot create cipher")?)
}
fn data(db:&Connection,p:i64,table:&str)->Result<Vec<Value>>{
    let sql=match table {"tabs"=>"SELECT url,title FROM tabs WHERE profile=?","bookmarks"=>"SELECT url,title FROM bookmarks WHERE profile=?",_=>return Err("Invalid backup table".into())};
    let mut stmt=db.prepare(sql)?;
    let rows=stmt.query_map([p],|r|Ok(json!({"url":r.get::<_,String>(0)?,"title":r.get::<_,String>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(rows.into_iter().filter(|r|web_url(r["url"].as_str().unwrap_or(""))).collect())
}
pub(super) fn export(db:&Connection,p:i64,password:&str)->Result<Value>{
    let mut stmt=db.prepare("SELECT key,value FROM preferences WHERE profile=?")?;
    let prefs=stmt.query_map([p],|r|Ok(json!({"key":r.get::<_,String>(0)?,"value":r.get::<_,String>(1)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(encrypt(&json!({"tabs":data(db,p,"tabs")?,"bookmarks":data(db,p,"bookmarks")?,"settings":prefs}),password)?))
}
pub(super) fn encrypt(value:&Value,password:&str)->Result<String>{
    encrypt_format(value,password,MAGIC,MAX)
}
pub(super) fn encrypt_format(value:&Value,password:&str,magic:&str,max:usize)->Result<String>{
    let bytes=Zeroizing::new(serde_json::to_vec(value)?);
    if bytes.len()>max{return Err("Backup too large".into());}
    let mut salt=[0u8;16];let mut nonce=[0u8;12];OsRng.fill_bytes(&mut salt);OsRng.fill_bytes(&mut nonce);
    let ct=cipher(password,&salt)?.encrypt(Nonce::from_slice(&nonce),Payload{msg:&bytes,aad:magic.as_bytes()}).map_err(|_|"Backup encryption failed")?;
    Ok(json!({"format":magic,"salt":STANDARD.encode(salt),"nonce":STANDARD.encode(nonce),"data":STANDARD.encode(ct)}).to_string())
}
pub(super) fn decrypt(backup:&str,password:&str)->Result<Value>{
    decrypt_format(backup,password,MAGIC,MAX)
}
pub(super) fn decrypt_format(backup:&str,password:&str,magic:&str,max:usize)->Result<Value>{
    if backup.len()>max*2{return Err("Backup too large".into());}
    let env:Value=serde_json::from_str(backup)?;
    if env["format"]!=magic{return Err("Unsupported backup format".into());}
    let decode=|key:&str|->Result<Vec<u8>>{Ok(STANDARD.decode(env[key].as_str().ok_or("Missing backup field")?)?)};
    let salt=decode("salt")?;let nonce=decode("nonce")?;let ct=decode("data")?;
    if salt.len()!=16||nonce.len()!=12||ct.len()>max+16{return Err("Invalid backup".into());}
    let plain=Zeroizing::new(cipher(password,&salt)?.decrypt(Nonce::from_slice(&nonce),Payload{msg:&ct,aad:magic.as_bytes()}).map_err(|_|"Wrong password or damaged backup")?);
    Ok(serde_json::from_slice(&plain)?)
}
pub(super) fn import(db:&Connection,p:i64,backup:&str,password:&str)->Result<Value>{
    let data=decrypt(backup,password)?;
    let tx=db.unchecked_transaction()?;
    let mut count=0;
    for item in data["bookmarks"].as_array().ok_or("Missing bookmarks")? {
        let url=item["url"].as_str().ok_or("Invalid URL")?;let title=item["title"].as_str().unwrap_or("");
        if web_url(url){count+=tx.execute("INSERT OR IGNORE INTO bookmarks(profile,url,title) VALUES(?,?,?)",params![p,url,title])?;}
    }
    for item in data["tabs"].as_array().ok_or("Missing tabs")? {
        let url=item["url"].as_str().ok_or("Invalid URL")?;let title=item["title"].as_str().unwrap_or("");
        if web_url(url){count+=tx.execute("INSERT INTO tabs(profile,url,title) SELECT ?,?,? WHERE NOT EXISTS(SELECT 1 FROM tabs WHERE profile=? AND url=?)",params![p,url,title,p,url])?;}
    }
    for item in data["settings"].as_array().ok_or("Missing settings")? {
        let key=item["key"].as_str().unwrap_or("");let value=item["value"].as_str().unwrap_or("");
        if valid_setting(key,value){tx.execute("INSERT INTO preferences(profile,key,value) VALUES(?,?,?) ON CONFLICT(profile,key) DO UPDATE SET value=excluded.value",params![p,key,value])?;}
    }
    tx.commit()?;Ok(json!(count))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn roundtrip_and_tamper(){
        let db=super::super::open(":memory:").unwrap();
        db.execute("INSERT INTO bookmarks(profile,url,title) VALUES(1,'https://example.org/','Example')",[]).unwrap();
        db.execute("INSERT INTO profiles(id,name) VALUES(2,'Other')",[]).unwrap();
        let b=export(&db,1,"test-password-123").unwrap();
        assert!(import(&db,2,b.as_str().unwrap(),"wrong-password").is_err());
        assert_eq!(import(&db,2,b.as_str().unwrap(),"test-password-123").unwrap(),json!(1));
    }
}
