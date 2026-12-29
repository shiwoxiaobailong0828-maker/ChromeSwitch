// Disposable Windows runner only. Exercise the real sender, WPF registration,
// Chrome profile discovery, native host in both directions and resulting tabs.
const assert = require("node:assert/strict");
const {spawn,execFileSync} = require("node:child_process");
const {once} = require("node:events");
const fs = require("node:fs");
const path = require("node:path");
const {setTimeout:delay} = require("node:timers/promises");
assert.equal(process.platform,"win32");
assert.equal(process.env.RUNNER_ENVIRONMENT,"github-hosted");
const chrome = process.argv[2];
const ext = path.resolve("extensions/chromeswitch-companion");
const root = fs.mkdtempSync(path.join(process.env.RUNNER_TEMP,"ChromeSwitch flow "));
const exe = path.join(root,"ChromeSwitch.exe");
const profileRoot = path.join(process.env.LOCALAPPDATA,"Google","Chrome","User Data");
const appKey = "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\App Paths\\chrome.exe";
const hostKey = "HKCU\\Software\\Google\\Chrome\\NativeMessagingHosts\\app.chromeswitch.companion";
const reg=(...args)=>execFileSync("reg.exe",args,{stdio:"ignore"});
const origin="chrome-extension://hkbifipbcpegappchmcbfmpjmimbdjli/";
const config = {schemaVersion:1,dual:{a:"Default",b:"Profile 1",duplicates:1}};
const sockets = [];
let port;
let browser;

