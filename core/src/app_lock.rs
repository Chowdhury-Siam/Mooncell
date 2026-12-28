// Device-local application access control. Never included in workspace backups.
use super::{Result, str_arg};
use rusqlite::{Connection, OptionalExtension, params};
use serde_json::{Value,json};
use rand::{rngs::OsRng,RngCore};
use sha2::Sha256;
use pbkdf2::pbkdf2_hmac;
const ROUNDS:u32=600_000;
fn now()->i64{std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default().as_secs() as i64}
fn digest(password:&str,salt:&[u8])->[u8;32]{let mut out=[0;32];pbkdf2_hmac::<Sha256>(password.as_bytes(),salt,ROUNDS,&mut out);out}
fn check(db:&Connection,password:&str)->Result<bool>{
    let row=db.query_row("SELECT salt,digest,failures,retry_after FROM app_lock WHERE singleton=1",[],|r|Ok((r.get::<_,Vec<u8>>(0)?,r.get::<_,Vec<u8>>(1)?,r.get::<_,i64>(2)?,r.get::<_,i64>(3)?))).optional()?;
    let Some((salt,expected,failures,retry))=row else{return Ok(true)};
    if retry>now(){return Err("Too many attempts. Wait before trying again.".into())}
    if password.len()>512{return Ok(false)}
    let actual=digest(password,&salt);
    let accepted=expected.len()==32&&actual.iter().zip(expected.iter()).fold(0u8,|diff,(a,b)|diff|(*a^*b))==0;
    if accepted{if failures!=0{db.execute("UPDATE app_lock SET failures=0,retry_after=0 WHERE singleton=1",[])?;}}
    else{
        let failures=failures.saturating_add(1);
        let delay=if failures>=5{30i64.saturating_mul(1i64<<((failures-5).min(5) as u32))}else{0};
        db.execute("UPDATE app_lock SET failures=?,retry_after=? WHERE singleton=1",params![failures,now()+delay])?;
    }
    Ok(accepted)
}
pub(super) fn dispatch(db:&Connection,req:&Value)->Result<Value>{
    match str_arg(req,"op")?{
        "app_lock_status"=>Ok(json!(db.query_row("SELECT EXISTS(SELECT 1 FROM app_lock WHERE singleton=1)",[],|r|r.get::<_,bool>(0))?)),
        "app_lock_verify"|"app_lock_disable"|"app_lock_set"=>{
            // Serialize credential changes and attempts across the native clients.
            let tx=rusqlite::Transaction::new_unchecked(db,rusqlite::TransactionBehavior::Immediate)?;
            let operation=str_arg(req,"op")?;
            let password=if operation=="app_lock_verify"{str_arg(req,"password")?}else{req["current"].as_str().unwrap_or("")};
            if operation=="app_lock_set"{
                let new=str_arg(req,"password")?;
                if new.chars().count()<6||new.len()>512{return Err("Use at least 6 characters (maximum 512 bytes).".into())}
            }
            if !check(&tx,password)?{tx.commit()?;return Ok(json!(false))}
            if operation=="app_lock_set"{
                let mut salt=[0u8;16];OsRng.fill_bytes(&mut salt);
                let hash=digest(str_arg(req,"password")?,&salt);
                tx.execute("INSERT INTO app_lock(singleton,salt,digest,failures,retry_after) VALUES(1,?,?,0,0) ON CONFLICT(singleton) DO UPDATE SET salt=excluded.salt,digest=excluded.digest,failures=0,retry_after=0",params![salt.as_slice(),hash.as_slice()])?;
            }else if operation=="app_lock_disable"{tx.execute("DELETE FROM app_lock",[])?;}
            tx.commit()?;Ok(json!(true))
        },
        _=>Err("Invalid app lock operation".into())
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test] fn credentials_and_backup_isolation(){
        let db=super::super::open(":memory:").unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_status"})).unwrap(),false);
        assert!(dispatch(&db,&json!({"op":"app_lock_set","password":"123"})).is_err());
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_set","password":"654321"})).unwrap(),true);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_verify","password":"wrong!"})).unwrap(),false);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_verify","password":"654321"})).unwrap(),true);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_disable","current":"wrong!"})).unwrap(),false);
        db.execute("UPDATE app_lock SET retry_after=?", [now()+60]).unwrap();
        assert!(dispatch(&db,&json!({"op":"app_lock_verify","password":"654321"})).is_err());
        db.execute("UPDATE app_lock SET retry_after=0",[]).unwrap();
        let backup=super::super::workspace_backup::export(&db,&json!({"password":"test-backup-password"})).unwrap();
        let fresh=super::super::open(":memory:").unwrap();
        super::super::workspace_backup::restore(&fresh,&json!({"password":"test-backup-password","backup":backup})).unwrap();
        assert_eq!(dispatch(&fresh,&json!({"op":"app_lock_status"})).unwrap(),false);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_disable","current":"654321"})).unwrap(),true);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_status"})).unwrap(),false);
    }
}
