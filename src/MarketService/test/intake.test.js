import test from "node:test";
import assert from "node:assert/strict";
import { DatabaseSync } from "node:sqlite";
import { readFileSync, readdirSync } from "node:fs";
import { randomBytes, createPublicKey, verify } from "node:crypto";
import { service } from "../worker.js";
import { descriptor, digest, hmac, validateIni, relativePath, sourceAllowed } from "../policy.js";
import { Inbox, exactInstallations } from "../inbox.js";

const text = new TextEncoder();
const schema = readFileSync(new URL("../migrations/0001_intake.sql",import.meta.url),"utf8");
const neutral = text.encode("Techniques=\r\n");
const file = async (data, name = "Scenes/Neutral.ini") => ({ ordinal: 0, relativePath: name, byteLength: data.length, sha256: await digest(data) });
const draft = async (data = neutral) => ({
  schemaVersion: 1, title: "Test pack", creatorName: "Creator", relationship: "self", redistributionConfirmed: true,
  files: [await file(data)], proposedAssignments: [{mapId: "autohavenwreckers",fileOrdinal: 0}]
});
function db() {
  const sql = new DatabaseSync(":memory:");
  sql.exec("PRAGMA foreign_keys=ON");
  sql.exec(schema);
  return {
    prepare(statement) { return { bind(...args) { return {
      first: () => sql.prepare(statement).get(...args),
      all: () => ({results: sql.prepare(statement).all(...args)}),
      run: () => ({meta: sql.prepare(statement).run(...args)})
    }; } }; },
    batch(statements) { return statements.map(s => s.run()); }
  };
}
function host() {
  const env = { DB: db(), NETWORK_KEY: "local-tests", WEBHOOK_SECRET: "test-webhook", GITHUB_INSTALLATION_ID: "28" };
  let now = Date.now(), counter = 0, reviews = 0;
  const inbox = {
    async ready() {},
    async blob() { counter++; return "1".repeat(40); },
    async finalize() { reviews++; return {pr: 1,head: "a".repeat(40)}; },
    async decision() { return {state: "changesRequested",head: "a".repeat(40),message: "Confirm the source.",revision:null,publicId:null}; }
  };
  const app = service(env,{ inbox, now:() => now });
  const user = () => ({ id: crypto.randomUUID(), secret: randomBytes(32).toString("base64url") });
  async function send(user,method,endpoint = "",body,ip = "192.0.2.1") {
    const r = await app.fetch(new Request("https://intake.example/v1/submissions/"+user.id+endpoint,{
      method,headers:{authorization:"Bearer "+user.secret, "CF-Connecting-IP":ip},body: body instanceof Uint8Array ? body : body === undefined ? undefined : JSON.stringify(body)
    }));
    return { status:r.status,headers:r.headers,body:await r.json() };
  }
  return {env,app,user,send,inbox,step:ms => now+=ms,counts:() => [counter,reviews]};
}

