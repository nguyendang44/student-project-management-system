import {reactive,ref} from 'vue'
import {request} from '../../api/client'
export interface PublicPreferences{systemName:string;systemDescription:string;weeklyReportMaxMb:number}
export const systemPreferences=reactive<PublicPreferences>({systemName:'StudentProjects',systemDescription:'Quản lý đồ án sinh viên',weeklyReportMaxMb:10})
export const preferencesError=ref('')
let fetched=0,sequence=0,pending:Promise<void>|undefined
function valid(p:PublicPreferences){return typeof p?.systemName==='string'&&typeof p.systemDescription==='string'&&Number.isInteger(p.weeklyReportMaxMb)&&p.weeklyReportMaxMb>=1&&p.weeklyReportMaxMb<=10}
export function publishPreferences(p:PublicPreferences){if(!valid(p))return;sequence++;Object.assign(systemPreferences,{systemName:p.systemName,systemDescription:p.systemDescription,weeklyReportMaxMb:p.weeklyReportMaxMb});fetched=Date.now();preferencesError.value=''}
export async function refreshPreferences(force=false){if(!force&&Date.now()-fetched<30000)return;if(pending&&!force)return pending;const ticket=++sequence
 const job=(async()=>{try{const data=await request<PublicPreferences>('/system-preferences');if(ticket!==sequence)return;if(!valid(data))throw new Error('Dữ liệu cấu hình không hợp lệ.');Object.assign(systemPreferences,{systemName:data.systemName,systemDescription:data.systemDescription,weeklyReportMaxMb:data.weeklyReportMaxMb});fetched=Date.now();preferencesError.value=''}catch{if(ticket===sequence)preferencesError.value='Chưa tải được cấu hình mới. Giới hạn file sẽ được kiểm tra lại khi nộp.'}})();pending=job;try{await job}finally{if(pending===job)pending=undefined}
}
