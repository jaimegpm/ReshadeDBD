import { createPrivateKey } from "node:crypto";
import { createAppAuth } from "@octokit/auth-app";
import { request } from "@octokit/request";
import { Problem, digest, hash, uuid } from "./policy.js";

export const repositoryId = 1481553702, ownerId = 168587540;
export const catalogOrigin = "https://jaimegpm.github.io/ReshadeDBD-Market/";
const owner = "jaimegpm", repo = "ReshadeDBD-Market-Review";
const grant = { contents: "write", pull_requests: "write" };
const authorities = new WeakMap();
const gitSha = /^[a-f0-9]{40}$/;
const encoder = new TextEncoder();
const privateHeaders = token => ({authorization:"Bearer "+token,"x-github-api-version":"2022-11-28","user-agent":"ReshadeDBD-Market"});
export function exactInstallations(entries, installationId) {
  const i = entries[0], p = i?.permissions;
  return entries.length === 1 && i.id === Number(installationId) && i.account?.id === ownerId && i.repository_selection === "selected" && !i.suspended_at &&
    p?.contents === "write" && p.pull_requests === "write" && Object.keys(p).every(k=>["metadata","contents","pull_requests"].includes(k));
}
const bytesToBase64 = bytes => {
  let value = "";
  for (let i = 0; i < bytes.length; i += 8192) value += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(value);
};
const plain = value => String(value).replace(/[\r\n]/g, " ").replace(/@/g, "[at]");

