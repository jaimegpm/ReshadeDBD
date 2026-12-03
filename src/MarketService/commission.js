import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { createServer } from "node:http";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { join, resolve } from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { createAppAuth } from "@octokit/auth-app";
import { request } from "@octokit/request";
import { ownerId, repositoryId, exactInstallations } from "./inbox.js";

const root = fileURLToPath(new URL(".",import.meta.url));
const system = resolve(root,"../../.artifacts/market-commission");
const wrangler = join(root,"node_modules/wrangler/bin/wrangler.js");
const args = process.argv.slice(2);
const settings = "ReshadeDBD-Market-Review";
function run(command,parameters,input) {
  return new Promise((ok,fail) => {
    const p = spawn(command,parameters,{ cwd:root,windowsHide:true,stdio:["pipe","pipe","pipe"] });
    let stdout="",stderr="";
    p.stdout.on("data",b => stdout+=b);
    p.stderr.on("data",b => stderr+=b);
    p.on("error",fail);
    p.on("exit",code => code === 0 ? ok(stdout) : fail(new Error(input ? "Cloudflare could not store the private bindings." : (stderr||stdout).slice(-1800))));
    p.stdin.end(input);
  });
}
const cf = (...args) => run(process.execPath,[wrangler,...args]);
const escape = s => s.replace(/&/g,"&amp;").replace(/'/g,"&#39;").replace(/</g,"&lt;").replace(/>/g,"&gt;");
async function newRegistration(origin) {
  const state=randomBytes(32).toString("base64url");
  let base,resolveCode,rejectCode;
  const code=new Promise((yes,no) => {resolveCode=yes;rejectCode=no;});
  const server=createServer((req,res) => {
    res.setHeader("cache-control","no-store");
    res.setHeader("referrer-policy","no-referrer");
    if (req.method !== "GET" || req.headers.host !== new URL(base).host) {res.writeHead(400).end();return;}
    const url=new URL(req.url,base);
    if (url.pathname === "/start" && url.searchParams.get("state") === state) {
      const manifest={ name:"ReshadeDBD Market Review",url:"https://github.com/jaimegpm/ReshadeDBD",public:false,
        redirect_url:base+"/callback",hook_attributes:{url:origin+"/v1/github",active:true},
        default_permissions:{contents:"write",pull_requests:"write"},default_events:["pull_request","pull_request_review"] };
      res.setHeader("content-type","text/html; charset=utf-8");
      res.setHeader("content-security-policy","default-src 'none'; form-action https://github.com; base-uri 'none'; frame-ancestors 'none'");
      res.end("<!doctype html><title>ReshadeDBD Market</title><h1>Register the private review integration</h1><p>Sign in as jaimegpm. Install it only on ReshadeDBD-Market-Review.</p><form method='post' action='https://github.com/settings/apps/new?state="+state+"'><input type='hidden' name='manifest' value='"+escape(JSON.stringify(manifest))+"'><button>Continue to GitHub</button></form>");
    } else if (url.pathname === "/callback" && url.searchParams.get("state") === state && /^[a-zA-Z0-9_-]{8,200}$/.test(url.searchParams.get("code")??"")) {
      resolveCode(url.searchParams.get("code"));res.end("Registration received. Continue with the installation URL in the terminal.");
    } else res.writeHead(404).end();
  });
  server.on("error",rejectCode);
  await new Promise(yes => server.listen(0,"127.0.0.1",yes));
  base="http://127.0.0.1:"+server.address().port;
  console.log("Open this local page to authorize the GitHub App:\n"+base+"/start?state="+state);
  const timeout=setTimeout(() => rejectCode(new Error("Registration timed out.")),15*60000);
  let app;
  try { app=(await request("POST /app-manifests/{code}/conversions",{code:await code})).data; }
  finally {clearTimeout(timeout);server.close();}
  if (app.owner.id !== ownerId || app.permissions.contents !== "write" || app.permissions.pull_requests !== "write")
    throw new Error("The new GitHub App has an unexpected owner or permission.");
  console.log("Choose Only select repositories, then "+settings+":\nhttps://github.com/apps/"+app.slug+"/installations/new");
  return {appId:String(app.id),pem:app.pem,webhook:app.webhook_secret};
}
async function installation(app) {
  const auth=createAppAuth({appId:app.appId,privateKey:app.pem});
  const appToken=(await auth({type:"app"})).token;
  const headers={authorization:"Bearer "+appToken};
  for (let attempt=0;attempt<120;attempt++) {
    const entries=(await request("GET /app/installations",{headers,per_page:2})).data;
    if (!entries.length) {await delay(4000);continue;}
    const i=entries[0];
    if (!exactInstallations(entries,i.id))
      throw new Error("Limit the App to this owner, the private review repository and the requested permissions.");
    const token=(await auth({type:"installation",installationId:i.id,permissions:{metadata:"read"}})).token;
    const accessible=(await request("GET /installation/repositories",{headers:{authorization:"Bearer "+token},per_page:2})).data;
    if (accessible.total_count!==1 || accessible.repositories[0].id!==repositoryId || !accessible.repositories[0].private)
      throw new Error("The GitHub App must have access only to the private review repository.");
    return String(i.id);
  }
  throw new Error("GitHub App installation timed out.");
}
async function main() {
  if (args.some(a=>a!=="--existing-app")) throw new Error("Use npm run commission, or add -- --existing-app for a previously registered App.");
  await mkdir(system,{recursive:true});
  const list=async()=>JSON.parse(await cf("d1","list","--json"));
  let database=(await list()).find(d=>d.name==="reshadedbd-market");
  if (!database) {
    await cf("d1","create","reshadedbd-market","--no-update-config","--location","weur");
    database=(await list()).find(d=>d.name==="reshadedbd-market");
  }
  if (!database?.uuid) throw new Error("Cloudflare did not confirm the D1 database.");
  const config=JSON.parse(await readFile(join(root,"wrangler.jsonc"),"utf8"));
  delete config.$schema;config.main=join(root,"worker.js");
  config.d1_databases[0].database_id=database.uuid;config.d1_databases[0].migrations_dir=join(root,"migrations");
  const file=join(system,"wrangler.json");
  await writeFile(file,JSON.stringify(config));
  await cf("d1","migrations","apply","DB","--remote","-y","--config",file);
  const deployed=await cf("deploy","--config",file);
  const origin=deployed.match(/https:\/\/reshadedbd-market\.[a-z0-9-]+\.workers\.dev/i)?.[0];
  if (!origin) throw new Error("Enable a workers.dev subdomain for this account, then retry.");
  const secrets=JSON.parse(await cf("secret","list","--config",file));
  if (args.includes("--existing-app") || !["GITHUB_APP_ID","GITHUB_INSTALLATION_ID","GITHUB_PRIVATE_KEY","NETWORK_KEY","WEBHOOK_SECRET"].every(n=>secrets.some(s=>s.name===n))) {
    const app=args.includes("--existing-app") ? {appId:process.env.MARKET_APP_ID,pem:process.env.MARKET_APP_PEM,webhook:process.env.MARKET_WEBHOOK_SECRET} : await newRegistration(origin);
    if (!app.appId||!app.pem||!app.webhook) throw new Error("Load MARKET_APP_ID, MARKET_APP_PEM and MARKET_WEBHOOK_SECRET from the owner's secret store.");
    const installationId=await installation(app);
    const bindings={GITHUB_APP_ID:app.appId,GITHUB_INSTALLATION_ID:installationId,GITHUB_PRIVATE_KEY:app.pem,WEBHOOK_SECRET:app.webhook};
    if (!secrets.some(s=>s.name==="NETWORK_KEY")) bindings.NETWORK_KEY=randomBytes(32).toString("base64url");
    await run(process.execPath,[wrangler,"secret","bulk","--config",file],JSON.stringify(bindings));
  }
  const publisher=join(root,"../MarketPublisher/MarketPublisher.csproj");
  for (let attempt=0;attempt<15;attempt++) {
    const health=await fetch(origin+"/v1/health",{redirect:"error",signal:AbortSignal.timeout(8000)}).catch(()=>null);
    if (health?.ok && (await health.json()).ready) {
      console.log(await run("dotnet",["run","-c","Release","--project",publisher,"--","configure-intake",origin]));
      console.log("The signed catalog now advertises "+origin);
      return;
    }
    await delay(4000);
  }
  throw new Error("The Worker has not confirmed the private inbox. Repeat commissioning to verify it.");
}
try {await main();}
catch(e) {console.error(e.status ? "GitHub could not authorize this operation (HTTP "+e.status+")." : e.message);process.exitCode=1;}
