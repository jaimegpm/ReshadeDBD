import { service } from "../worker.js";
import { githubFetch } from "./github-sandbox.js";

export default { fetch(request,env) {
  globalThis.fetch = (input,init) => githubFetch(input,init,{...env,TEST_ORIGIN:new URL(request.url).origin});
  return service(env).fetch(request);
} };
