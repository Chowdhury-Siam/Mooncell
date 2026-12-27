const {test}=require("node:test");
const assert=require("node:assert/strict");
const {createMatcher}=require("./rules.js");
test("domain boundaries and allow exceptions",()=>{
 const match=createMatcher(["ads.example","tracker.example"],["ok.ads.example"]);
 assert.equal(match("ads.example"),true);
 assert.equal(match("sub.ads.example"),true);
 assert.equal(match("ok.ads.example"),false);
 assert.equal(match("sub.ok.ads.example"),false);
 assert.equal(match("notads.example"),false);
 assert.equal(match("ads.example.evil"),false);
 assert.equal(match("TRACKER.EXAMPLE."),true);
});
const {createCosmetics}=require("./rules.js");
test("network path, resource types, boundaries and exceptions",()=>{
 const match=createMatcher([],[],[
 {host:"example.com",path:"/ads/",include:["image"],exclude:[],allow:false},
 {host:"example.com",path:"/ads/ok.png",end:true,include:[],exclude:[],allow:true},
 {host:"example.com",path:"/pixel",separator:true,include:[],exclude:[],allow:false}
 ]);
 assert.equal(match("sub.example.com","/ads/a.png","image"),true);
 assert.equal(match("example.com","/ads/a.png","script"),false);
 assert.equal(match("example.com","/ads/ok.png","image"),false);
 assert.equal(match("example.com","/pixels","image"),false);
 assert.equal(match("example.com","/pixel?foo","image"),true);
});
test("global and scoped cosmetics, excluded subdomain and exceptions",()=>{
 const css=createCosmetics([
 {include:[],exclude:[],selector:".ad",allow:false},
 {include:["example.com"],exclude:["shop.example.com"],selector:".promo",allow:false},
 {include:["news.example.com"],exclude:[],selector:".ad",allow:true}
 ]);
 assert.deepEqual(css("example.com"),[".ad",".promo"]);
 assert.deepEqual(css("shop.example.com"),[".ad"]);
 assert.deepEqual(css("news.example.com"),[".promo"]);
 assert.deepEqual(css("other.com"),[".ad"]);
});
