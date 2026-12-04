import fs from 'node:fs'
import assert from 'node:assert/strict'
import ts from '../frontend/node_modules/typescript/lib/typescript.js'
const source=fs.readFileSync(new URL('../frontend/src/features/gitProgress/gitProgress.wordComparison.ts',import.meta.url),'utf8')
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText
const {validateWordFunctions,compareFunctions}=await import('data:text/javascript;base64,'+Buffer.from(js).toString('base64'))
const items=Array.from({length:37},(_,i)=>({id:i+1,text:'Nội dung gốc '+(i+1),kind:'work',section:'Chức năng',location:'Đoạn '+(i+1)}))
const functions=Array.from({length:5},(_,i)=>({id:i+1,title:'Chức năng '+(i+1),sourceIds:items.filter((_,j)=>j%5===i).map(x=>x.id)}))
const selection={document:{items},functions,readItems:37,workItems:37,planItems:0,contextItems:0}
validateWordFunctions(selection)
for(const f of [functions.slice(1),[...functions,{...functions[0],id:9}], [{...functions[0],sourceIds:[999]}]])assert.throws(()=>validateWordFunctions({...selection,functions:f}))
let calls=0;const sent=[],progress=[]
const reply=async batch=>{calls++;const f=batch[0];sent.push(...f.claims);const status=f.id<=3?'full':f.id===4?'partial':'missing';return {proof:'proof-'+f.id,items:[{id:f.id,claim:f.title,status,assessmentMode:'whole-function',reason:'Kết quả đối chiếu toàn chức năng',coveragePercent:status==='full'?85:status==='partial'?80:0,evidence:status==='missing'?[]:[{id:1,title:'Git',file:'backend/Code.cs',evidence:'+save();'}],supportedAspects:status==='missing'?[]:['Có mã xử lý chính'],missingAspects:['Thiếu căn cứ phần hỗ trợ']}]}}
const result=await compareFunctions(selection,reply,new AbortController().signal,n=>progress.push(n))
assert.equal(calls,5);assert.equal(result.score,70);assert.equal(result.items.length,5);assert.equal(sent.length,37);assert.equal(result.proofs.length,5)
assert.deepEqual(progress,[0,1,2,3,4,5]);assert.deepEqual(sent.sort((a,b)=>a.id-b.id).map(x=>x.text),items.map(x=>x.text))
let returned=false
await assert.rejects(async()=>{await compareFunctions(selection,async()=>({items:[]}),new AbortController().signal,()=>{});returned=true})
assert.equal(returned,false)
const cancel=new AbortController();cancel.abort();calls=0
await assert.rejects(compareFunctions(selection,reply,cancel.signal,()=>{}));assert.equal(calls,0)
console.log('PASS 37 source blocks -> 5 functions -> 70%; no omitted sources, partial denominator, missing output or cancelled score')

const original=await reply([{id:1,title:functions[0].title,claims:functions[0].sourceIds.map(id=>({id,text:items[id-1].text}))}])
for(const patch of [{coveragePercent:80},{details:[{id:1}]},{assessmentMode:'legacy'},{status:'partial'},{supportedAspects:[]}])await assert.rejects(compareFunctions({...selection,functions:[functions[0]],document:{items:items.filter(i=>functions[0].sourceIds.includes(i.id))},readItems:8,workItems:8},async()=>({items:[{...original.items[0],...patch}]}),new AbortController().signal,()=>{}))
console.log('PASS whole-function mode, receipts and threshold checks; no per-clause scoring')
