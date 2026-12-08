export type ResultLink = { label:string; url:string }
const prefix='links:v1:'
export function safeResultUrl(value:string):string|null {
  try { const url=new URL(value);return ['https:','http:'].includes(url.protocol) && !url.username && !url.password ? url.href : null } catch { return null }
}
export function readResultLinks(value:string|null|undefined):{links:ResultLink[];legacy:string} {
  if(!value)return {links:[],legacy:''}
  if(value.startsWith(prefix))try {
    const data:unknown=JSON.parse(value.slice(prefix.length))
    if(Array.isArray(data) && data.length<=5 && data.every(x=>x && typeof x.label==='string' && typeof x.url==='string' && safeResultUrl(x.url)))return {links:data,legacy:''}
  }catch{ /* Preserve unrecognized references as plain text. */ }
  return safeResultUrl(value)?{links:[{label:'Tài liệu / kết quả',url:value}],legacy:''}:{links:[],legacy:value}
}
export function writeResultLinks(links:ResultLink[],legacy:string):string {
  const rows=links.filter(x=>x.url.trim() || x.label.trim()).map(x=>({label:x.label.trim() || 'Tài liệu',url:x.url.trim()}))
  if(rows.length>5 || rows.some(x=>x.label.length>80 || !safeResultUrl(x.url)))throw new Error('Nhập tối đa 5 liên kết HTTP/HTTPS hợp lệ, tên liên kết tối đa 80 ký tự.')
  if(rows.length && legacy.trim())throw new Error('Hãy giữ tham chiếu cũ hoặc thay bằng các liên kết mới; không gửi hai định dạng cùng lúc.')
  const value=rows.length?prefix+JSON.stringify(rows):legacy.trim()
  if(value.length>1000)throw new Error('Tổng dữ liệu tài liệu vượt 1000 ký tự. Hãy rút ngắn tên hoặc liên kết.')
  return value
}
