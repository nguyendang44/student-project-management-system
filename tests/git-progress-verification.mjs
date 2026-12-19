import fs from 'node:fs';
import assert from 'node:assert/strict';
import {pathToFileURL} from 'node:url';
import ts from '../frontend/node_modules/typescript/lib/typescript.js';
import {parse,compileScript} from '../frontend/node_modules/@vue/compiler-sfc/dist/compiler-sfc.esm-browser.js';
import {createSSRApp,h} from '../frontend/node_modules/vue/index.mjs';
import {renderToString} from '../frontend/node_modules/@vue/server-renderer/dist/server-renderer.esm-bundler.js';
const root='frontend/src/';
const vueUrl=pathToFileURL(process.cwd()+'/frontend/node_modules/vue/index.mjs').href;
function moduleUrl(code){return 'data:text/javascript;base64,'+Buffer.from(code).toString('base64')}
function transpile(code){return ts.transpileModule(code,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText.replace(/from ["']vue["']/g,`from '${vueUrl}'`)}
const helperUrl=moduleUrl(transpile(fs.readFileSync(root+'features/gitProgress/gitProgress.verification.ts','utf8')));
const {verificationOf,verificationCounts,matchesVerification,isReview}=await import(helperUrl);
const sample=(level)=>({file:'backend/Endpoints.cs',evidence:'+db.Repositories.Add(link);',title:'Liên kết repository',description:'Bổ sung liên kết',source:'ai-feature-report',verification:{level,label:'Untrusted label',reason:'Lý do '+level,supported:['Có mã xử lý'],missing:level==='green'?[]:['Cần bổ sung'],version:'evidence-levels-v1'}});
const rows=['green','yellow','red'].map(sample);
assert.deepEqual(verificationCounts(rows),{all:3,green:1,yellow:1,red:1});
assert.equal(rows.filter(row=>matchesVerification(row,'green')).length,1);
assert.equal(rows.filter(row=>matchesVerification(row,'all')).length,3);
assert.equal(isReview(rows[2]),true);
assert.equal(isReview(rows[0]),false);
assert.equal(verificationOf({...sample('green'),verification:undefined}).level,'yellow');
assert.match(verificationOf({...sample('green'),verification:undefined}).reason,/Báo cáo cũ/);
assert.equal(verificationOf({...sample('green'),source:'verification-review'}).level,'red');
assert.equal(verificationOf({...sample('green'),verification:{...sample('green').verification,version:'unknown'}}).level,'yellow');
console.log('PASS color counts, filters, legacy safety and red quarantine');
async function component(file){
 const {descriptor}=parse(fs.readFileSync(root+file,'utf8'));
 const compiled=compileScript(descriptor,{id:file,inlineTemplate:true});
 const js=transpile(compiled.content).replace(/from ["']\.\.\/features\/gitProgress\/gitProgress.verification["']/g,`from '${helperUrl}'`);
 return (await import(moduleUrl(js))).default;
}
const panel=await component('components/GitProgressVerificationPanel.vue');
for(const [index,level] of ['green','yellow','red'].entries()){
 const html=await renderToString(createSSRApp({render:()=>h(panel,{item:rows[index]})}));
 assert.ok(html.includes('verification-panel '+level));
 assert.ok(html.includes('Lý do '+level));
 assert.ok(html.includes('Đã đối chiếu 1 bước'));
 assert.ok(html.includes('Cần bổ sung hoặc kiểm tra')===(level!=='green'));
}
const legacy=await renderToString(createSSRApp({render:()=>h(panel,{item:{...sample('green'),verification:undefined}})}));
assert.ok(legacy.includes('Báo cáo cũ')&&legacy.includes('yellow'));
const escaped=await renderToString(createSSRApp({render:()=>h(panel,{item:{...sample('red'),verification:{...sample('red').verification,reason:'<script>alert(1)</script>'}}})}));
assert.ok(!escaped.includes('<script>'));
const filter=await component('components/GitProgressVerificationFilter.vue');
const html=await renderToString(createSSRApp({render:()=>h(filter,{modelValue:'red',counts:verificationCounts(rows)})}));
assert.equal((html.match(/<button/g)||[]).length,4);
assert.ok(html.includes('aria-pressed="true"')&&html.includes('red selected'));
assert.ok(html.includes('không dùng đối chiếu Word hay tính điểm Milestone'));
console.log('PASS actual Vue panels: all colors, reasons, missing steps, legacy warning, escaped output and accessible filter');
