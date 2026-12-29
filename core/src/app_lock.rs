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
#[derive(Clone,Copy,Debug,PartialEq)]
struct Policy{max:i64,minutes:i64,progressive:bool}
fn policy(db:&Connection)->Result<Policy>{
    Ok(db.query_row("SELECT max_attempts,minutes,progressive FROM app_lock_policy WHERE singleton=1",[],|r|Ok(Policy{max:r.get(0)?,minutes:r.get(1)?,progressive:r.get(2)?})).optional()?.unwrap_or(Policy{max:5,minutes:10,progressive:true}))
}
fn requested(req:&Value)->Result<Option<Policy>>{
    if req.get("max_attempts").is_none()&&req.get("minutes").is_none()&&req.get("progressive").is_none(){return Ok(None)}
    let max=req["max_attempts"].as_i64().ok_or("Missing attempt limit")?;
    let minutes=req["minutes"].as_i64().ok_or("Missing lockout duration")?;
    let progressive=req["progressive"].as_bool().ok_or("Missing escalation choice")?;
    if !(1..=20).contains(&max)||!(1..=1440).contains(&minutes){return Err("Choose 1–20 attempts and 1–1440 minutes".into())}
    Ok(Some(Policy{max,minutes,progressive}))
}
fn delay(p:Policy,failures:i64)->i64{
    if failures<=0||failures%p.max!=0{return 0}
    let batch=(failures/p.max-1).clamp(0,20);
    (p.minutes*60*(if p.progressive{1i64<<batch}else{1})).min(86400)
}
fn details(db:&Connection)->Result<Value>{
    let p=policy(db)?;
    let row=db.query_row("SELECT failures,retry_after FROM app_lock WHERE singleton=1",[],|r|Ok((r.get::<_,i64>(0)?,r.get::<_,i64>(1)?))).optional()?;
    let (failures,retry)=row.unwrap_or((0,0));let remaining=(retry-now()).max(0);
    Ok(json!({"enabled":row.is_some(),"max_attempts":p.max,"minutes":p.minutes,"progressive":p.progressive,
        "remaining_seconds":remaining,"attempts_left":if remaining>0{0}else{p.max-failures%p.max}}))
}
fn check(db:&Connection,password:&str)->Result<bool>{
    let row=db.query_row("SELECT salt,digest,failures,retry_after FROM app_lock WHERE singleton=1",[],|r|Ok((r.get::<_,Vec<u8>>(0)?,r.get::<_,Vec<u8>>(1)?,r.get::<_,i64>(2)?,r.get::<_,i64>(3)?))).optional()?;
    let Some((salt,expected,failures,retry))=row else{return Ok(true)};
    if retry>now(){return Err("Too many attempts. Wait before trying again.".into())}
    let accepted=if password.len()>512{false}else{
        let actual=digest(password,&salt);
        expected.len()==32&&actual.iter().zip(expected.iter()).fold(0u8,|diff,(a,b)|diff|(*a^*b))==0
    };
    if accepted{if failures!=0||retry!=0{db.execute("UPDATE app_lock SET failures=0,retry_after=0 WHERE singleton=1",[])?;}}
    else{
        let failures=failures.saturating_add(1);
        db.execute("UPDATE app_lock SET failures=?,retry_after=? WHERE singleton=1",params![failures,now()+delay(policy(db)?,failures)])?;
    }
    Ok(accepted)
}
pub(super) fn dispatch(db:&Connection,req:&Value)->Result<Value>{
    match str_arg(req,"op")?{
        "app_lock_status"=>Ok(json!(db.query_row("SELECT EXISTS(SELECT 1 FROM app_lock WHERE singleton=1)",[],|r|r.get::<_,bool>(0))?)),
        "app_lock_details"=>details(db),
        "app_lock_verify"|"app_lock_disable"|"app_lock_set"|"app_lock_configure"=>{
            let tx=rusqlite::Transaction::new_unchecked(db,rusqlite::TransactionBehavior::Immediate)?;
            let operation=str_arg(req,"op")?;
            let password=if operation=="app_lock_verify"{str_arg(req,"password")?}else{req["current"].as_str().unwrap_or("")};
            let new_policy=if matches!(operation,"app_lock_set"|"app_lock_configure"){requested(req)?}else{None};
            if operation=="app_lock_configure"&&new_policy.is_none(){return Err("Missing lockout policy".into())}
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
            if let Some(p)=new_policy{
                tx.execute("INSERT INTO app_lock_policy(singleton,max_attempts,minutes,progressive) VALUES(1,?,?,?) ON CONFLICT(singleton) DO UPDATE SET max_attempts=excluded.max_attempts,minutes=excluded.minutes,progressive=excluded.progressive",params![p.max,p.minutes,p.progressive])?;
            }
            tx.commit()?;Ok(json!(true))
        },
        _=>Err("Invalid app lock operation".into())
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn configurable_delay(){
        let p=Policy{max:3,minutes:30,progressive:true};
        assert_eq!(delay(p,2),0);assert_eq!(delay(p,3),1800);assert_eq!(delay(p,6),3600);assert_eq!(delay(p,300),86400);
        assert_eq!(delay(Policy{progressive:false,..p},6),1800);
    }
    #[test] fn credentials_and_backup_isolation(){
        let db=super::super::open(":memory:").unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_status"})).unwrap(),false);
        assert!(dispatch(&db,&json!({"op":"app_lock_set","password":"123"})).is_err());
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_set","password":"654321","max_attempts":2,"minutes":30,"progressive":true})).unwrap(),true);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_verify","password":"wrong!"})).unwrap(),false);
        assert_eq!(details(&db).unwrap()["attempts_left"],1);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_configure","current":"wrong!","max_attempts":20,"minutes":1,"progressive":false})).unwrap(),false);
        assert!(details(&db).unwrap()["remaining_seconds"].as_i64().unwrap()>1700);
        assert!(dispatch(&db,&json!({"op":"app_lock_verify","password":"654321"})).is_err());
        db.execute("UPDATE app_lock SET retry_after=0",[]).unwrap();
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_verify","password":"654321"})).unwrap(),true);
        let backup=super::super::workspace_backup::export(&db,&json!({"password":"test-backup-password"})).unwrap();
        let fresh=super::super::open(":memory:").unwrap();
        super::super::workspace_backup::restore(&fresh,&json!({"password":"test-backup-password","backup":backup})).unwrap();
        assert_eq!(dispatch(&fresh,&json!({"op":"app_lock_status"})).unwrap(),false);
        assert_eq!(details(&fresh).unwrap()["minutes"],10);
        assert_eq!(dispatch(&db,&json!({"op":"app_lock_disable","current":"654321"})).unwrap(),true);
    }
}