async function until(probe, description, timeout=18000) {
  const start = Date.now();
  do {
    const result = await probe();
    if (result) return result;
    await delay(150);
  } while (Date.now()-start < timeout);
  throw Error("Timed out: "+description);
}
async function targets() {
  return (await fetch("http://127.0.0.1:"+port+"/json/list")).json();
}
async function attach(target) {
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  sockets.push(ws);
  await once(ws,"open");
  let id=0;
  const pending=new Map();
  ws.onmessage = ({data})=>{
    const message = JSON.parse(data);
    pending.get(message.id)?.(message);
    pending.delete(message.id);
  };
  return async expression=>{
    const response = new Promise((resolve,reject)=>{
      const request=++id;
      const timeout=setTimeout(()=>{
        pending.delete(request);
        reject(Error("No response from Chrome for "+target.type+" CDP request "+request));
      },40000);
      pending.set(request,message=>{ clearTimeout(timeout); resolve(message); });
    });
    ws.send(JSON.stringify({id,method:"Runtime.evaluate",
      params:{expression,userGesture:true,awaitPromise:true,returnByValue:true,timeout:35000}}));
    const {result,error} = await response;
    assert.ifError(error);
    assert.equal(result.exceptionDetails,undefined,JSON.stringify(result.exceptionDetails));
    return result.result.value;
  };
}
async function start(extension, extra=[]) {
  port=undefined;
  browser=spawn(chrome,["--remote-debugging-port=0","--force-renderer-accessibility","--lang=en-US","--no-first-run","--no-default-browser-check",
    "--disable-background-networking","--host-resolver-rules=MAP * ~NOTFOUND",
    "--disable-extensions-except="+extension,"--load-extension="+extension,...extra,"about:blank"],
    {stdio:["ignore","ignore","pipe"]});
  let stderr="";
  browser.stderr.on("data",chunk=>{
    stderr=(stderr+chunk).slice(-3000);
    const match=/DevTools listening on ws:\/\/127\.0\.0\.1:(\d+)\//.exec(stderr);
    if (match) port=Number(match[1]);
  });
  try { await until(()=>port,"Chrome CDP"); }
  catch(err) {console.error(stderr);throw err;}
}
async function stop() {
  for (const ws of sockets.splice(0)) ws.close();
  if (browser && browser.exitCode===null) {
    const closed=once(browser,"exit");
    browser.kill();
    await closed;
  }
}
const workerTargets=async()=> (await targets()).filter(t=>t.url===origin+"background.js" && t.type==="service_worker");
async function grantPermissions(worker) {
  // DevTools can enumerate a worker before the extension APIs are injected.
  await until(()=>worker('typeof chrome!=="undefined" && !!chrome.permissions?.getAll && typeof act==="function"'),
    "extension API initialization");
  const grants=await worker("chrome.permissions.getAll()");
  for (const name of ["tabs","system.display"]) assert.ok(!grants.permissions.includes(name));
  const tab=await worker('chrome.tabs.create({url:chrome.runtime.getURL("popup.html")})');
  const popup=await attach(await until(async()=>(await targets()).find(t=>t.url===origin+"popup.html"),"popup"));
  await until(()=>popup('document.querySelector("#settings")?.open'),"permission guidance");
  assert.equal(await popup('document.querySelector("#permissions").hidden'),false);
  assert.equal(await popup('document.querySelector("#display").hidden'),false);
  assert.equal(await popup('document.querySelector("#transfer").hidden'),true);
  assert.equal(await popup('document.querySelector("#profile").textContent'),"未连接");
  assert.equal(await popup('document.querySelector("#bindings").textContent.split("\\n").length'),4);
  console.log("Unmodified extension: default optional permissions, pairing guidance and shortcuts passed");
  for (const [id,name] of [["permissions","tabs"],["display","system.display"]]) {
    const hasPermission=()=>worker('chrome.permissions.contains({permissions:["'+name+'"]})');
    await popup('document.querySelector("#'+id+'").click()');
    await delay(800);
    if (!await hasPermission()) {
      execFileSync("pwsh",["-NoProfile","-File","tests/GrantTestPermission.ps1",String(browser.pid)],
        {stdio:"inherit",timeout:20000});
    }
    await until(hasPermission,"grant "+name);
    await until(()=>popup('document.querySelector("#'+id+'")?.hidden'),"updated popup after granting "+name);
    console.log("Permission granted in Chrome via unmodified popup:",name);
  }
  await worker("chrome.tabs.remove("+tab.id+")");
  await until(async()=>!(await targets()).some(t=>t.url===origin+"popup.html"),"permission page closed");
}
async function transfer() {
  fs.copyFileSync("artifacts/publish/win-x64/ChromeSwitch.exe",exe);
  fs.writeFileSync(path.join(root,"config.json"),JSON.stringify(config));
  await start(ext);
  const first=await until(async()=>(await workerTargets())[0],"A worker");
  const a=await attach(first);
  await grantPermissions(a);
  const aPages=new Set((await targets()).filter(t=>t.type==="page").map(t=>t.id));
  execFileSync(chrome,["--profile-directory=Profile 1","about:blank"],{stdio:"ignore",timeout:12000});
  const second=await until(async()=>(await workerTargets()).find(t=>t.id!==first.id),"new B worker");
  const initialB=await attach(second);
  await grantPermissions(initialB);
  // Exercise a cold destination by closing its last window before binding.
  const bPages=async()=>(await targets()).filter(t=>t.type==="page" && !aPages.has(t.id));
  assert.ok((await bPages()).length>0);
  await initialB('setTimeout(async()=>{for (const w of await chrome.windows.getAll()) chrome.windows.remove(w.id);},100); true');
  await until(async()=>!(await bPages()).length,"last B tab closed");
  execFileSync("pwsh",["-NoProfile","-File","tests/ConnectProfiles.ps1",exe],{stdio:"inherit",timeout:65000});
  const profile='chrome.storage.local.get("profile").then(r=>r.profile)';
  assert.equal(await a(profile),"Default");
  const tabs=ctx=>ctx('chrome.tabs.query({windowType:"normal"}).then(ts=>ts.map(t=>t.pendingUrl||t.url))');
  const url="https://one.example/a?q=1#hash", other="https://two.example/b";
  await a('chrome.tabs.create({url:"'+url+'"})');
  const source=await until(()=>a('chrome.tabs.query({active:true}).then(ts=>ts.find(t=>t.url==="'+url+'"))'),"source navigation");
  const switchTab=(ctx,link)=>ctx('act("switch",{url:"'+link+'"})');
  const switched=await a('act("switch",'+JSON.stringify(source)+')');
  assert.equal(switched.ok,true,JSON.stringify(switched));
  assert.equal(switched.summary,"新开 1 · 已存在 0 · 跳过 0 · 失败 0");
  // Binding closes the only B tab on first launch, which may unload that
  // profile entirely. The first real switch has to wake it up again.
  const workers=await until(async()=>{const list=await workerTargets();return list.length===2 && list;},"B worker");
  const [one,two]=await Promise.all(workers.map(attach));
  const b=(await one(profile))==="Profile 1"?one:two;
  assert.equal(await b(profile),"Profile 1");
  assert.equal((await tabs(b)).filter(t=>t===url).length,1);
  assert.ok((await tabs(a)).includes(url));
  const status=await a('chrome.runtime.sendNativeMessage(HOST,{action:"status",profile:"Default"})');
  assert.equal(status.destination,"Profile 1");
  const stale=await a('act("batch",null,null,'+JSON.stringify({urls:[other],destination:"Profile 9"})+')');
  assert.match(stale.error,/目标账号已变更/);
  assert.ok(!(await tabs(b)).includes(other));
  const batch=await a('act("batch",null,null,'+JSON.stringify({urls:[url,other],skipped:1,destination:status.destination})+')');
  assert.equal(batch.ok,true,JSON.stringify(batch));
  assert.equal(batch.summary,"新开 1 · 已存在 1 · 跳过 1 · 失败 0");
  assert.deepEqual((await tabs(b)).filter(t=>[url,other].includes(t)),[url,other]);
  assert.equal((await switchTab(b,other)).ok,true);
  assert.deepEqual((await tabs(a)).filter(t=>[url,other].includes(t)),[url,other]);
  console.log("Packaged A -> B, B -> A, source retention, deduplication, batch order and counts passed");
  const concurrent="https://parallel.example/test";
  const pair=await a('Promise.all([1,2].map(()=>act("switch",{url:"'+concurrent+'"})))');
  for(const result of pair) assert.equal(result.ok,true,JSON.stringify(result));
  assert.deepEqual(pair.map(r=>r.summary).sort(),[
    "新开 0 · 已存在 1 · 跳过 0 · 失败 0","新开 1 · 已存在 0 · 跳过 0 · 失败 0"
  ]);
  assert.equal((await tabs(b)).filter(t=>t===concurrent).length,1);
  console.log("Concurrent real senders opened one tab and reused it once");
  // Each native request must observe the current on-disk policy.
  const setPolicy=duplicates=>fs.writeFileSync(path.join(root,"config.json"),
    JSON.stringify({...config,dual:{...config.dual,duplicates}}));
  setPolicy(0);
  const fresh=await switchTab(a,concurrent);
  assert.equal(fresh.ok,true,JSON.stringify(fresh));
  assert.equal(fresh.summary,"新开 1 · 已存在 0 · 跳过 0 · 失败 0");
  assert.equal((await tabs(b)).filter(t=>t===concurrent).length,2);
  await until(async()=>!(await targets()).some(t=>t.url.startsWith(origin+"receive.html")),"previous receipt");
  setPolicy(2);
  const asked=a('act("batch",null,null,'+JSON.stringify({urls:[url,other],destination:status.destination})+')');
  const question=await until(async()=>(await targets()).find(t=>t.url.startsWith(origin+"receive.html")),"Ask prompt");
  const answer=await attach(question);
  await until(()=>answer('document.getElementById("choices")?.hidden===false'),"duplicate choices");
  assert.match(await answer('document.getElementById("status").textContent'),/有 2 个重复网址/);
  await answer('document.getElementById("reuse").click()');
  const reuse=await asked;
  assert.equal(reuse.ok,true,JSON.stringify(reuse));
  assert.equal(reuse.summary,"新开 0 · 已存在 2 · 跳过 0 · 失败 0");
  assert.deepEqual((await tabs(b)).filter(t=>[url,other].includes(t)),[url,other]);
  setPolicy(1);
  console.log("New and Ask policies, single batch confirmation and reuse counts passed");
  const bothUrl="https://both.example/tab";
  const both=await a('act("both",{url:"'+bothUrl+'"})');
  assert.equal(both.ok,true,JSON.stringify(both));
  for (const ctx of [a,b]) assert.equal((await tabs(ctx)).filter(t=>t===bothUrl).length,1);
  console.log("Ordinary dual open passed in both profiles");
  const windows=ctx=>ctx('chrome.windows.getAll().then(ws=>ws.map(({id,left,top,width,height})=>({id,left,top,width,height})))');
  const before=await Promise.all([windows(a),windows(b)]);
  const split=await a('act("split",{url:"'+url+'"})');
  assert.equal(split.ok,true);
  const bounds=[];
  for (const [i,ctx] of [a,b].entries()) {
    await until(async()=>!(await tabs(ctx)).some(t=>t.includes("receive.html")),"receiver closed");
    const now=await windows(ctx);
    for (const old of before[i]) assert.deepEqual(now.find(w=>w.id===old.id),old);
    const added=now.filter(w=>!before[i].some(old=>old.id===w.id));
    assert.equal(added.length,1);
    bounds.push(added[0]);
    assert.equal((await tabs(ctx)).filter(t=>t===url).length,2);
  }
  console.log("New split windows",bounds);
  assert.ok(bounds[0].left<bounds[1].left);
  assert.ok(Math.abs(bounds[0].left+bounds[0].width-bounds[1].left)<24);
  console.log("Split geometry and preservation of existing windows passed");
}
(async()=>{
  for(const key of [hostKey,appKey]) assert.throws(()=>reg("query",key),"Existing user key");
  for(const name of ["Chrome","Chrome for Testing"])
    assert.ok(!fs.existsSync(path.join(process.env.LOCALAPPDATA,"Google",name,"User Data","Local State")),"Existing browser data");
  const info_cache={};
  for(const id of [config.dual.a,config.dual.b]) {
    fs.mkdirSync(path.join(profileRoot,id),{recursive:true});
    info_cache[id]={name:id};
  }
  fs.writeFileSync(path.join(profileRoot,"Local State"),JSON.stringify({profile:{info_cache}}),{flag:"wx"});
  reg("add",appKey,"/ve","/t","REG_SZ","/d",chrome);
  try {await transfer();}
  finally {
    reg("delete",appKey,"/f");
    if (fs.existsSync(path.join(root,"ChromeSwitch.Native.json"))) reg("delete",hostKey,"/f");
  }
})().catch(async err=>{
  console.error(err);
  if(port) try {console.error((await targets()).map(t=>[t.type,t.url.split("#")[0]]));} catch {}
  process.exitCode=1;
}).finally(stop);
