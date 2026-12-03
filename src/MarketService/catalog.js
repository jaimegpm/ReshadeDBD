import { catalogOrigin } from "./inbox.js";
import { readBytes, json } from "./policy.js";

const publicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEttEqwSPG8m8yRsoe5SAfMjLvQsyzyuRTrX1RkbrqLscHsuz2EweQtlhZbDaeWLJZblyM7UrppzPZ85XEWHQS0w==";
const from64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
let last;
export async function signedCatalog() {
  if (last && last.expires > Date.now()) return last.catalog;
  const response = await fetch(catalogOrigin + "catalog.json", { redirect: "error", signal: AbortSignal.timeout(10000),
    headers: last?.etag ? { "if-none-match": last.etag } : {} });
  if (response.status === 304 && last) {
    last.expires = Date.now() + 30000;
    return last.catalog;
  }
  if (!response.ok) throw new Error("Cannot verify published content.");
  const envelope = json(await readBytes(response, 5600000));
  if (envelope.schemaVersion !== 1 || envelope.keyId !== "market-p256-1" || typeof envelope.payload !== "string" ||
      typeof envelope.signature !== "string" || envelope.signature.length !== 88) throw new Error("Unsupported catalog.");
  const bytes = from64(envelope.payload), signature = from64(envelope.signature);
  const key = await crypto.subtle.importKey("spki", from64(publicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
  if (bytes.length > 4194304 || signature.length !== 64 || !await crypto.subtle.verify({name: "ECDSA", hash: "SHA-256"}, key, signature, bytes))
    throw new Error("Invalid catalog signature.");
  const catalog = json(bytes);
  if (!Number.isSafeInteger(catalog.sequence) || catalog.sequence < 1 || !Array.isArray(catalog.packs) ||
      (last && (catalog.sequence < last.catalog.sequence || (catalog.sequence === last.catalog.sequence && envelope.payload !== last.payload))))
    throw new Error("Invalid catalog sequence.");
  last = { catalog, payload: envelope.payload, expires: Date.now() + 30000, etag: response.headers.get("etag") };
  return catalog;
}
