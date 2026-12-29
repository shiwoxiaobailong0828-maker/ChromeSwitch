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
    permissions:{async contains(){return true;}},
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
      async getCurrent(){return {id:1,incognito:false,type:"normal"};},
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

test("Two simultaneous Focus deliveries do not both create the same page", async () => {
  const api=browser(); await pair(api);
  const single={...job,urls:[A]};
  const receipts=await Promise.all([receiveJob(single,api),receiveJob(single,api)]);
  assert.equal(api.entries.size,1);
  assert.deepEqual(receipts.map(r=>r.opened+r.reused),[1,1]);
  assert.equal(receipts.reduce((n,r)=>n+r.reused,0),1);
});

test("Revoked tabs access and missing split access allow a safe fallback before any side effects", async () => {
  const api=browser(); await pair(api);
  api.permissions={contains:async()=>false};
  const result=await receiveJob(job,api);
  assert.equal(result.failed,2);
  assert.equal(result.unavailable,true);
  assert.match(result.error,/权限/);
  assert.deepEqual(api.calls,[]);
  api.permissions.contains=async()=>true;
  delete api.system;
  const split=await receiveJob({...job,urls:[A],layout:"Half"},api);
  assert.equal(split.unavailable,true);
  assert.equal(split.failed,1);
  assert.deepEqual(api.calls,[]);
});

test("Disconnect while asking cancels the remainder without opening or focusing tabs",async()=>{
  const api=browser(); await pair(api);
  await receiveJob({...job,urls:[A]},api);
  api.calls.length=0;
  const controller=new AbortController();
  await assert.rejects(receiveJob({...job,policy:"Ask"},api,async()=>{
    controller.abort();return false;
  },controller.signal),{name:"AbortError"});
  assert.deepEqual(api.calls,[]);
});

test("A rejected split creation is distinguishable from failure to move an opened window",async()=>{
  const api=browser(); await pair(api);
  const split={...job,layout:"Wide",urls:[A]};
  api.windows.update=async()=>{throw Error("window was closed");};
  const partial=await receiveJob(split,api);
  assert.equal(partial.opened,1);
  assert.ok(partial.error);
  assert.ok(!partial.unavailable);
  api.windows.create=async()=>{throw Error("display removed");};
  const failed=await receiveJob(split,api);
  assert.equal(failed.failed,1);
  assert.equal(failed.unavailable,true);
  assert.ok(!failed.opened);
});

test("New tabs stay in the receiving window even if foreground changes mid-batch",async()=>{
  const api=browser(); await pair(api);
  api.windows.getCurrent=async()=>({id:87,incognito:false,type:"normal"});
  const options=[];
  const create=api.tabs.create;
  api.tabs.create=opts=>{options.push(opts);return create(opts);};
  const result=await receiveJob(job,api);
  assert.equal(result.opened,2);
  assert.deepEqual(options.map(x=>x.windowId),[87,87]);
});

test("No silent success for a missing receipt and no lost batch counts",()=>{
  const {receiptMessage}=require("../extensions/chromeswitch-companion/common.js");
  assert.match(receiptMessage({},false),/未确认/);
  assert.equal(receiptMessage({error:"权限",summary:"失败 2"},true),"权限\n失败 2");
  assert.equal(receiptMessage({ok:true,summary:"新开 1"},false),null);
});
