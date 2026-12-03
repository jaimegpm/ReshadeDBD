import { repositoryId, ownerId } from "../inbox.js";

const repo = {id:repositoryId,private:true,owner:{id:ownerId},default_branch:"main"};
const empty = "0".repeat(40);
const refs = new Map([["heads/main",empty]]);
const trees = new Map();
const commits = new Map([[empty,{tree:{sha:empty}}]]);
const pulls = new Map();
const prefix = "/repos/jaimegpm/ReshadeDBD-Market-Review";
const text = new TextEncoder();
const bytes = s => Uint8Array.from(atob(s),x=>x.charCodeAt(0));
const objectId = async s => [...new Uint8Array(await crypto.subtle.digest("SHA-1",text.encode(s)))].map(c=>c.toString(16).padStart(2,"0")).join("");
let ownerKey;
async function authenticate(req,env) {
  const jwt = req.headers.get("authorization")?.split(" ")[1] ?? "";
  const [header,payload,signature] = jwt.split(".");
  if (!header || !payload || !signature) return false;
  const convert = s => bytes(s.replace(/-/g,"+").replace(/_/g,"/"));
  const claims = JSON.parse(new TextDecoder().decode(convert(payload)));
  if (String(claims.iss) !== env.GITHUB_APP_ID || claims.exp <= Date.now()/1000) return false;
  ownerKey ??= await crypto.subtle.importKey("spki",bytes(env.TEST_APP_PUBLIC_KEY),{name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},false,["verify"]);
  return crypto.subtle.verify("RSASSA-PKCS1-v1_5",ownerKey,convert(signature),text.encode(header+"."+payload));
}
export async function githubFetch(input,init,env) {
  const req = new Request(input,init);
  const url = new URL(req.url);
  if (url.hostname !== "api.github.com") throw new Error("The runtime test cannot access an external service.");
  const path = decodeURIComponent(url.pathname), method=req.method;
  const raw = await req.text(), body = raw ? JSON.parse(raw) : {};
  const send = (v,status=200) => Response.json(v,{status});
  const permissions={metadata:"read",contents:"write",pull_requests:"write"};
  if (path === "/app/installations/"+env.GITHUB_INSTALLATION_ID+"/access_tokens" && method === "POST") {
    if (!await authenticate(req,env)) return send({message:"Invalid test grant"},403);
    const audit=body.permissions?.metadata==="read" && Object.keys(body.permissions).length===1;
    if (!audit && (body.repository_ids?.[0]!==repositoryId || body.permissions?.contents!=="write" || body.permissions?.pull_requests!=="write"))
      return send({message:"Invalid token scope"},403);
    return send({token:audit?"ghs_meta_test":"ghs_local_test",expires_at:new Date(Date.now()+3600000).toISOString(),permissions:body.permissions,repository_selection:"selected"},201);
  }
  if (method==="GET" && ["/app","/app/hook/config","/app/installations"].includes(path)) {
    if (!await authenticate(req,env)) return send({message:"Invalid authentication"},403);
    if (path==="/app") return send({owner:{id:ownerId}});
    if (path==="/app/hook/config") return send({url:env.TEST_ORIGIN+"/v1/github",insecure_ssl:"0"});
    return send([{id:Number(env.GITHUB_INSTALLATION_ID),account:{id:ownerId},repository_selection:"selected",permissions}]);
  }
  if (method==="GET" && path==="/installation/repositories" && req.headers.get("authorization")==="Bearer ghs_meta_test")
    return send({total_count:1,repositories:[repo]});
  if (req.headers.get("authorization")?.toLowerCase() !== "bearer ghs_local_test" || !path.startsWith(prefix)) return send({message:"Unauthorized"},401);
  const route=path.slice(prefix.length);
  if (!route && method==="GET") return send(repo);
  if (route==="/git/blobs" && method==="POST") return send({sha:await objectId(body.content)},201);
  if (route.startsWith("/git/ref/") && method==="GET") {
    const ref=refs.get(route.slice(9));
    return ref ? send({object:{sha:ref}}) : send({message:"Not found"},404);
  }
  if (route==="/git/refs" && method==="POST") {refs.set(body.ref.slice(5),body.sha);return send({object:{sha:body.sha}},201);}
  if (route==="/git/trees" && method==="POST") {const sha=await objectId(raw);trees.set(sha,body.tree);return send({sha},201);}
  if (route.startsWith("/git/commits/") && method==="GET") return send(commits.get(route.slice(13)));
  if (route==="/git/commits" && method==="POST") {const sha=await objectId(raw);commits.set(sha,{tree:{sha:body.tree}});return send({sha},201);}
  if (route==="/contents/review.json" && method==="GET") {
    const tree=trees.get(commits.get(url.searchParams.get("ref")).tree.sha);
    const source=tree.find(e=>e.path==="review.json").content;
    return send({type:"file",encoding:"base64",size:text.encode(source).length,content:btoa(source)});
  }
  if (route==="/pulls" && method==="GET") return send([...pulls.values()].filter(pr=>"jaimegpm:"+pr.head.ref===url.searchParams.get("head")));
  if (route==="/pulls" && method==="POST") {
    const pr={number:pulls.size+1,state:"open",head:{ref:body.head,sha:refs.get("heads/"+body.head),repo},base:{ref:"main",repo},requested_reviewers:[]};
    pulls.set(pr.number,pr);return send(pr,201);
  }
  const pr=route.match(/^\/pulls\/([1-9][0-9]*)(?:\/(requested_reviewers|reviews))?$/);
  if (pr && pulls.has(Number(pr[1]))) {
    const p=pulls.get(Number(pr[1]));
    if (pr[2]==="requested_reviewers" && method==="POST" && body.reviewers[0]==="jaimegpm") {p.requested_reviewers=[{id:ownerId}];return send(p,201);}
    if (pr[2]==="reviews" && method==="GET") return send([]);
    if (!pr[2] && method==="GET") return send(p);
  }
  return send({message:"Unrecognized private review operation"},404);
}
