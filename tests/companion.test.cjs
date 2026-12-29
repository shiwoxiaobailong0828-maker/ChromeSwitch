const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const {webUrl, splitBounds, selectedLinks, receiveJob} = require("../extensions/chromeswitch-companion/common.js");
const manifest = require("../extensions/chromeswitch-companion/manifest.json");
const A = "https://example.org/?id=1#first", B = "https://example.org/?id=1#second";
const primary = {isPrimary:true,workArea:{left:0,top:0,width:1601,height:960}};
const second = {workArea:{left:-1200,top:0,width:1200,height:800}};

function browser() {
  const calls = [];
  const entries = new Map();
  const api = {
    calls, entries,
    storage: {local:{
      async set({profile}) { api.profile = profile; },
      async get() { return {profile:api.profile}; }
    }},
    tabs:{
      async query(){ return [...entries.values()]; },
      async get(id){ return entries.get(id); },
      async create({url}){
        const tab={url,windowId:1,id:entries.size+1};
        entries.set(tab.id,tab);
        calls.push(["create", url]); return tab;
      },
      async update(id){calls.push(["activate",id]);}
    },
    windows:{
      async create(options){calls.push(["window",options]);return {id:99};},
      async update(id,options){calls.push(["update",id,options]);}
    },
    system:{display:{async getInfo(){return [second,primary];}}}
  };
  return api;
}
const job = {profile:"Profile 1",slot:1,policy:"Focus",urls:[A,B]};
const pair = async api => receiveJob({...job,bind:true,urls:[]},api);

test("Extension ID, native host allowlist and commands match", () => {
  const digest = require("node:crypto").createHash("sha256").update(Buffer.from(manifest.key,"base64")).digest("hex");
  const id = [...digest.slice(0,32)].map(x=>String.fromCharCode(97+parseInt(x,16))).join("");
  assert.ok(fs.readFileSync("src/ChromeSwitch/System/Companion/NativeBridge.cs","utf8").includes("chrome-extension://"+id+"/"));
  assert.equal(new Set(Object.values(manifest.commands).map(v=>v.suggested_key.default)).size,4);
  assert.equal(manifest.host_permissions,undefined);
});
test("Transfer order, incognito and internal URL filtering", () => {
  assert.equal(webUrl("javascript:alert(1)"),null);
  assert.deepEqual(selectedLinks([{index:3,url:B},{index:1,url:A},{index:0,url:"chrome://history"},
    {index:2,url:A,incognito:true}]),{urls:[A,B],skipped:2});
});
test("No silent delivery to unpaired, stale or malformed targets", async () => {
  const api=browser();
  assert.equal((await receiveJob(job,api)).failed,2);
  await pair(api);
  assert.equal((await receiveJob({...job,profile:"Default"},api)).failed,2);
  assert.equal((await receiveJob({...job,urls:["file:///local"]},api)).failed,1);
  assert.equal(api.calls.length,0);
});
test("Focus matches full URL in this profile and ignores private windows", async () => {
  const api=browser();await pair(api);
  api.entries.set(1,{id:1,windowId:1,url:A,incognito:true});
  assert.equal((await receiveJob(job,api)).opened,2);
  assert.equal((await receiveJob(job,api)).reused,2);
  assert.equal((await receiveJob({...job,policy:"New"},api)).opened,2);
  assert.equal((await receiveJob({...job,urls:[A.replace("id=1","id=2")]},api)).opened,1);
});
test("Only one duplicate prompt per batch and no stale activation",async () => {
  const api=browser();await pair(api);
  await receiveJob(job,api);
  let calls=0;
  const reply=await receiveJob({...job,policy:"Ask"},api, async n=>{
    ++calls;assert.equal(n,2);api.entries.delete(2);return true;
  });
  assert.equal(calls,1);assert.equal(reply.opened,1);assert.equal(reply.reused,1);
  assert.equal((await receiveJob({...job,policy:"Ask"},api,async()=>false)).opened,2);
});
test("Batch continues on a failed tab and reports the real count",async()=>{
  const api=browser();await pair(api);
  const create=api.tabs.create;
  api.tabs.create=options=>{if(options.url===A) throw Error("cancelled");return create(options);};
  assert.deepEqual(await receiveJob(job,api),{failed:1,opened:1,reused:0});
});
test("Split never moves unrelated windows, work areas tile without gaps", async () => {
  for(const layout of ["Half","Wide","Displays"]) {
    const left = splitBounds([primary],layout,0),right=splitBounds([primary],layout,1);
    assert.equal(left.left+left.width,right.left);
    assert.equal(left.width+right.width,1601);
  }
  assert.deepEqual(splitBounds([second,primary],"Displays",1),second.workArea);
  const api=browser();await pair(api);
  await receiveJob({...job,urls:[A],layout:"Displays"},api);
  assert.equal(api.calls.length,2);
  assert.deepEqual(api.calls[1],["update",99,second.workArea]);
});
