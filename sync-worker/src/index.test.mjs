import test from "node:test";
import assert from "node:assert/strict";
import worker from "./index.mjs";
const TOKEN="a-very-long-test-token-12345678901234567890";
const map=new Map();
const env={SYNC_TOKEN:TOKEN,SYNC_DATA:{get:async k=>map.get(k)??null,put:async(k,v)=>{map.set(k,v)}}};
const uri="https://test.example/v1/backup/personal";
const payload=JSON.stringify({format:"NativeBrowserBackup/1",salt:"test",nonce:"test",data:"encrypted-placeholder"});
test("requires authorization and isolates snapshot slots",async()=>{
  assert.equal((await worker.fetch(new Request(uri),env)).status,401);
  assert.equal((await worker.fetch(new Request(uri,{method:"PUT",headers:{Authorization:"Bearer "+TOKEN},body:payload}),env)).status,200);
  const res=await worker.fetch(new Request(uri,{headers:{Authorization:"Bearer "+TOKEN}}),env);
  assert.equal(await res.text(),payload);
  assert.equal((await worker.fetch(new Request(uri.replace("personal","work"),{headers:{Authorization:"Bearer "+TOKEN}}),env)).status,404);
});
test("rejects plaintext and invalid routes",async()=>{
  assert.equal((await worker.fetch(new Request(uri,{method:"PUT",headers:{Authorization:"Bearer "+TOKEN},body:'{"bookmarks":[]}' }),env)).status,400);
  assert.equal((await worker.fetch(new Request("https://test.example/v1/backup/a/b"),env)).status,404);
});

test("automatic device sync route is disabled",async()=>{
  const url="https://test.example/v1/sync/main";
  for(const method of ["GET","PUT"]){
    const r=await worker.fetch(new Request(url,{method,headers:{Authorization:"Bearer "+TOKEN}}),env);
    assert.equal(r.status,404);
  }
});
