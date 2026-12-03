import maps from "../MarketContracts/maps.json" with { type: "json" };

export const limits = { file: 262144, pack: 4194304, manifest: 262144, files: 128 };
export const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
export const hash = /^[0-9a-f]{64}$/;
const identifier = /^[a-z_]\w{0,159}$/i;
const shader = /^[a-z0-9_][a-z0-9_ .()+-]{0,117}\.fx$/i;
const scalar = /^(?:[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:e[-+]?[0-9]{1,3})?|true|false)$/i;
const devices = /^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³])$/i;
const mapIds = new Set(maps);
const encoder = new TextEncoder();
export class Problem extends Error {
  constructor(status, code, message, retry = 0) {
    super(message);
    Object.assign(this, { status, code, retry });
  }
}
export function requireThat(condition, message, code = "invalid_metadata") {
  if (!condition) throw new Problem(422, code, message);
}
export const opaque = () => new Problem(404, "unknown_receipt", "This tracking code is unavailable.");
const label = (value, max = 100) => typeof value === "string" && value.length > 0 && value.length <= max && value.isWellFormed() &&
  value === value.trim() && !/[\p{Cc}\p{Cf}]/u.test(value);
const keys = (value, allowed) => value && typeof value === "object" && !Array.isArray(value) && Object.keys(value).every(k => allowed.includes(k));

