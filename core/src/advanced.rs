// Advanced matcher lives on the caller's designated thread; no SQLite operation per request.
// The engine is deliberately thread-local because adblock::Engine is !Send and !Sync.
use super::{Result,str_arg};
use adblock::{Engine, lists::{FilterSet,ParseOptions},request::Request};
use serde_json::{Value,json};
use std::cell::RefCell;
thread_local! {static ENGINE:RefCell<Vec<(i64,Engine)>>=const{RefCell::new(Vec::new())};}
const MAX_RULES:usize=18*1024*1024;
fn domain(s:&str)->bool{
    s.contains('.')&&s.len()<=253&&s.split('.').all(|p|!p.is_empty()&&p.len()<=63&&p.bytes().all(|b|b.is_ascii_alphanumeric()||b==b'-'))
}
fn normalize(source:&str)->String{
    let mut out=String::with_capacity(source.len());
    for raw in source.lines(){
        let line=raw.trim();if line.is_empty(){continue}
        let host=if let Some(s)=line.strip_prefix("allow ").filter(|s|domain(s)){out.push_str("@@||");out.push_str(s);out.push_str("^\n");continue}
            else if let Some(s)=line.strip_prefix("block ").filter(|s|domain(s)){Some(s)}
            else if domain(line){Some(line)}
            else{let mut parts=line.split_whitespace();match parts.next(){Some("0.0.0.0"|"127.0.0.1"|"::1"|"::")=>parts.next().filter(|s|domain(s)),_=>None}};
        if let Some(h)=host{out.push_str("||");out.push_str(h);out.push_str("^\n")}
        else{out.push_str(line);out.push('\n')}
    }
    out
}
fn compile(source:&str)->Result<Engine>{
    if source.len()>MAX_RULES{return Err("Advanced rules exceed 18 MiB".into())}
    let hosts:Vec<String>=serde_json::from_str(include_str!("../../android/app/src/main/assets/blocker/hosts.json"))?;
    let mut rules=normalize(source);
    for host in hosts{rules.push_str("||");rules.push_str(&host);rules.push_str("^\n")}
    let mut set=FilterSet::new(false);
    set.add_filter_list(rules,ParseOptions::default());
    Ok(Engine::new_with_filter_set(set))
}
fn valid_url(s:&str)->bool{
    s.len()<=16_384&&url::Url::parse(s).is_ok_and(|u|matches!(u.scheme(),"http"|"https"|"ws"|"wss")&&u.host_str().is_some())
}
fn strings(v:&Value)->Vec<String>{
    v.as_array().into_iter().flatten().take(2048).filter_map(|v|v.as_str()).filter(|s|s.len()<=256).map(str::to_owned).collect()
}
fn selectors(engine:&Engine,request:&Value)->Result<Value>{
    let url=str_arg(request,"url")?;if !valid_url(url){return Ok(json!([]))}
    let resources=engine.url_cosmetic_resources(url);
    let mut selected=resources.hide_selectors;
    if !resources.generichide{
        selected.extend(engine.hidden_class_id_selectors(strings(&request["classes"]),strings(&request["ids"]),&resources.exceptions));
    }
    // Only normal selectors; never execute scriptlet or procedural resource output.
    let mut bytes=0;let mut output=Vec::new();
    for s in selected{
        if s.len()>1024||s.contains(&['{','}','\r','\n','\0'][..])||s.contains("/*")||s.contains("*/"){continue}
        bytes+=s.len();if bytes>256*1024{break}output.push(s);
    }
    Ok(json!(output))
}
pub fn dispatch(request:&Value)->Result<Value>{
    let op=str_arg(request,"op")?;
    let p=request["profile"].as_i64().ok_or("Missing filter profile")?;
    match op{
        "engine_configure"=>{let engine=compile(str_arg(request,"rules")?)?;ENGINE.with(|e|{let mut e=e.borrow_mut();e.retain(|(owner,_)|*owner!=p);if e.len()>=4{e.remove(0);}e.push((p,engine));});Ok(json!(true))}
        "engine_clear"=>{ENGINE.with(|e|e.borrow_mut().retain(|(owner,_)|*owner!=p));Ok(json!(true))}
        "engine_check"|"engine_cosmetic"=>ENGINE.with(|e|{
            let mut e=e.borrow_mut();let Some(i)=e.iter().position(|(owner,_)|*owner==p) else{return Ok(Value::Null)};
            let entry=e.remove(i);e.push(entry);let engine=&e.last().unwrap().1;
            if op=="engine_cosmetic"{return selectors(engine,request)}
            let url=str_arg(request,"url")?;let source=str_arg(request,"source")?;
            if !valid_url(url)||!valid_url(source){return Ok(Value::Null)}
            let kind=str_arg(request,"type")?;let method=str_arg(request,"method")?;
            let Ok(r)=Request::new(url,source,kind,method) else{return Ok(Value::Null)};
            let result=engine.check_network_request(&r);
            Ok(json!(result.should_block()))
        }),
        _=>Err("Unsupported advanced filter operation".into())
    }
}
#[cfg(test)]mod tests{
    use super::*;
    #[test]fn advanced_wildcard_regex_first_party_and_domain(){
        let engine=compile("||ads.example.com^$third-party\n||site.example.net/track*pixel^$image\n/track[0-9]+[.]gif/$image\n@@||ads.example.com^$domain=trusted.example.org\nsite.example.net##.sponsor").unwrap();
        let check=|u,s,t|engine.check_network_request(&Request::new(u,s,t,"GET").unwrap()).should_block();
        assert!(check("https://ads.example.com/a.js","https://other.example.org/","script"));
        assert!(!check("https://ads.example.com/a.js","https://ads.example.com/","script"));
        assert!(!check("https://ads.example.com/a.js","https://trusted.example.org/","script"));
        assert!(check("https://site.example.net/track-x-pixel?a=1","https://site.example.net/","image"));
        assert!(check("https://site.example.net/track42.gif","https://site.example.net/","image"));
        assert!(selectors(&engine,&json!({"url":"https://site.example.net/","classes":["sponsor"],"ids":[]})).unwrap().as_array().unwrap().iter().any(|v|v==".sponsor"));
    }
    #[test]fn profile_guard(){
        dispatch(&json!({"op":"engine_configure","profile":1,"rules":"||example.org^"})).unwrap();
        assert_eq!(dispatch(&json!({"op":"engine_check","profile":2,"url":"https://example.org/a","source":"https://other.org/","type":"image","method":"GET"})).unwrap(),Value::Null);
        dispatch(&json!({"op":"engine_clear","profile":1})).unwrap();
    }
}
