import {test} from "node:test";
import assert from "node:assert/strict";
import {referenceUrl} from "../../Kanban.Web/referenceUrl.ts";

test("worker references display the canonical HTTP(S) destination",()=>{
 assert.equal(referenceUrl("HTTPS://Example.org:443/a/../b?q=1#c"),"https://example.org/b?q=1#c");
 assert.equal(referenceUrl("http://example.org"),"http://example.org/");
 for(const input of ["javascript:alert(1)","file:///tmp/a","data:text/html,x","//example.org","/x",
   "https://name:pass@example.org","https://example.org@elsewhere.org","https:///host","https://[",
   "http://a\nb","https://example.org\\path","https://example.org/"+"x".repeat(2048),null])
   assert.equal(referenceUrl(input),null);
});
