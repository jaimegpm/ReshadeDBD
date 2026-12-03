import { Inbox, repositoryId, ownerId, upstream } from "./inbox.js";
import { signedCatalog } from "./catalog.js";
import { Store } from "./store.js";
import { Problem, descriptor, digest, hmac, json, limits, opaque, readBytes, uuid, validateIni } from "./policy.js";

const route = /^\/v1\/submissions\/([a-f0-9-]{36})(?:\/(submit|files)(?:\/(0|[1-9][0-9]{0,2}))?)?$/;
const unavailable = () => new Problem(503, "unavailable", "The Market is temporarily unable to accept submissions.", 60);
const health = new WeakMap();
const utf8 = new TextEncoder();
function result(data, status = 200, retry = 0) {
  const headers = { "cache-control": "no-store", "x-content-type-options": "nosniff" };
  if (retry > 0) headers["retry-after"] = String(retry);
  return Response.json(data, { status, headers });
}
async function webhook(req, env, store, inbox, catalog) {
  const supplied = req.headers.get("x-hub-signature-256") ?? "", delivery = req.headers.get("x-github-delivery") ?? "";
  if (!env.WEBHOOK_SECRET || !/^sha256=[a-f0-9]{64}$/.test(supplied) || !/^[a-zA-Z0-9-]{8,80}$/.test(delivery)) throw opaque();
  const body = await readBytes(req, 524288);
  const key = await crypto.subtle.importKey("raw", utf8.encode(env.WEBHOOK_SECRET), { name: "HMAC", hash: "SHA-256" }, false, ["verify"]);
  const sig = Uint8Array.from(supplied.slice(7).match(/../g), b => parseInt(b, 16));
  if (!await crypto.subtle.verify("HMAC", key, sig, body)) throw opaque();
  const payload = json(body), event = req.headers.get("x-github-event");
  if (event === "ping") return result({ received: true });
  if (payload.repository?.id !== repositoryId || String(payload.installation?.id) !== String(env.GITHUB_INSTALLATION_ID)) throw opaque();
  if (!["pull_request", "pull_request_review"].includes(event)) return result({ received: true });
  if (await store.statement("SELECT 1 FROM deliveries WHERE delivery=?",delivery).first()) return result({ received: true });
  const pr = payload.pull_request;
  const branch = pr?.head?.ref ?? "", id = branch.slice("submissions/".length);
  if (branch.startsWith("submissions/") && uuid.test(id) && Number.isSafeInteger(pr.number) && pr.base?.repo?.id === repositoryId) {
    const row = await store.statement("SELECT * FROM submissions WHERE id=? AND pr=?",id,pr.number).first();
    if (row && (payload.sender?.id === ownerId || event === "pull_request")) await store.reconcile(row,inbox,catalog,true);
  }
  await store.statement("INSERT OR IGNORE INTO deliveries VALUES(?,?)",delivery,Date.now()+7*86400000).run();
  return result({ received: true });
}

