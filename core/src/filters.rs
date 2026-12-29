use super::*;
use std::collections::BTreeSet;
fn host(s:&str)->Option<String>{
    let s=s.trim().trim_end_matches('.').to_ascii_lowercase();
    if s.len()>253 || !s.contains('.') || s.parse::<std::net::IpAddr>().is_ok() ||
        s.split('.').any(|p|p.is_empty()||p.len()>63||p.starts_with('-')||p.ends_with('-')||!p.bytes().all(|b|b.is_ascii_alphanumeric()||b==b'-')) {return None}
    Some(s)
}
pub(super) fn valid_exception(s:&str)->bool{host(s).is_some_and(|h|h==s)}
fn cosmetic(line:&str)->Option<Value>{
    let (scope,selector,allow)=if let Some((s,v))=line.split_once("#@#"){(s,v,true)}
        else if let Some((s,v))=line.split_once("##"){(s,v,false)}else{return None};
    // Only CSS selectors, never arbitrary CSS declarations, scriptlets or procedural extensions.
    let selector=selector.trim();
    if selector.is_empty()||selector.len()>512||selector.contains(&['{','}','@','\\','\r','\n','\0'][..])||
        selector.contains("/*")||selector.contains("*/")||selector.contains("##")||selector.starts_with("+js(")||
        [":has-text(",":matches-css(",":xpath(",":style(",":remove(",":contains("].iter().any(|x|selector.contains(*x)){return None}
    let mut include=Vec::new();let mut exclude=Vec::new();
    if !scope.is_empty(){
        for domain in scope.split(','){
            if let Some(d)=domain.strip_prefix('~'){exclude.push(host(d)?)}else{include.push(host(domain)?);}
        }
    }
    Some(json!({"include":include,"exclude":exclude,"selector":selector,"allow":allow}))
}
fn network(line:&str)->Option<Value>{
    let (line,allow)=match line.strip_prefix("@@"){Some(v)=>(v,true),None=>(line,false)};
    let body=line.strip_prefix("||")?;
    let (pattern,options)=body.split_once('$').unwrap_or((body,""));
    let end=pattern.ends_with('|');
    let separator=pattern.ends_with('^');
    let pattern=if end||separator{&pattern[..pattern.len()-1]}else{pattern};
    let (domain,path)=if let Some(i)=pattern.find('/') {(&pattern[..i],&pattern[i..])}else{(pattern,"")};
    let domain=host(domain)?;
    if (path.is_empty()&&!separator)||(!path.is_empty()&&(path.len()>1024||path.contains(&['*','^','|','\\',' ','\t','\r','\n'][..]))){return None}
    let mut include=Vec::new();let mut exclude=Vec::new();
    if !options.is_empty(){
        for option in options.split(','){
            let (kind,negative)=if let Some(v)=option.strip_prefix('~'){(v,true)}else{(option,false)};
            if !matches!(kind,"script"|"image"|"stylesheet"|"xmlhttprequest"|"font"|"media"|"object"|"ping"|"websocket"|"other"){return None}
            if negative{exclude.push(kind)}else{include.push(kind)}
        }
    }
    Some(json!({"host":domain,"path":path,"end":end,"separator":separator,"include":include,"exclude":exclude,"allow":allow}))
}
fn compile(input:&str)->Value {
    let mut blocks=BTreeSet::new();let mut allows=BTreeSet::new();let mut cosmetic_rules=Vec::new();let mut network_rules=Vec::new();let mut skipped=0;
    for line in input.lines(){
        let line=line.trim();
        if line.is_empty()||line.starts_with('!')||line.starts_with('['){continue}
        if line.contains("##")||line.contains("#@#"){
            if cosmetic_rules.len()<20_000{if let Some(r)=cosmetic(line){cosmetic_rules.push(r);continue}}
            skipped+=1;continue
        }
        if line.starts_with('#'){continue}
        if line.starts_with("||")||line.starts_with("@@||"){
            if let Some(r)=network(line){
                if r["path"]==""&&r["include"].as_array().is_some_and(|a|a.is_empty())&&r["exclude"].as_array().is_some_and(|a|a.is_empty()){
                    let h=r["host"].as_str().unwrap().to_string();if r["allow"]==true{allows.insert(h);}else{blocks.insert(h);}continue
                }
                if network_rules.len()<20_000{network_rules.push(r);continue}
            }
            skipped+=1;continue
        }
        let (allow,h)=if let Some(s)=line.strip_prefix("allow "){(true,host(s))}
            else if let Some(s)=line.strip_prefix("block "){(false,host(s))}
            else {let mut parts=line.split_whitespace();let first=parts.next().unwrap_or("");
                if matches!(first,"0.0.0.0"|"127.0.0.1"|"::"|"::1"){(false,parts.next().and_then(host))}
                else {(false,host(line))}};
        if let Some(h)=h {if allow{allows.insert(h);}else{blocks.insert(h);}}else{skipped+=1}
    }
    json!({"blocks":blocks,"allows":allows,"network":network_rules,"cosmetic":cosmetic_rules,"skipped":skipped})
}
pub fn get(db:&Connection,p:i64)->Result<Value>{
    let text=custom_bundle(db,p)?;
    let mut compiled=compile(&text);
    let defaults:Vec<String>=serde_json::from_str(include_str!("../../android/app/src/main/assets/blocker/hosts.json"))?;
    let mut combined:BTreeSet<String>=serde_json::from_value(compiled["blocks"].clone())?;
    combined.extend(defaults);compiled["blocks"]=json!(combined);Ok(compiled)
}
pub fn source(db:&Connection,p:i64)->Result<Value>{Ok(json!(db.query_row("SELECT rules FROM filter_lists WHERE profile=?",[p],|r|r.get::<_,String>(0)).optional()?.unwrap_or_default()))}
fn custom_bundle(db:&Connection,p:i64)->Result<String>{
    let mut text=source(db,p)?.as_str().unwrap_or("").to_owned();
    let mut query=db.prepare("SELECT body FROM filter_subscriptions WHERE profile=? ORDER BY url")?;
    for body in query.query_map([p],|r|r.get::<_,String>(0))?{text.push('\n');text.push_str(&body?);}
    Ok(text)
}
// Upstream list files are downloaded unmodified at runtime; one anonymous cache per device.
const BUILTIN:&[(&str,&str)]=&[
    ("EasyList","https://easylist.to/easylist/easylist.txt"),
    ("EasyPrivacy","https://easylist.to/easylist/easyprivacy.txt"),
    ("uBlock filters","https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt"),
    ("uBlock privacy","https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt"),
    ("uBlock badware","https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt"),
];
pub fn builtin_status(db:&Connection)->Result<Value>{
    let mut entries=Vec::new();
    for (name,url) in BUILTIN{
        let (updated,bytes)=db.query_row("SELECT updated,length(CAST(body AS BLOB)) FROM builtin_filter_cache WHERE url=?",[url],|r|Ok((r.get::<_,i64>(0)?,r.get::<_,i64>(1)?))).optional()?.unwrap_or((0,0));
        entries.push(json!({"name":name,"url":url,"updated":updated,"bytes":bytes}));
    }
    Ok(json!(entries))
}
pub fn builtin_set(db:&Connection,address:&str,body:&str)->Result<Value>{
    if !BUILTIN.iter().any(|(_,url)|*url==address){return Err("Unknown built-in list".into())}
    if body.len()>2*1024*1024||body.trim().starts_with('<')||!body.lines().take(100).any(|line|line.starts_with("! Title:")||line.starts_with("[Adblock")){return Err("Invalid upstream filter list".into())}
    db.execute("INSERT INTO builtin_filter_cache(url,body,updated) VALUES(?,?,unixepoch()) ON CONFLICT(url) DO UPDATE SET body=excluded.body,updated=excluded.updated",params![address,body])?;
    Ok(json!(true))
}
// Do not interpret uBO preprocessor branches or scriptlet/redirect resource rules as
// ordinary blocks. Unsupported semantics are omitted instead of breaking sites.
fn append_builtin_subset(out:&mut String,body:&str){
    let mut depth=0usize;
    for raw in body.lines(){
        let line=raw.trim();
        if line.starts_with("!#if "){depth+=1;continue}
        if line.starts_with("!#endif"){depth=depth.saturating_sub(1);continue}
        if depth>0||line.starts_with('!')||line.starts_with('[')||line.is_empty(){continue}
        if line.contains("##")||line.contains("#@#"){
            if cosmetic(line).is_none(){continue}
        }else if let Some((_,opts))=line.rsplit_once('$'){
            if opts.split(',').any(|o|!matches!(o.trim_start_matches('~').split('=').next().unwrap_or(""),
                "script"|"image"|"stylesheet"|"xmlhttprequest"|"xhr"|"font"|"media"|"object"|"ping"|"websocket"|"other"|"document"|"doc"|"subdocument"|"frame"|"third-party"|"3p"|"first-party"|"1p"|"domain"|"match-case"|"important"|"badfilter"|"elemhide"|"generichide"|"specifichide"|"all"|"method"|"from"|"to")){continue}
        }
        out.push_str(line);out.push('\n');
    }
}
pub fn bundle(db:&Connection,p:i64)->Result<Value>{
    let mut text=custom_bundle(db,p)?;
    if preference(db,p,"builtin_filters")?=="true"{
        for (_,url) in BUILTIN{
            if let Some(body)=db.query_row("SELECT body FROM builtin_filter_cache WHERE url=?",[url],|r|r.get::<_,String>(0)).optional()?{text.push('\n');append_builtin_subset(&mut text,&body)}
        }
    }
    Ok(json!(text))
}
pub fn subscriptions(db:&Connection,p:i64)->Result<Value>{
    let mut query=db.prepare("SELECT url,updated,length(CAST(body AS BLOB)) FROM filter_subscriptions WHERE profile=? ORDER BY url")?;
    let rows=query.query_map([p],|r|Ok(json!({"url":r.get::<_,String>(0)?,"updated":r.get::<_,i64>(1)?,"bytes":r.get::<_,i64>(2)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(rows))
}
pub fn subscription_set(db:&Connection,p:i64,address:&str,body:&str)->Result<Value>{
    let u=url::Url::parse(address)?;
    if address.len()>2048||u.scheme()!="https"||u.host_str().is_none()||!u.username().is_empty()||u.password().is_some()||u.fragment().is_some(){return Err("Use an HTTPS filter-list URL without credentials or fragment".into())}
    if body.trim().is_empty()||body.len()>2*1024*1024||body.trim_start().starts_with("<"){return Err("Invalid filter text or list exceeds 2 MiB".into())}
    let tx=db.unchecked_transaction()?;
    let count:i64=tx.query_row("SELECT count(*) FROM filter_subscriptions WHERE profile=? AND url<>?",params![p,address],|r|r.get(0))?;
    if count>=3{return Err("Maximum three subscriptions per profile".into())}
    tx.execute("INSERT INTO filter_subscriptions(profile,url,body,updated) VALUES(?,?,?,unixepoch()) ON CONFLICT(profile,url) DO UPDATE SET body=excluded.body,updated=excluded.updated",params![p,address,body])?;
    tx.commit()?;Ok(json!(true))
}
pub fn add_cosmetic(db:&Connection,p:i64,domain:&str,selector:&str)->Result<Value>{
    if !valid_exception(domain)||selector.len()>512||selector.is_empty()||
        !selector.bytes().all(|b|b.is_ascii_alphanumeric()||b"#_ -:>()".contains(&b)){
        return Err("Unsupported picked element selector".into())
    }
    let line=format!("{domain}##{selector}");
    if cosmetic(&line).is_none(){return Err("Invalid cosmetic rule".into())}
    let tx=db.unchecked_transaction()?;
    let mut text=source(&tx,p)?.as_str().unwrap_or_default().to_owned();
    if !text.lines().any(|x|x==line){
        if !text.is_empty(){text.push('\n')}
        text.push_str(&line);
        if text.len()>1024*1024{return Err("Filter list exceeds 1 MiB".into())}
        tx.execute("INSERT INTO filter_lists(profile,rules) VALUES(?,?) ON CONFLICT(profile) DO UPDATE SET rules=excluded.rules",params![p,text])?;
    }
    tx.commit()?;Ok(json!(true))
}
pub fn set(db:&Connection,p:i64,input:&str)->Result<Value>{
    if input.len()>1024*1024{return Err("Filter list exceeds 1 MiB".into())}
    db.execute("INSERT INTO filter_lists(profile,rules) VALUES(?,?) ON CONFLICT(profile) DO UPDATE SET rules=excluded.rules",params![p,input])?;
    get(db,p)
}
#[cfg(test)]mod tests{
    use super::*;
    #[test]fn curated_cache_and_profile_opt_out(){
        let db=super::super::open(":memory:").unwrap();
        db.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')",[]).unwrap();
        builtin_set(&db,BUILTIN[0].1,"! Title: EasyList\n||ad.example.org^").unwrap();
        db.execute("INSERT INTO preferences(profile,key,value) VALUES(2,'builtin_filters','false')",[]).unwrap();
        assert!(bundle(&db,1).unwrap().as_str().unwrap().contains("ad.example.org"));
        assert!(!bundle(&db,2).unwrap().as_str().unwrap().contains("ad.example.org"));
        assert!(builtin_set(&db,"https://bad.example/","! Title: fake").is_err());
        add_cosmetic(&db,1,"example.org","#advert").unwrap();
        assert!(source(&db,1).unwrap().as_str().unwrap().contains("example.org###advert"));
        assert_eq!(source(&db,2).unwrap(),"");
        assert!(add_cosmetic(&db,1,"example.org","x{color:red}").is_err());
        let mut subset=String::new();
        append_builtin_subset(&mut subset,"!#if ext_ublock\n||conditional.example^\n!#endif\n||redirect.example^$redirect=noopjs\n||ads.example^$script\nexample.org##.sponsor");
        assert!(!subset.contains("conditional"));assert!(!subset.contains("redirect"));assert!(subset.contains("ads.example"));
    }
    #[test]fn subscriptions_are_profile_scoped(){
        let db=super::super::open(":memory:").unwrap();
        db.execute("INSERT INTO profiles(id,name) VALUES(2,'Work')",[]).unwrap();
        subscription_set(&db,1,"https://example.org/list.txt","||track.example.org^").unwrap();
        assert!(bundle(&db,1).unwrap().as_str().unwrap().contains("track.example.org"));
        assert!(!bundle(&db,2).unwrap().as_str().unwrap().contains("track.example.org"));
        assert!(subscription_set(&db,1,"http://example.org/list.txt","||example.org^").is_err());
        subscription_set(&db,1,"https://example.org/list.txt","||new.example.org^").unwrap();
        assert!(bundle(&db,1).unwrap().as_str().unwrap().contains("new.example.org"));
        assert!(!bundle(&db,1).unwrap().as_str().unwrap().contains("track.example.org"));
        db.execute("DELETE FROM filter_subscriptions WHERE profile=1",[]).unwrap();
        assert!(subscriptions(&db,1).unwrap().as_array().unwrap().is_empty());
    }
    #[test]fn domain_subset(){let r=compile("! comment\n||ads.example^\n@@||ok.ads.example^\n0.0.0.0 tracker.example\n||bad.example^$script\nexample.com##.banner\n");assert_eq!(r["blocks"],json!(["ads.example","tracker.example"]));assert_eq!(r["allows"],json!(["ok.ads.example"]));assert_eq!(r["network"].as_array().unwrap().len(),1);assert_eq!(r["cosmetic"].as_array().unwrap().len(),1);assert_eq!(r["skipped"],0);}
    #[test]fn cosmetic_limits(){let r=compile("##.ad\nexample.org,~news.example.org##[data-ad]\nexample.org#@#.ad\n##.x{color:red}\n##+js(foo)\n##.x:has-text(ad)\n||a.example^$third-party");assert_eq!(r["cosmetic"].as_array().unwrap().len(),3);assert_eq!(r["skipped"],4);}
    #[test]fn url_rules(){let r=compile("||example.org/ads/$image,~script\n@@||example.org/ads/allowed.png|\n||example.org/a^\n||example.org/*");assert_eq!(r["network"].as_array().unwrap().len(),3);assert_eq!(r["network"][0]["include"],json!(["image"]));assert_eq!(r["network"][1]["end"],true);assert_eq!(r["skipped"],1);}
}