export function reviewData(packId, submission) {
  return JSON.stringify({ schemaVersion: 1, packId, submission }, null, 2) + "\n";
}
export class Inbox {
  constructor(env) {
    this.env = env;
  }
  authority() {
    const env = this.env;
    if (!env.GITHUB_APP_ID || !env.GITHUB_INSTALLATION_ID || !env.GITHUB_PRIVATE_KEY) throw new Error("Missing GitHub App bindings.");
    if (!authorities.has(env)) {
      const privateKey = createPrivateKey(env.GITHUB_PRIVATE_KEY).export({ type: "pkcs8", format: "pem" });
      authorities.set(env, createAppAuth({ appId: env.GITHUB_APP_ID, privateKey }));
    }
    return authorities.get(env);
  }
  async api(method, resource, data = {}) {
    const { token } = await this.authority()({ type: "installation", installationId: Number(this.env.GITHUB_INSTALLATION_ID),
      repositoryIds: [repositoryId], permissions: grant });
    const result = await request(method + " /repos/{owner}/{repo}" + resource, { owner, repo, ...data, headers: privateHeaders(token),
      request: { signal: AbortSignal.timeout(14000) } });
    return result.data;
  }
  async ready(origin) {
    const auth = this.authority(), installId = Number(this.env.GITHUB_INSTALLATION_ID);
    const app = await auth({type:"app"});
    const options = {headers:privateHeaders(app.token),request:{signal:AbortSignal.timeout(12000)}};
    const [installations, hook, registration] = await Promise.all([request("GET /app/installations",{...options,per_page:2}),
      request("GET /app/hook/config",options),request("GET /app",options)]);
    if (!exactInstallations(installations.data,installId) || registration.data.owner?.id !== ownerId || hook.data.url !== origin+"/v1/github" ||
        String(hook.data.insecure_ssl) !== "0") throw new Error("Review integration permissions or webhook scope changed.");
    const audit = await auth({type:"installation",installationId:installId,permissions:{metadata:"read"}});
    const accessible = await request("GET /installation/repositories",{headers:privateHeaders(audit.token),per_page:2,request:{signal:AbortSignal.timeout(12000)}});
    if (accessible.data.total_count !== 1 || accessible.data.repositories[0]?.id !== repositoryId || !accessible.data.repositories[0]?.private)
      throw new Error("The integration must be limited to the private inbox.");
    const r = await this.api("GET", "");
    if (r.id !== repositoryId || !r.private || r.owner.id !== ownerId || r.default_branch !== "main") throw new Error("Invalid inbox binding.");
  }
  async blob(bytes) {
    const b = await this.api("POST", "/git/blobs", { encoding: "base64", content: bytesToBase64(bytes) });
    if (!gitSha.test(b.sha)) throw new Error("Invalid Git object.");
    return b.sha;
  }
  async file(ref, path) {
    const result = await this.api("GET", "/contents/{path}", { ref, path });
    if (result.type !== "file" || result.encoding !== "base64" || result.size > 262144) throw new Error("Invalid review document.");
    return Uint8Array.from(atob(result.content.replace(/\s/g, "")), c => c.charCodeAt(0));
  }
  async finalize(row, files) {
    const submission = JSON.parse(row.descriptor), branch = "submissions/" + row.id;
    const document = reviewData(row.pack_id, submission);
    let ref;
    try { ref = await this.api("GET", "/git/ref/{ref}", { ref: "heads/" + branch }); }
    catch (e) { if (e.status !== 404) throw e; }
    if (!ref) {
      const base = await this.api("GET", "/git/ref/{ref}", { ref: "heads/main" });
      const baseCommit = await this.api("GET", "/git/commits/{commit_sha}", { commit_sha: base.object.sha });
      const tree = files.map(f => ({ path: "files/" + submission.files[f.ordinal].relativePath, mode: "100644", type: "blob", sha: f.blob }));
      tree.push({ path: "review.json", mode: "100644", type: "blob", content: document });
      const created = await this.api("POST", "/git/trees", { base_tree: baseCommit.tree.sha, tree });
      const commit = await this.api("POST", "/git/commits", { message: "Submit preset pack for review", tree: created.sha, parents: [base.object.sha],
        author: { name: owner, email: ownerId + "+" + owner + "@users.noreply.github.com" } });
      try { ref = await this.api("POST", "/git/refs", { ref: "refs/heads/" + branch, sha: commit.sha }); }
      catch (e) {
        if (e.status !== 422) throw e;
        ref = await this.api("GET", "/git/ref/{ref}", { ref: "heads/" + branch });
      }
    }
    const prs = await this.api("GET", "/pulls", { head: owner + ":" + branch, base: "main", state: "all", per_page: 2 });
    if (prs.length > 1) throw new Error("Ambiguous review.");
    let pr = prs[0];
    if (!pr) {
      if (await digest(await this.file(ref.object.sha, "review.json")) !== await digest(encoder.encode(document)))
        throw new Error("Review data changed during finalization.");
      const summary = ["A desktop contributor submitted a pack for private review.", "",
        "    Pack: " + plain(submission.title), "    Creator: " + plain(submission.creatorName),
        "    Relationship: " + submission.relationship, "    Declared source: " + plain(submission.sourceUrl ?? "Original work"),
        "    Redistribution confirmed: yes", "    Presets: " + files.length, "    Total bytes: " + row.size,
        "    Proposed map assignments: " + submission.proposedAssignments.length,
        "", "Review the complete inventory, digests and mappings in review.json. Only explicitly marked public notes reach the contributor."].join("\n");
      try {
        pr = await this.api("POST", "/pulls", { title: "Review " + plain(submission.title), body: summary, head: branch, base: "main", maintainer_can_modify: false });
      } catch (e) {
        if (e.status !== 422) throw e;
        const found = await this.api("GET", "/pulls", { head: owner + ":" + branch, base: "main", state: "all", per_page: 2 });
        if (found.length !== 1) throw e;
        pr = found[0];
      }
    }
    this.checkPr(pr, branch);
    if (pr.state === "open" && !pr.requested_reviewers?.some(r => r.id === ownerId))
      await this.api("POST", "/pulls/{pull_number}/requested_reviewers", { pull_number: pr.number, reviewers: [owner] });
    return { pr: pr.number, head: pr.head.sha };
  }
  checkPr(pr, branch) {
    if (pr.base.repo.id !== repositoryId || pr.head.repo?.id !== repositoryId || pr.base.ref !== "main" || pr.head.ref !== branch || !gitSha.test(pr.head.sha))
      throw new Error("Private review does not match the submission.");
  }
  async decision(row, readCatalog) {
    const pr = await this.api("GET", "/pulls/{pull_number}", { pull_number: row.pr });
    this.checkPr(pr, "submissions/" + row.id);
    const reviews = [];
    for (let page = 1; page <= 4; page++) {
      const batch = await this.api("GET", "/pulls/{pull_number}/reviews", { pull_number: row.pr, page, per_page: 100 });
      reviews.push(...batch);
      if (batch.length < 100) break;
      if (page === 4) throw new Error("Review history requires owner attention.");
    }
    const latest = reviews.filter(r => r.user?.id === ownerId && r.commit_id === pr.head.sha &&
      ["APPROVED", "CHANGES_REQUESTED", "DISMISSED"].includes(r.state)).sort((a,b) => b.id - a.id)[0];
    const result = { state: "pending", head: pr.head.sha, message: null, publicId: null, revision: null };
    if (!latest || latest.state === "DISMISSED") return result;
    const message = (latest.body ?? "").match(/^Public note:\s*([^\r\n]{1,320})\s*$/im)?.[1]?.trim();
    if (message && !/[\p{Cc}\p{Cf}]/u.test(message)) result.message = message;
    if (latest.state === "CHANGES_REQUESTED") {
      result.state = pr.state === "closed" && /^Market decision: reject\s*$/im.test(latest.body ?? "") ? "rejected" : "changesRequested";
      return result;
    }
    result.state = "approved";
    const bytes = await this.file(pr.head.sha, "review.json");
    const reviewed = JSON.parse(new TextDecoder().decode(bytes));
    if (!uuid.test(reviewed.packId ?? "")) return result;
    const digestOfReview = await digest(bytes);
    let published;
    try { published = (await readCatalog()).packs.find(p => p.id === reviewed.packId && p.reviewDigest === digestOfReview && hash.test(p.revisionId)); }
    catch { return result; }
    if (published) {
      const marker = "Market publication: " + [pr.head.sha,published.id,published.revisionId,digestOfReview].join(" ");
      for (let page = 1; page <= 4; page++) {
        const comments = await this.api("GET","/issues/{issue_number}/comments",{ issue_number: row.pr, page, per_page: 100 });
        if (comments.some(c => c.user?.id === ownerId && c.body === marker)) {
          Object.assign(result, { state: "published", publicId: published.id, revision: published.revisionId });
          break;
        }
        if (comments.length < 100) break;
      }
    }
    return result;
  }
}

export function upstream(e) {
  if (e instanceof Problem) return e;
  const throttle = e.status === 429 || (e.status === 403 && (e.response?.headers?.["retry-after"] || e.response?.headers?.["x-ratelimit-remaining"] === "0"));
  return new Problem(503, throttle ? "upstream_busy" : "unavailable", "The Market service is temporarily unavailable. Try again shortly.",
    throttle ? Math.min(3600, Number(e.response?.headers?.["retry-after"]) || 60) : 20);
}
