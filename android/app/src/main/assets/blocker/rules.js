"use strict";
function suffixes(host) {
    const parts=host.toLowerCase().replace(/\.$/,"").split(".");
    return parts.map((_,i)=>parts.slice(i).join("."));
}
function createMatcher(blocks, allows, network=[]) {
    const blocked = new Set(blocks), allowed = new Set(allows);
    const byHost=new Map();
    for(const rule of network){if(!byHost.has(rule.host))byHost.set(rule.host,[]);byHost.get(rule.host).push(rule);}
    return (host,path="",type="other")=>{
        const domains=suffixes(host);
        if(domains.some(d=>allowed.has(d)))return false;
        let block=domains.some(d=>blocked.has(d));
        for(const d of domains)for(const rule of byHost.get(d)||[]){
            if((rule.include.length&&!rule.include.includes(type))||rule.exclude.includes(type))continue;
            if(!path.startsWith(rule.path))continue;
            if(rule.end&&path!==rule.path)continue;
            if(rule.separator&&rule.path.length&&path.length>rule.path.length&&/[A-Za-z0-9_.%\-]/.test(path[rule.path.length]))continue;
            if(rule.allow)return false;
            block=true;
        }
        return block;
    };
}
function createCosmetics(rules) {
    const byHost=new Map();
    for(const rule of rules)for(const host of rule.include.length?rule.include:[""]){
        if(!byHost.has(host))byHost.set(host,[]);byHost.get(host).push(rule);
    }
    return host=>{
        const domains=suffixes(host), blocked=new Set(), allowed=new Set();
        for(const key of ["",...domains])for(const rule of byHost.get(key)||[]){
            if(rule.exclude.some(d=>domains.includes(d)))continue;
            (rule.allow?allowed:blocked).add(rule.selector);
        }
        const result=[];let size=0;
        for(const selector of blocked){if(allowed.has(selector))continue;size+=selector.length;if(size>256*1024)break;result.push(selector);}
        return result;
    };
}
if(typeof module!=="undefined") module.exports={createMatcher,createCosmetics};
