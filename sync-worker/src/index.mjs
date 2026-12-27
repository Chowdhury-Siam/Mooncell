// Optional self-hosted encrypted snapshot storage. The service never receives the backup password.
const LIMIT=24*1024*1024;
const reply=(body,status=200,headers={})=>new Response(body,{status,headers:{"Cache-Control":"no-store",...headers}});
async function authorized(request,secret){
  if(typeof secret!=="string"||secret.length<32)return false;
  const auth=request.headers.get("Authorization")||"";
  if(!auth.startsWith("Bearer ")||auth.length>4096)return false;
  const encode=new TextEncoder();
  const a=new Uint8Array(await crypto.subtle.digest("SHA-256",encode.encode(auth.slice(7))));
  const b=new Uint8Array(await crypto.subtle.digest("SHA-256",encode.encode(secret)));
  let mismatch=0;for(let i=0;i<a.length;i++)mismatch|=a[i]^b[i];return mismatch===0;
}
async function boundedBody(request,limit=LIMIT){
  if(Number(request.headers.get("Content-Length"))>limit)throw new Error("too large");
  const reader=request.body?.getReader();if(!reader)throw new Error("missing body");
  const pieces=[];let size=0;
  try{while(true){const {value,done}=await reader.read();if(done)break;size+=value.length;if(size>limit){await reader.cancel();throw new Error("too large");}pieces.push(value);}}
  finally{reader.releaseLock();}
  const buf=new Uint8Array(size);let offset=0;for(const piece of pieces){buf.set(piece,offset);offset+=piece.length;}
  return new TextDecoder("utf-8",{fatal:true}).decode(buf);
}
export default {
  async fetch(request,env){
    const url=new URL(request.url);
    const match=/^\/v1\/backup\/([a-zA-Z0-9_-]{1,64})$/.exec(url.pathname);
    if(!match)return reply("Not found",404);
    if(!await authorized(request,env.SYNC_TOKEN))return reply("Unauthorized",401);
    const key="profile:"+match[1];
    if(request.method==="GET"){
      const data=await env.SYNC_DATA.get(key);
      return data===null?reply("No snapshot",404):reply(data,200,{"Content-Type":"application/json"});
    }
    if(request.method==="PUT"){
      let data, parsed;
      try{data=await boundedBody(request);parsed=JSON.parse(data);}catch{return reply("Invalid or oversized backup",400);}
      if(parsed?.format!=="NativeBrowserBackup/1"||typeof parsed.salt!=="string"||typeof parsed.nonce!=="string"||typeof parsed.data!=="string")return reply("Unsupported backup",400);
      await env.SYNC_DATA.put(key,data);return reply("Snapshot saved");
    }
    return reply("Method not allowed",405,{"Allow":"GET, PUT"});
  }
};


// Retired binding kept for existing Wrangler deployments. No sync route or
// storage operations remain; existing remote ciphertext is not deleted.
export class SyncSlot {
  async fetch(){return reply("Device sync has been removed",410);}
}