export function relativePath(path) {
  requireThat(typeof path === "string" && path.length <= 180 && /\.ini$/i.test(path), "Choose a relative INI filename of up to 180 characters.");
  const parts = path.split("/");
  requireThat(parts.length <= 9 && parts.every(p => label(p, 180) && !p.startsWith(".") && !p.endsWith(".") &&
    !/[<>:"\\|?*]/.test(p) && !devices.test(p.split(".")[0].trimEnd())), "Use an ordinary Windows filename and at most eight folders.");
}
export function sourceAllowed(value) {
  if (value == null) return true;
  if (!label(value, 2048) || value.includes("\\") || !/^https:\/\//i.test(value)) return false;
  try {
    const url = new URL(value);
    const host = url.hostname, path = decodeURIComponent(url.pathname);
    return url.protocol === "https:" && !url.username && !url.password && !url.port && !url.hash &&
      /^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})$/.test(host) &&
      !/\.(?:localhost|local|internal|intranet|private|lan|home|corp|localdomain|test|invalid|onion|arpa)$/.test(host) &&
      !/[%\\\p{Cc}]/u.test(path) && !/(?:^|\/)(?:api|webhooks?|hooks|oauth2?|token|tokens|login)(?:\/|$)/i.test(path) &&
      (!url.search || (["youtube.com","www.youtube.com","m.youtube.com"].includes(host) && path === "/watch" && /^\?v=[a-zA-Z0-9_-]{11}$/.test(url.search)));
  } catch { return false; }
}
export function descriptor(input) {
  requireThat(keys(input, ["schemaVersion", "title", "creatorName", "relationship", "sourceUrl", "redistributionConfirmed", "files",
    "proposedAssignments", "defaultFileOrdinal", "submitterAlias"]) && input.schemaVersion === 1 && label(input.title) && label(input.creatorName),
    "Enter a pack name and creator of up to 100 characters.");
  requireThat(["self", "thirdParty"].includes(input.relationship) && input.redistributionConfirmed === true, "Confirm permission to share the complete pack.");
  requireThat(sourceAllowed(input.sourceUrl) && (input.relationship === "self" || input.sourceUrl), "Enter a public HTTPS source for the creator.");
  requireThat(input.submitterAlias == null || label(input.submitterAlias), "Use a short submitter name.");
  requireThat(Array.isArray(input.files) && input.files.length > 0 && input.files.length <= limits.files, "Choose between 1 and 128 presets.");
  const paths = new Set();
  let total = 0;
  const files = input.files.map((f, index) => {
    requireThat(keys(f, ["ordinal", "relativePath", "byteLength", "sha256"]) && f.ordinal === index && Number.isSafeInteger(f.byteLength) &&
      f.byteLength > 0 && f.byteLength <= limits.file && typeof f.sha256 === "string" && hash.test(f.sha256), "A preset size, file order or checksum is invalid.");
    relativePath(f.relativePath);
    const name = f.relativePath.normalize("NFC").toUpperCase();
    requireThat(!paths.has(name), "Two presets have the same Windows path.");
    paths.add(name);
    total += f.byteLength;
    return { ordinal: index, relativePath: f.relativePath, byteLength: f.byteLength, sha256: f.sha256 };
  });
  for (const p of paths) {
    const parts = p.split("/");
    for (let i=1;i<parts.length;i++) requireThat(!paths.has(parts.slice(0,i).join("/")), "A preset filename is also used as a folder.");
  }
  requireThat(total <= limits.pack, "A pack can contain up to 4 MiB of preset data.");
  const ordinal = v => Number.isSafeInteger(v) && v >= 0 && v < files.length;
  requireThat(input.defaultFileOrdinal == null || ordinal(input.defaultFileOrdinal), "Choose a default from this pack.");
  requireThat(Array.isArray(input.proposedAssignments) && input.proposedAssignments.length <= 256, "The proposed assignments are invalid.");
  const claimed = new Set();
  const proposedAssignments = input.proposedAssignments.map(a => {
    requireThat(keys(a, ["mapId", "fileOrdinal"]) && mapIds.has(a.mapId) && !claimed.has(a.mapId) && ordinal(a.fileOrdinal),
      "Every assignment must use an official map and a preset in this pack.");
    claimed.add(a.mapId);
    return { mapId: a.mapId, fileOrdinal: a.fileOrdinal };
  }).sort((a, b) => a.mapId < b.mapId ? -1 : 1);
  return { schemaVersion: 1, title: input.title, creatorName: input.creatorName, relationship: input.relationship, sourceUrl: input.sourceUrl ?? null,
    redistributionConfirmed: true, files, proposedAssignments, defaultFileOrdinal: input.defaultFileOrdinal ?? null, submitterAlias: input.submitterAlias ?? null };
}
export function validateIni(bytes) {
  const ok = (value, message) => requireThat(value, message, "invalid_ini");
  ok(bytes.length > 0 && bytes.length <= limits.file, "A preset must fit within 256 KiB.");
  let text;
  try { text = new TextDecoder("utf-8", { fatal: true }).decode(bytes); }
  catch { throw new Problem(422, "invalid_ini", "Save the preset as UTF-8."); }
  let section = false, techniques = false;
  const effects = new Set();
  for (const raw of text.split("\n")) {
    let line = raw.replace(/\r$/, "");
    ok(encoder.encode(line).length <= 65536 && !/[\x00-\x08\x0a-\x1f\x7f-\x9f]/.test(line), "The preset contains an unsupported control character or an oversized line.");
    line = line.trim();
    if (!line || /^[;#]/.test(line)) continue;
    if (line.startsWith("[")) {
      ok(line.endsWith("]") && shader.test(line.slice(1, -1)), "Only shader settings sections are supported.");
      section = true;
      continue;
    }
    const cut = line.indexOf("=");
    ok(cut > 0, "A preset setting is missing its value.");
    const key = line.slice(0, cut).trim(), value = line.slice(cut + 1).trim();
    if (key === "PreprocessorDefinitions") {
      ok(!value || value.split(",").every(m => {
        const [name, v, ...extra] = m.trim().split("=");
        return !extra.length && typeof v === "string" && /^[a-z_]\w{0,127}$/i.test(name) && scalar.test(v);
      }), "Only simple numeric or boolean shader definitions are supported.");
    } else if (!section && (key === "Techniques" || key === "TechniqueSorting")) {
      if (key === "Techniques") {
        ok(!techniques, "The preset declares Techniques more than once.");
        techniques = true;
      }
      if (!value) continue;
      for (const token of value.split(",")) {
        const [name, file, ...extra] = token.trim().split("@");
        ok(!extra.length && identifier.test(name) && (file === undefined || shader.test(file)), "A shader technique name is invalid.");
        if (key === "Techniques") effects.add(file ?? name);
      }
    } else if (!section && key.startsWith("Key")) {
      const [name, file, ...extra] = key.slice(3).split("@");
      ok(!extra.length && identifier.test(name) && (file === undefined || shader.test(file)) && /^[0-9]{1,3}(?:,[0-9]{1,3}){0,3}$/.test(value), "A shader shortcut is invalid.");
    } else {
      ok(section && identifier.test(key) && value && value.split(",").every(v => scalar.test(v.trim())), "Only numeric or boolean shader settings are supported.");
    }
  }
  ok(techniques, "A ReShade preset must declare Techniques, including a neutral preset.");
  return [...effects];
}
export async function readBytes(message, max) {
  const length = message.headers.get("content-length");
  if (length && (!/^\d+$/.test(length) || Number(length) > max)) throw new Problem(413, "body_too_large", "This file exceeds the allowed size.");
  const reader = message.body?.getReader(), parts = [];
  let total = 0;
  if (reader) {
    try {
      for (;;) {
        const chunk = await reader.read();
        if (chunk.done) break;
        total += chunk.value.length;
        if (total > max) { await reader.cancel(); throw new Problem(413, "body_too_large", "This file exceeds the allowed size."); }
        parts.push(chunk.value);
      }
    } finally { reader.releaseLock(); }
  }
  const bytes = new Uint8Array(total);
  let offset = 0;
  for (const part of parts) { bytes.set(part, offset); offset += part.length; }
  return bytes;
}
export function json(bytes) {
  try { return JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(bytes)); }
  catch { throw new Problem(422, "invalid_metadata", "Use a valid UTF-8 document."); }
}
export function hex(bytes) { return [...new Uint8Array(bytes)].map(b => b.toString(16).padStart(2, "0")).join(""); }
export async function digest(input) { return hex(await crypto.subtle.digest("SHA-256", typeof input === "string" ? encoder.encode(input) : input)); }
export async function hmac(secret, data) {
  const key = await crypto.subtle.importKey("raw", encoder.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return hex(await crypto.subtle.sign("HMAC", key, typeof data === "string" ? encoder.encode(data) : data));
}
