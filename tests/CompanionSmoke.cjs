// This test only runs on a disposable GitHub-hosted Windows runner. No real profiles.
const {spawn, execFileSync} = require("node:child_process");
const {pathToFileURL} = require("node:url");
const {createServer} = require("node:net");
const fs = require("node:fs");
const path = require("node:path");
const {randomUUID,createHash} = require("node:crypto");
const assert = require("node:assert/strict");
const {setTimeout:delay} = require("node:timers/promises");
assert.equal(process.platform,"win32");
assert.equal(process.env.RUNNER_ENVIRONMENT,"github-hosted");
const chrome = process.argv[2];
const ext = path.resolve("extensions/chromeswitch-companion");
const root = fs.mkdtempSync(path.join(process.env.RUNNER_TEMP,"ChromeSwitch smoke "));
const profile = path.join(root,"User Data");
const extension = path.join(root,"companion");
fs.cpSync(ext,extension,{recursive:true});
const manifest=require(path.join(extension,"manifest.json"));
const origin = createHash("sha256").update(Buffer.from(manifest.key,"base64")).digest().subarray(0,16)
  .toString("hex").split("").map(x=>String.fromCharCode(97+parseInt(x,16))).join("");
// Grant the two opt-in permissions in the disposable copy instead of interacting
// with a browser prompt. All JS and native code is unchanged.
manifest.permissions.push(...manifest.optional_permissions);
delete manifest.optional_permissions;
fs.writeFileSync(path.join(extension,"manifest.json"),JSON.stringify(manifest));
const exe = path.join(root,"ChromeSwitch.exe");
fs.copyFileSync("artifacts/publish/win-x64/ChromeSwitch.exe",exe);
const marker=path.join(root,"ChromeSwitch.Connect.html");
fs.writeFileSync(marker,"<!doctype html><title>ChromeSwitch</title>");
const native=path.join(root,"ChromeSwitch.Native.json");
const name="app.chromeswitch.companion";
fs.writeFileSync(native,JSON.stringify({name,description:"ChromeSwitch",path:exe,type:"stdio",
  allowed_origins:["chrome-extension://"+origin+"/"]}));
const registry="HKCU\\Software\\Google\\Chrome\\NativeMessagingHosts\\"+name;
const reg=(...args)=>execFileSync("reg.exe",args,{stdio:"ignore"});
const args=["--enable-logging=stderr","--remote-debugging-port=0","--user-data-dir="+profile,"--no-first-run","--no-default-browser-check",
  "--disable-extensions-except="+extension,"--load-extension="+extension,
  "--disable-background-networking","--host-resolver-rules=MAP * ~NOTFOUND"];
const children=[];
function launch(...extra) {
  // Start the first profile with one ordinary tab. The handoff page closes
  // itself after each receipt. Later requests use the regular Chrome CLI.
  const startup = children.length === 0
    ? [...args, ...extra, "about:blank"]
    : ["--user-data-dir="+profile, ...extra];
  const process=spawn(chrome,startup,{stdio:["ignore","ignore","inherit"]});
  process.on("exit",(code,signal)=>console.log("Chrome process exited",process.pid,code,signal));
  children.push(process);
  return process;
}
const frame=obj=>{
  const body=Buffer.from(JSON.stringify(obj));
  const size=Buffer.alloc(4);size.writeUInt32LE(body.length);
  return Buffer.concat([size,body]);
};
function delivery(job) {
  return new Promise((resolve,reject)=>{
    const ticket=randomUUID().replaceAll("-","");
    const server=createServer(client=>{
      console.log("Native process connected");
      client.on("error",reject);
      let buffer=Buffer.alloc(0);
      client.on("data",part=>{
        buffer=Buffer.concat([buffer,part]);
        if (buffer.length < 4 || buffer.length<4+buffer.readUInt32LE()) return;
        clearTimeout(timer);
        const reply=JSON.parse(buffer.subarray(4).toString());
        client.end(frame(true));
        server.close();
        console.log("Browser receipt",reply);
        try {
          assert.equal(reply.error,null);
          assert.equal(reply.unavailable,false);
          assert.equal(reply.bound,Boolean(job.bind));
          assert.equal(reply.failed,0);
          assert.equal(reply.skipped,0);
          assert.equal(reply.opened + reply.reused,job.urls.length);
          resolve(reply);
        } catch (error) { reject(error); }
      });
      client.write(frame(job));
    });
    const timer=setTimeout(async ()=>{
      try {
        const port=Number(fs.readFileSync(path.join(profile,"DevToolsActivePort"),"utf8").split("\n")[0]);
        const pages=await (await fetch("http://127.0.0.1:"+port+"/json/list")).json();
        console.log("Disposable test pages",pages.map(p=>[p.type,p.title,p.url.split("#")[0]]));
      } catch (err) { console.error(err.message); }
      server.close();
      reject(Error("Chrome did not confirm the test job for "+job.profile));
    },25000);
    server.on("error",reject);
    server.listen("\\\\.\\pipe\\ChromeSwitch-"+ticket,()=>{
      launch("--profile-directory="+job.profile,pathToFileURL(marker).href+"#"+ticket);
    });
  });
}
async function smoke() {
  const job={profile:"Default",policy:"Focus",urls:["https://one.example/a","https://two.example/b"],slot:0};
  const binding=await delivery({...job,bind:true,urls:[]});
  assert.equal(binding.failed,0);
  await delay(750);
  assert.equal((await delivery(job)).opened,2);
  await delay(750);
  assert.equal((await delivery(job)).reused,2);
  assert.equal((await delivery({...job,layout:"Half",urls:job.urls.slice(0,1)})).opened,1);
  const second={...job,profile:"Profile 1",slot:1};
  assert.equal((await delivery({...second,bind:true,urls:[]})).failed,0);
  assert.equal((await delivery(second)).opened,2);
  console.log("Packaged Windows host + two Chrome profiles passed");
}
(async()=>{
  let exists=true;
  try {reg("query",registry);} catch {exists=false;}
  assert.ok(!exists,"Will not overwrite an existing host");
  reg("add",registry,"/ve","/t","REG_SZ","/d",native);
  try {await smoke();}
  finally {
    reg("delete",registry,"/f");
    for(const child of children) if (child.exitCode===null) child.kill();
  }
})().catch(e=>{ console.error(e);process.exitCode=1; });
