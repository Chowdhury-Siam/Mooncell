// User-initiated, local cosmetic picker. No host bridge, network requests or credentials.
(()=>{
  if(window.__mooncellPicker?.stop) window.__mooncellPicker.stop();
  let target=null, previous="", priority="", selected=null;
  const original=()=>{if(target){if(previous)target.style.setProperty("outline",previous,priority);else target.style.removeProperty("outline");target=null;}};
  function path(el){
    const token=/^[A-Za-z_][A-Za-z0-9_-]{0,63}$/;
    if(token.test(el.id)&&document.getElementById(el.id)===el)return "#"+el.id;
    const parts=[];
    for(let node=el;node&&node.nodeType===1&&parts.length<8;node=node.parentElement){
      const tag=node.localName;
      if(!/^[a-z][a-z0-9-]{0,63}$/.test(tag))return null;
      let index=1;for(let prev=node.previousElementSibling;prev;prev=prev.previousElementSibling)if(prev.localName===tag)index++;
      parts.unshift(tag+":nth-of-type("+index+")");
      if(node===document.body)break;
    }
    return parts.join(" > ");
  }
  const highlight=e=>{
    if(!(e.target instanceof HTMLElement)||e.target===document.body||e.target===document.documentElement)return;
    original();target=e.target;previous=target.style.getPropertyValue("outline");priority=target.style.getPropertyPriority("outline");
    target.style.setProperty("outline","3px solid #e65c8f","important");
  };
  const pick=e=>{
    if(!(e.target instanceof HTMLElement)||e.target===document.body||e.target===document.documentElement)return;
    e.preventDefault();e.stopImmediatePropagation();highlight(e);
    selected=path(e.target);document.removeEventListener("pointerover",highlight,true);document.removeEventListener("click",pick,true);
  };
  const escape=e=>{if(e.key==="Escape")window.__mooncellPicker?.stop()};
  function stop(){original();document.removeEventListener("pointerover",highlight,true);document.removeEventListener("click",pick,true);document.removeEventListener("keydown",escape,true);delete window.__mooncellPicker;}
  window.__mooncellPicker={stop,get selector(){return selected}};
  document.addEventListener("pointerover",highlight,true);document.addEventListener("click",pick,true);document.addEventListener("keydown",escape,true);
  return true;
})()
