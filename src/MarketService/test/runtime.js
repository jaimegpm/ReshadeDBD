import assert from "node:assert/strict";
import { execFile, spawn } from "node:child_process";
import { mkdir, mkdtemp, unlink, writeFile } from "node:fs/promises";
import { randomBytes, generateKeyPairSync } from "node:crypto";
import { createServer } from "node:net";
import { resolve, join } from "node:path";
import { fileURLToPath } from "node:url";
import { setTimeout as delay } from "node:timers/promises";
import { promisify } from "node:util";
import { digest } from "../policy.js";

const root=fileURLToPath(new URL("../",import.meta.url));
const artifacts=resolve(root,"../../.artifacts/market-runtime");
await mkdir(artifacts,{recursive:true});
const work=await mkdtemp(join(artifacts,"test-"));
const config=join(work,"wrangler.json");
const key=generateKeyPairSync("rsa",{modulusLength:2048});
await writeFile(config,JSON.stringify({name:"reshadedbd-market-tests",main:join(root,"test/runtime-worker.js"),
  compatibility_date:"2026-10-01",compatibility_flags:["nodejs_compat"],workers_dev:false,
  vars:{NETWORK_KEY:"test-only",WEBHOOK_SECRET:"test-only",GITHUB_APP_ID:"1234567",GITHUB_INSTALLATION_ID:"9876543",
    GITHUB_PRIVATE_KEY:key.privateKey.export({format:"pem",type:"pkcs1"}),TEST_APP_PUBLIC_KEY:key.publicKey.export({format:"der",type:"spki"}).toString("base64")},
  d1_databases:[{binding:"DB",database_name:"market-tests",migrations_dir:join(root,"migrations")}]}));
function cli(args) {
  const child=spawn(process.execPath,[join(root,"node_modules/wrangler/bin/wrangler.js"),...args,"--config",config],
    {cwd:root,windowsHide:true,stdio:["pipe","pipe","pipe"],env:{...process.env,WRANGLER_SEND_METRICS:"false"}});
  let log="";
  child.stdout.on("data",b=>log=(log+b).slice(-2000));child.stderr.on("data",b=>log=(log+b).slice(-2000));
  const done=new Promise((yes,no)=>{child.on("exit",c=>yes(c));child.on("error",no);});
  return {child,done,log:()=>log};
}
const migrate=cli(["d1","migrations","apply","DB","--local","--persist-to",work,"-y"]);
if (await migrate.done !== 0) throw new Error(migrate.log());
const socket=createServer();
await new Promise(yes=>socket.listen(0,"127.0.0.1",yes));
const port=socket.address().port;await new Promise(yes=>socket.close(yes));
const worker=cli(["dev","--local","--ip","127.0.0.1","--port",String(port),"--persist-to",work,"--show-interactive-dev-session=false"]);
const base="http://127.0.0.1:"+port;
try {
  let ready=false;
  for (let i=0;i<60&&!ready;i++) {await delay(400);ready=(await fetch(base+"/v1/health").catch(()=>null))?.ok;}
  if (!ready) throw new Error("Local Worker did not start. "+worker.log());
  if (process.env.MARKET_DESKTOP_CHECKS) {
    const checks=resolve(process.env.MARKET_DESKTOP_CHECKS);
    const {stdout}=await promisify(execFile)("dotnet",[checks,"--market-intake",String(port)],{windowsHide:true,timeout:60000,maxBuffer:65536});
    console.log(stdout.trim());
  }
  const contents=Array.from({length:128},(_,ordinal)=>new TextEncoder().encode(("Techniques=\n;"+ordinal).padEnd(32768,"a")));
  const files=await Promise.all(contents.map(async(bytes,ordinal)=>({ordinal,relativePath:"Maps/Map "+ordinal+".ini",byteLength:bytes.length,sha256:await digest(bytes)})));
  assert.equal(new Set(files.map(f=>f.sha256)).size,128);
  const d={schemaVersion:1,title:"Capacity test",creatorName:"Test creator",relationship:"self",redistributionConfirmed:true,
    proposedAssignments:[],files};
  const id=crypto.randomUUID(),secret=randomBytes(32).toString("base64url");
  const call=async(method,path,body)=>{
    const r=await fetch(base+"/v1/submissions/"+id+path,{method,headers:{authorization:"Bearer "+secret},body});
    const value=await r.json();assert.ok(r.ok,JSON.stringify(value));return value;
  };
  await call("PUT","",JSON.stringify(d));
  const start=performance.now();
  for (let i=0;i<128;i+=2) await Promise.all([i,i+1].map(n=>call("PUT","/files/"+n,contents[n])));
  assert.equal((await call("GET","")).receivedOrdinals.length,128);
  assert.equal((await call("POST","/submit")).state,"pending");
  assert.equal((await call("POST","/submit")).state,"pending");
  console.log("Cloudflare runtime and D1 accepted 128 INIs, 4 MiB total, two uploads at a time, in "+((performance.now()-start)/1000).toFixed(1)+" s. The test review channel was isolated.");
} finally {
  worker.child.kill("SIGTERM");
  await Promise.race([worker.done,delay(2500)]);
  await unlink(config);
}
