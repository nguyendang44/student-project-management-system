<script setup lang="ts">
import LecturerDashboardView from './LecturerDashboardView.vue'
import StudentDashboardView from './StudentDashboardView.vue'
import AdminDashboardView from './AdminDashboardView.vue'
import {onMounted,onUnmounted,ref} from 'vue'
import {useAuthStore} from '../stores/auth'
import {v08Api,type DashboardV08} from '../features/v08/v08.api'
const auth=useAuthStore(),data=ref<DashboardV08|null>(null),error=ref(''),loading=ref(false),refreshedAt=ref<Date|null>(null)
let disposed=false,timer:ReturnType<typeof setInterval>|undefined
async function load(){if(loading.value||auth.role==='Admin')return;loading.value=true
 try{const result=await v08Api.dashboard();if(!disposed){data.value=result;error.value='';refreshedAt.value=new Date()}}
 catch(e){if(!disposed)error.value=e instanceof Error?e.message:'Không thể tải Dashboard.'}
 finally{loading.value=false}
}
onMounted(()=>{if(auth.role!=='Admin'){void load();timer=setInterval(()=>void load(),60000)}})
onUnmounted(()=>{disposed=true;if(timer)clearInterval(timer)})
</script>
<template>
 <AdminDashboardView v-if="auth.role==='Admin'" />
 <LecturerDashboardView v-else-if="auth.role==='Lecturer'" :data="data" :loading="loading" :error="error" :refreshed-at="refreshedAt" @refresh="load" />
 <StudentDashboardView v-else-if="auth.role==='Student'" :data="data" :loading="loading" :error="error" :refreshed-at="refreshedAt" @refresh="load" />
</template>
