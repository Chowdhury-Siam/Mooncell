"use strict";
(async()=>{
    let sheet;
    const added=new Set();
    function apply(rules){
        if(!Array.isArray(rules))return;
        if(!sheet){sheet=new CSSStyleSheet();document.adoptedStyleSheets=[...document.adoptedStyleSheets,sheet];}
        for(const selector of rules){
            if(typeof selector!=="string"||added.has(selector)||added.size>=16000)continue;
            try{sheet.insertRule(selector+" {display:none!important}",sheet.cssRules.length);added.add(selector);}catch{}
        }
    }
    try{
        const initial=await browser.runtime.sendMessage({op:"cosmetic"});
        if(!initial?.advanced){apply(initial?.selectors);return;}
        const classes=new Set(),ids=new Set();
        let pending=false,stopped=false;
        function gather(root){
            if(root.nodeType!==1&&root.nodeType!==9)return;
            function visit(el){if(el.id&&ids.size<2048)ids.add(el.id);if(classes.size<2048)for(const c of el.classList){classes.add(c);if(classes.size>=2048)break;}}
            if(root.nodeType===1)visit(root);
            let n=0;for(const el of root.querySelectorAll("[id],[class]")){visit(el);if(++n>=4000)break;}
        }
        async function flush(){
            pending=false;if(stopped)return;
            try{const result=await browser.runtime.sendMessage({op:"advancedCosmetic",classes:[...classes],ids:[...ids]});classes.clear();ids.clear();
                if(result?.available)apply(result.value);else apply(initial.selectors);
            }catch{apply(initial.selectors);}
        }
        function queue(){if(!pending){pending=true;setTimeout(flush,350);}}
        function start(){gather(document);queue();const observer=new MutationObserver(records=>{
          for(const record of records){if(record.type==="attributes")gather(record.target);else for(const node of record.addedNodes)gather(node);}queue();
        });observer.observe(document.documentElement,{childList:true,subtree:true,attributes:true,attributeFilter:["class","id"]});
        addEventListener("pagehide",()=>{stopped=true;observer.disconnect();},{once:true});}
        if(document.readyState==="loading")document.addEventListener("DOMContentLoaded",start,{once:true});else start();
    }catch{}
})();