test("the public contract uses identical signing, INI, source and manifest vectors in both languages",async () => {
  const vector=JSON.parse(readFileSync(new URL("../../MarketContracts/fixtures/wire.json",import.meta.url),"utf8"));
  const e=vector.envelope,pub=createPublicKey({key:Buffer.from(vector.publicKey,"base64"),format:"der",type:"spki"});
  const payload=Buffer.from(e.payload,"base64"),sig=Buffer.from(e.signature,"base64");
  assert.ok(verify("sha256",payload,{key:pub,dsaEncoding:"ieee-p1363"},sig));
  sig[0]^=1;assert.ok(!verify("sha256",payload,{key:pub,dsaEncoding:"ieee-p1363"},sig));
  const d=descriptor(vector.draft);assert.equal(d.files[0].sha256,await digest(vector.accepted[0]));
  for (const s of vector.validSources) assert.ok(sourceAllowed(s),s);
  for (const s of vector.rejectedSources) assert.ok(!sourceAllowed(s),s);
  for (const s of vector.accepted) validateIni(text.encode(s));
  for (const s of vector.rejected) assert.throws(()=>validateIni(text.encode(s)));
  assert.equal(vector.changesRequested.state,"changesRequested");
});
test("the bundled pack meets the service policy",() => {
  const folder = new URL("../../ReshadeDBD/Assets/Packs/KL/",import.meta.url);
  const files = readdirSync(folder).filter(n => n.toLowerCase().endsWith(".ini"));
  assert.ok(files.length > 10);
  for (const f of files) validateIni(readFileSync(new URL(encodeURIComponent(f),folder)));
});
test("neutral and numeric presets are accepted and runtime configuration is refused",async () => {
  assert.deepEqual(validateIni(neutral),[]);
  assert.deepEqual(validateIni(text.encode("Techniques=Color@Color.fx\nPreprocessorDefinitions=STEPS=4\n[Color.fx]\nValue=0.1,1e-3,-1,false")),["Color.fx"]);
  for (const input of ["[GENERAL]\nPresetPath=other\n","Techniques=\n[INPUT]\nA=2","Techniques=\nPreprocessorDefinitions=SOURCE=../other",
    "Techniques=\n[Color.fx]\nInput=texture.jpg", "Techniques=\nA=\0","Techniques=\nTechniques="])
    assert.throws(() => validateIni(text.encode(input)));
  for (const p of ["../A.ini","C:/A.ini","aux.ini","a/b .ini/../x.ini",".github/A.ini","A.ini:config","A.exe"]) assert.throws(() => relativePath(p));
  const d = await draft();
  assert.throws(() => descriptor({...d,relationship:"thirdParty"}));
  assert.throws(() => descriptor({...d,proposedAssignments:[{mapId:"unknown",fileOrdinal:0}]}));
  assert.throws(() => descriptor({...d,files:[d.files[0],{...d.files[0],ordinal:1,relativePath:d.files[0].relativePath.toUpperCase()}]}));
});
test("sealed proposal, lost responses and private tracking are idempotent",async () => {
  const h=host(),u=h.user(),d=await draft();
  assert.equal((await h.send(u,"PUT","",d)).body.state,"draft");
  assert.equal((await h.send(u,"PUT","",{...d,title:"Different"})).status,409);
  assert.equal((await h.send(u,"POST","/submit")).body.code,"missing_files");
  const wrong={...u,secret:h.user().secret};
  assert.deepEqual((await h.send(wrong,"GET")).body,(await h.send(h.user(),"GET")).body);
  assert.equal((await h.send(wrong,"PUT","",d)).status,404);
  for (let i=0;i<2;i++) assert.equal((await h.send(u,"PUT","/files/0",neutral)).status,200);
  assert.deepEqual((await h.send(u,"PUT","",d)).body.receivedOrdinals,[0]);
  assert.equal((await h.send(u,"POST","/submit")).status,201);
  assert.equal((await h.send(u,"POST","/submit")).status,200);
  assert.equal((await h.send(u,"DELETE")).status,409);
  assert.equal((await h.send(u,"PUT","/files/0",neutral)).status,409);
  const receipt=await h.send(u,"GET");
  assert.equal(receipt.body.state,"changesRequested");
  assert.equal(receipt.body.reviewerMessage,"Confirm the source.");
  assert.equal(receipt.headers.get("cache-control"),"no-store");
  assert.deepEqual(Object.keys(receipt.body).sort(),["reviewerMessage","state","submissionId","updatedAt"]);
  assert.deepEqual(h.counts(),[1,1]);
});
test("invalid bytes, cancelled and expired drafts",async () => {
  const h=host(),u=h.user(),broken=text.encode("Techniques=\n[INPUT]\nA=1"),d=await draft(broken);
  assert.equal((await h.send(u,"PUT","",d)).status,200);
  assert.equal((await h.send(u,"PUT","/files/1",broken)).status,422);
  assert.equal((await h.send(u,"PUT","/files/0",broken)).body.code,"invalid_ini");
  assert.equal((await h.send(u,"PUT","/files/0",neutral)).body.code,"hash_mismatch");
  assert.equal((await h.send(u,"DELETE")).body.state,"withdrawn");
  assert.equal((await h.send(u,"DELETE")).body.state,"withdrawn");
  const other=h.user();
  await h.send(other,"PUT","",await draft());
  h.step(8*86400000);
  assert.equal((await h.send(other,"GET")).body.state,"expired");
  assert.equal((await h.send(other,"POST","/submit")).status,410);
});
test("global and hourly quotas survive retries and a paused intake",async () => {
  const h=host(), d=await draft(),u=h.user();
  for (let i=0;i<4;i++) assert.equal((await h.send(u,"PUT","",d)).status,200);
  assert.equal((await h.send(h.user(),"PUT","",d)).status,200);
  assert.equal((await h.send(h.user(),"PUT","",d)).status,200);
  assert.equal((await h.send(h.user(),"PUT","",d)).status,429);
  h.env.INTAKE_PAUSED="true";
  assert.equal((await h.send(h.user(),"PUT","",d)).status,503);
  assert.equal((await h.send(u,"PUT","",d)).status,200);
  h.env.INTAKE_PAUSED="false";
  h.step(3600000);
  assert.equal((await h.send(h.user(),"PUT","",d)).status,200);
});
test("an interrupted PR write can be reconciled without a duplicate",async () => {
  const h=host(),u=h.user(),d=await draft();
  await h.send(u,"PUT","",d); await h.send(u,"PUT","/files/0",neutral);
  const open=h.inbox.finalize; h.inbox.finalize=async () => { throw Error("offline"); };
  assert.equal((await h.send(u,"POST","/submit")).status,503);
  assert.equal((await h.send(u,"GET")).body.state,"finalizing");
  h.inbox.finalize=open;
  await h.app.scheduled();
  assert.equal((await h.send(u,"POST","/submit")).body.state,"pending");
  assert.deepEqual(h.counts(),[1,1]);
});
test("webhook verifies the original bytes and deduplicates signed deliveries",async () => {
  const h=host(),payload=JSON.stringify({repository:{id:1481553702},installation:{id:28},pull_request:{number:1,head:{ref:"unknown"}}});
  const headers={"x-github-delivery":"test-delivery-1","x-github-event":"pull_request","x-hub-signature-256":"sha256="+await hmac(h.env.WEBHOOK_SECRET,payload)};
  async function post(body) {return h.app.fetch(new Request("https://intake.example/v1/github",{method:"POST",headers,body}));}
  assert.equal((await post(payload+" ")).status,404);
  assert.equal((await post(payload)).status,200);
  assert.equal((await post(payload)).status,200);
});
test("publication needs an owner review of the current head, a signed listing and a verified delivery marker",async () => {
  const inbox = new Inbox({}), id=crypto.randomUUID(),head="a".repeat(40),packId=crypto.randomUUID(),revision="b".repeat(64);
  const bytes=text.encode(JSON.stringify({packId})),reviewDigest=await digest(bytes);
  inbox.file=async () => bytes;
  const repo={id:1481553702},pr={head:{sha:head,ref:"submissions/"+id,repo},base:{ref:"main",repo},state:"open"};
  const review={user:{id:168587540},commit_id:head,state:"APPROVED",id:2,body:""};
  const comment={user:{id:168587540},body:"Market publication: "+[head,packId,revision,reviewDigest].join(" ")};
  let comments=[],reviews=[review],published=[];
  inbox.api=async (_,path) => path.endsWith("/reviews") ? reviews : path.endsWith("/comments") ? comments : pr;
  const state=async () => (await inbox.decision({id,pr:1},async () => ({packs:published}))).state;
  assert.equal(await state(),"approved");
  published=[{id:packId,reviewDigest,revisionId:revision}];
  assert.equal(await state(),"approved");
  comments=[comment]; assert.equal(await state(),"published");
  reviews=[{...review,user:{id:21}}]; assert.equal(await state(),"pending");
  reviews=[{...review,commit_id:"aaff"}]; assert.equal(await state(),"pending");
  reviews=[{...review,state:"CHANGES_REQUESTED",body:"Market decision: reject\nPublic note: Check the creator."}];
  assert.equal(await state(),"changesRequested");
  pr.state="closed"; assert.equal(await state(),"rejected");
});
test("the installation must remain scoped to the owner's private review workflow",() => {
  const i={id:12,account:{id:168587540},repository_selection:"selected",permissions:{metadata:"read",contents:"write",pull_requests:"write"}};
  assert.ok(exactInstallations([i],12));
  assert.ok(!exactInstallations([{...i,repository_selection:"all"}],12));
  assert.ok(!exactInstallations([{...i,permissions:{...i.permissions,workflows:"write"}}],12));
  assert.ok(!exactInstallations([i,i],12));
  assert.ok(!exactInstallations([{...i,account:{id:123}}],12));
});
test("published history survives a listing withdrawal and terminal receipts expire after retention",async () => {
  const h=host(),u=h.user();
  await h.send(u,"PUT","",await draft());
  await h.send(u,"PUT","/files/0",neutral);
  await h.send(u,"POST","/submit");
  h.inbox.decision=async row=>({state:"published",head:row.head,message:null,publicId:crypto.randomUUID(),revision:"e".repeat(64)});
  assert.equal((await h.send(u,"GET")).body.state,"published");
  h.step(86400000);
  h.inbox.decision=async()=>{throw new Error("Historical publication must stay terminal.");};
  assert.equal((await h.send(u,"GET")).body.state,"published");
  h.step(180*86400000);await h.app.scheduled();
  assert.equal((await h.send(u,"GET")).status,404);
});
