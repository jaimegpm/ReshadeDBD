import { Problem, opaque } from "./policy.js";
import { timingSafeEqual } from "node:crypto";
import { Buffer } from "node:buffer";

const conflict = (message, code = "conflict") => new Problem(409, code, message);
export class Store {
  constructor(db, now = Date.now) { this.db = db; this.now = now; }
  statement(sql, ...params) { return this.db.prepare(sql).bind(...params); }
  async row(id, receipt) {
    const row = await this.statement("SELECT * FROM submissions WHERE id=?",id).first();
    const actual = Buffer.from(row?.receipt ?? "0".repeat(64),"ascii"), candidate = Buffer.from(receipt,"ascii");
    const valid = candidate.length === actual.length && timingSafeEqual(candidate,actual);
    return valid && row ? row : null;
  }
  async requireRow(id, receipt) {
    let row = await this.row(id, receipt);
    if (!row) throw opaque();
    if (row.state === "draft" && row.expires <= this.now()) {
      await this.statement("UPDATE submissions SET state='expired', updated=? WHERE id=? AND state='draft' AND expires<=?", this.now(), id, this.now()).run();
      row = await this.row(id, receipt);
    }
    return row;
  }
  async response(row) {
    const r = { submissionId: row.id, state: row.state, updatedAt: new Date(row.updated).toISOString() };
    if (row.state === "draft" || row.state === "finalizing") {
      r.expiresAt = new Date(row.expires).toISOString();
      r.receivedOrdinals = (await this.statement("SELECT ordinal FROM files WHERE id=? AND blob IS NOT NULL ORDER BY ordinal", row.id).all()).results.map(f => f.ordinal);
    }
    if (row.message) r.reviewerMessage = row.message;
    if (row.state === "published") Object.assign(r, { publicPackId: row.public_id, publicRevisionId: row.public_revision });
    return r;
  }
  async throttle(bucket, limit, window) {
    const slot = Math.floor(this.now()/window);
    const r = await this.statement("INSERT INTO quotas VALUES (?,1,0,?) ON CONFLICT(bucket) DO UPDATE SET count=count+1 WHERE count<? RETURNING count",
      bucket+":"+slot, (slot+2)*window, limit).first();
    if (!r) throw new Problem(429, "rate_limited", "Too many requests. Try again shortly.", Math.ceil(((slot+1)*window-this.now())/1000));
  }
  async reserve(id, receipt, descriptor, fingerprint, network) {
    const now = this.now(), total = descriptor.files.reduce((sum, f) => sum + f.byteLength, 0);
    try {
      await this.statement("INSERT INTO submissions (id,receipt,descriptor,descriptor_hash,pack_id,state,network,hour,day,size,updated,expires) VALUES (?,?,?,?,?,'draft',?,?,?,?,?,?) ON CONFLICT(id) DO NOTHING",
        id, receipt, JSON.stringify(descriptor), fingerprint, crypto.randomUUID(), network, Math.floor(now/3600000), Math.floor(now/86400000),
        total, now, now+86400000).run();
    } catch (e) {
      if (String(e.cause?.message ?? e.message).includes("quota_exceeded")) throw new Problem(429, "quota_exceeded", "New submissions have reached their quota. Try again later.", 3600);
      throw e;
    }
    const row = await this.requireRow(id, receipt);
    if (row.descriptor_hash !== fingerprint) throw conflict("A different draft already uses this tracking code.");
    if (row.state === "expired") throw new Problem(410, "expired", "This draft expired. Submit it as a new pack.");
    return row;
  }
  async upload(row, ordinal, bytes, upload) {
    const file = JSON.parse(row.descriptor).files[ordinal];
    if (!file) throw new Problem(422, "undeclared_file", "This file is not part of the draft.");
    if (row.state !== "draft") throw conflict("This submission is already sealed.");
    const now = this.now(), lease = now+30000;
    const taken = await this.statement("INSERT INTO files(id,ordinal,lease) SELECT ?,?,? WHERE EXISTS(SELECT 1 FROM submissions WHERE id=? AND state='draft') AND (SELECT COUNT(*) FROM files WHERE id=? AND lease>?)<2 " +
      "ON CONFLICT(id,ordinal) DO UPDATE SET lease=excluded.lease WHERE files.blob IS NULL AND files.lease<=? RETURNING ordinal", row.id,ordinal,lease,row.id,row.id,now,now).first();
    if (!taken) {
      if ((await this.statement("SELECT blob FROM files WHERE id=? AND ordinal=?",row.id,ordinal).first())?.blob) return;
      throw new Problem(429, "upload_busy", "Another upload is in progress.", 2);
    }
    try {
      const blob = await upload(bytes);
      const result = await this.statement("UPDATE files SET blob=?,lease=0 WHERE id=? AND ordinal=? AND lease=? AND EXISTS(SELECT 1 FROM submissions WHERE id=? AND state='draft')",
        blob,row.id,ordinal,lease,row.id).run();
      if (!result.meta.changes) throw conflict("The upload changed. Refresh its status.");
      await this.statement("UPDATE submissions SET updated=? WHERE id=? AND state='draft'",now,row.id).run();
    } catch (e) {
      await this.statement("UPDATE files SET lease=0 WHERE id=? AND ordinal=? AND lease=? AND blob IS NULL",row.id,ordinal,lease).run();
      throw e;
    }
  }
  async seal(row, inbox) {
    if (row.pr) return { code: 200, row };
    if (!["draft", "finalizing"].includes(row.state)) throw conflict("This submission cannot be finalized.");
    const files = (await this.statement("SELECT ordinal,blob FROM files WHERE id=? AND blob IS NOT NULL ORDER BY ordinal",row.id).all()).results;
    if (files.length !== JSON.parse(row.descriptor).files.length) throw conflict("Upload all declared presets first.", "missing_files");
    const now = this.now(), lease = now+120000;
    const acquired = await this.statement("UPDATE submissions SET state='finalizing',lease=?,updated=? WHERE id=? AND state IN ('draft','finalizing') AND lease<=? RETURNING id",
      lease,now,row.id,now).first();
    if (!acquired) {
      const current = await this.requireRow(row.id,row.receipt);
      return {code: current.pr ? 200 : 202, row: current};
    }
    try {
      const opened = await inbox.finalize(row,files);
      await this.statement("UPDATE submissions SET state='pending',lease=0,pr=?,head=?,updated=? WHERE id=? AND lease=? AND state='finalizing'",
        opened.pr,opened.head,this.now(),row.id,lease).run();
    } catch (e) {
      await this.statement("UPDATE submissions SET lease=0 WHERE id=? AND lease=? AND state='finalizing'",row.id,lease).run();
      throw e;
    }
    return { code: 201, row: await this.requireRow(row.id,row.receipt) };
  }
  async withdraw(row) {
    if (row.state !== "withdrawn") {
      const changed = await this.statement("UPDATE submissions SET state='withdrawn',updated=? WHERE id=? AND state='draft' RETURNING id",this.now(),row.id).first();
      if (!changed) throw conflict("A sealed submission cannot be withdrawn.");
    }
    return this.requireRow(row.id,row.receipt);
  }
  async reconcile(row, inbox, catalog, force = false) {
    if (!row.pr || !["pending","changesRequested","approved"].includes(row.state)) return;
    const now = this.now();
    if (!force && now-row.checked < 30000) return;
    const stamp = Math.max(now,row.checked+1);
    const claimed = await this.statement("UPDATE submissions SET checked=? WHERE id=? AND checked=? AND state=? RETURNING id",stamp,row.id,row.checked,row.state).first();
    if (!claimed) return;
    const r = await inbox.decision(row,catalog);
    const updated = r.state !== row.state || r.head !== row.head || r.message !== row.message ? now : row.updated;
    await this.statement("UPDATE submissions SET state=?,head=?,updated=?,message=?,public_id=?,public_revision=? WHERE id=? AND checked=? AND state=?",
      r.state,r.head,updated,r.message,r.publicId,r.revision,row.id,stamp,row.state).run();
  }
  async cleanup() {
    const now = this.now();
    await this.db.batch([
      this.statement("UPDATE submissions SET state='expired',updated=? WHERE state='draft' AND expires<=?",now,now),
      this.statement("DELETE FROM submissions WHERE state IN ('expired','withdrawn','published','rejected') AND updated<?",now-180*86400000),
      this.statement("DELETE FROM quotas WHERE expires<=?",now),this.statement("DELETE FROM deliveries WHERE expires<=?",now)
    ]);
  }
}
