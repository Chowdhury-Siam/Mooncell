"use strict";
let match=createMatcher([],[]);
let cosmetics=createCosmetics([]);
let advanced=false,loaded=false,revision=-1;
fetch(browser.runtime.getURL("hosts.json")).then(r=>r.json()).then(hosts=>{
  if(!loaded)match=createMatcher(hosts,[]);
}).catch(()=>{});
async function refresh(){
  try{
    const rules=await browser.runtime.sendNativeMessage("blocker",{op:"rules",revision});
    advanced=rules.advanced===true;revision=rules.revision??revision;
    if(Array.isArray(rules.blocks)&&Array.isArray(rules.allows)){
      match=createMatcher(rules.blocks,rules.allows,rules.network||[]);
      cosmetics=createCosmetics(rules.cosmetic||[]);
      advanced=rules.advanced===true;loaded=true;
    }
  }catch{}
}
let ready=refresh();
setInterval(()=>{ready=refresh();},10000);
browser.runtime.onMessage.addListener((message,sender)=>{
  if(!sender.url)return;
  if(message?.op==="cosmetic")return ready.then(()=>{
    try{const url=new URL(sender.url);return ["http:","https:"].includes(url.protocol)?{selectors:cosmetics(url.hostname),advanced}:{};}catch{return {};}
  });
  if(message?.op==="advancedCosmetic"&&advanced)return browser.runtime.sendNativeMessage("blocker",{
    op:"advancedCosmetic",url:sender.url,classes:Array.isArray(message.classes)?message.classes.slice(0,2048):[],ids:Array.isArray(message.ids)?message.ids.slice(0,2048):[]
  }).catch(()=>({available:false}));
});
browser.webRequest.onBeforeRequest.addListener(details=>{
  const {url,type}=details;
  if(type==="main_frame"||type==="sub_frame")return {};
  try {
    const u=new URL(url),kind=type==="beacon"?"ping":type;
    const fallback=()=>match(u.hostname,u.pathname+u.search,kind)?{cancel:true}:{};
    if(!advanced)return fallback();
    const source=details.documentUrl||details.originUrl||"";
    if(!/^https?:\/\//i.test(source))return fallback();
    let timer;
    const lookup=browser.runtime.sendNativeMessage("blocker",{op:"advancedCheck",url,source,type:kind,method:details.method||"GET"});
    return Promise.race([lookup,new Promise(resolve=>{timer=setTimeout(()=>resolve({available:false}),250);})])
      .then(r=>r?.available?(r.value===true?{cancel:true}:{}):fallback()).catch(fallback).finally(()=>clearTimeout(timer));
  } catch{return {};}
},{urls:["http://*/*","https://*/*","ws://*/*","wss://*/*"]},["blocking"]);
