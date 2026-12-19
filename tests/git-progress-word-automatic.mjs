import fs from 'node:fs'
import assert from 'node:assert/strict'
import ts from '../frontend/node_modules/typescript/lib/typescript.js'
const source=fs.readFileSync(new URL('../frontend/src/features/gitProgress/gitProgress.wordComparison.ts',import.meta.url),'utf8')
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText
const {validateAutomaticWordSelection,compareWordInBatches}=await import('data:text/javascript;base64,'+Buffer.from(js).toString('base64'))
const selection={document:{items:[{id:1,text:'Backend thêm API repository.',kind:'work'},{id:2,text:'Kế hoạch tuần sau.',kind:'plan'},{id:3,text:'Đề tài: quản lý đồ án',kind:'context'}]},claims:[{id:1,text:'Backend thêm API repository.'}],readItems:3,workItems:1,planItems:1,contextItems:1}
assert.equal(validateAutomaticWordSelection(selection),selection)
for(const patch of [{readItems:2},{workItems:2},{claims:[]},{claims:[{id:999,text:selection.claims[0].text}]},{claims:[{id:1,text:'Nội dung AI tự viết thêm'}]}]) assert.throws(()=>validateAutomaticWordSelection({...selection,...patch}))
assert.throws(()=>validateAutomaticWordSelection(null))
let calls=0
const cancellation=new AbortController();cancellation.abort()
await assert.rejects(compareWordInBatches(selection.claims,async()=>{calls++;return{}},cancellation.signal,()=>{}))
assert.equal(calls,0)
const values=[]
const comparison=await compareWordInBatches(selection.claims,async claims=>({items:claims.map(c=>({id:c.id,claim:c.text,status:'missing',evidence:[]}))}),new AbortController().signal,n=>values.push(n))
assert.equal(comparison.score,0);assert.deepEqual(values,[0,1])
console.log('PASS: automatic selection keeps original Word claims; incomplete coverage, rewritten/foreign claims and cancellation cannot produce a new score.')