export function service(env, dependencies = {}) {
  const inbox = dependencies.inbox ?? new Inbox(env), catalog = dependencies.catalog ?? signedCatalog;
  const store = new Store(env.DB, dependencies.now);
  async function ready(origin) {
    const current = health.get(env);
    if (current?.origin === origin && current.expires > Date.now()) {
      if (current.available) return;
      throw unavailable();
    }
    try {
      await inbox.ready(origin);
      health.set(env,{origin,available:true,expires:Date.now()+60000});
    } catch (e) {
      health.set(env,{origin,available:false,expires:Date.now()+10000});
      throw e;
    }
  }
  return {
    async fetch(req) {
      try {
        const url = new URL(req.url), path = url.pathname;
        if (url.search) throw opaque();
        if (path === "/v1/github" && req.method === "POST") return await webhook(req,env,store,inbox,catalog);
        if (!env.NETWORK_KEY || !env.WEBHOOK_SECRET) throw unavailable();
        if (path === "/v1/health" && req.method === "GET") {
          if (env.INTAKE_PAUSED === "true") throw unavailable();
          await store.statement("SELECT count(*) AS records FROM submissions WHERE 0").first();
          await ready(url.origin);
          return result({ service: "ReshadeDBD Market", schemaVersion: 1, ready: true });
        }
        const match = route.exec(path);
        if (!match || !uuid.test(match[1])) throw opaque();
        const [, id, action, ordinal] = match;
        const auth = req.headers.get("authorization")?.match(/^Bearer ([A-Za-z0-9_-]{43})$/);
        if (!auth) throw opaque();
        const receipt = await digest(id+"."+auth[1]), method = req.method;
        const network = await hmac(env.NETWORK_KEY, Math.floor(store.now()/86400000)+"."+(req.headers.get("CF-Connecting-IP") ?? "unavailable"));
        await store.throttle((method === "GET" ? "read:" : "write:")+network, method === "GET" ? 120 : 180,60000);
        if (method === "PUT" && !action) {
          if (!await store.row(id,receipt)) {
            if (env.INTAKE_PAUSED === "true") throw unavailable();
            await ready(url.origin);
          }
          const d = descriptor(json(await readBytes(req,limits.manifest)));
          const row = await store.reserve(id,receipt,d,await digest(JSON.stringify(d)),network);
          return result(await store.response(row));
        }
        const row = await store.requireRow(id,receipt);
        if (method === "GET" && !action) {
          try { await store.reconcile(row,inbox,catalog); } catch { }
          return result(await store.response(await store.requireRow(id,receipt)));
        }
        if (method === "DELETE" && !action) return result(await store.response(await store.withdraw(row)));
        if (row.state === "expired") throw new Problem(410,"expired","This draft expired. Submit it as a new pack.");
        if (method === "PUT" && action === "files" && ordinal !== undefined) {
          if (row.state !== "draft") throw new Problem(409,"sealed","This submission is already sealed.");
          const index = Number(ordinal), file = JSON.parse(row.descriptor).files[index];
          if (!file) throw new Problem(422,"undeclared_file","This file is not part of the draft.");
          const bytes = await readBytes(req,file.byteLength);
          if (bytes.length !== file.byteLength || await digest(bytes) !== file.sha256) throw new Problem(409,"hash_mismatch","The preset changed. Create a new draft with the current folder.");
          try { validateIni(bytes); }
          catch (e) { if (e instanceof Problem) e.relativePath = file.relativePath; throw e; }
          await store.upload(row,index,bytes,b => inbox.blob(b));
          return result(await store.response(await store.requireRow(id,receipt)));
        }
        if (method === "POST" && action === "submit" && ordinal === undefined) {
          await readBytes(req, 0);
          const response = await store.seal(row,inbox);
          return result(await store.response(response.row),response.code,response.code === 202 ? 4 : 0);
        }
        throw opaque();
      } catch (e) {
        const error = upstream(e);
        return result({ code: error.code, message: error.message, relativePath: error.relativePath, retryAfter: error.retry || undefined },error.status,error.retry);
      }
    },
    async scheduled() {
      await store.cleanup();
      const rows = (await store.statement("SELECT * FROM submissions WHERE state IN ('finalizing','pending','changesRequested','approved') AND checked<? AND lease<=? ORDER BY checked LIMIT 3",
        store.now()-60000,store.now()).all()).results;
      for (const row of rows) {
        try {
          if (row.state === "finalizing") {
            await store.statement("UPDATE submissions SET checked=? WHERE id=?",store.now(),row.id).run();
            await store.seal(row,inbox);
          } else await store.reconcile(row,inbox,catalog,true);
        } catch { }
      }
    }
  };
}
export default {
  fetch(req,env) { return service(env).fetch(req); },
  scheduled(_event,env,ctx) { ctx.waitUntil(service(env).scheduled()); }
};
