<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { modules, type ModuleSpec } from '../app/modules'
import { useAuthStore } from '../stores/auth'
import AppIcon from './AppIcon.vue'
import {systemPreferences} from '../features/settings/systemPreferences'
withDefaults(defineProps<{ compact?: boolean; mobile?: boolean; unread?: number }>(), { compact:false, mobile:false, unread:0 })
const emit = defineEmits<{ toggle: []; navigate: [] }>()
const route=useRoute(), auth=useAuthStore()
const groups = computed(() => {
  const visible=modules.filter(m=>m.navigation!==false && auth.role && m.roles.includes(auth.role))
  if(auth.role==='Admin') {
    const used=new Set<string>()
    const pick=(name:string,ids:string[],collapsible=false)=>({name,collapsible,items:ids.flatMap(id=>{const item=visible.find(m=>m.id===id);if(item){used.add(id);return[item]}return[]})})
    const result=[pick('Chung',['dashboard','notifications']),pick('Quản lý',['users','periods','topicshub','lecturershub','projectshub']),pick('Báo cáo',['statistics','reports','ai']),pick('Lưu trữ',['proposals']),pick('Theo dõi chi tiết',['guidance','submissions','evaluations','gitprogress'],true)]
    result.push(pick('Quản trị nâng cao',visible.filter(m=>!used.has(m.id)).map(m=>m.id),true))
    return result.filter(g=>g.items.length)
  }
  const order=['Chung','Dự án','Đề tài','Báo cáo','Quản trị','Lưu trữ']
  const names=[...new Set(visible.map(m=>m.group))]
  return [...order.filter(name=>names.includes(name)),...names.filter(name=>!order.includes(name))]
    .map(name=>({name,collapsible:false,items:visible.filter(m=>m.group===name)}))
})
function destination(item: ModuleSpec) {
  return item.id==='gitprogress' ? {path:item.path,query:{projectId:route.query.projectId,repositoryId:route.query.repositoryId}}
    : item.id==='projectshub' ? {path:item.path,query:{projectId:route.query.projectId,milestoneId:route.query.milestoneId}}
    : item.path
}
</script>
<template>
  <div class="sp-navigation" :class="{'is-compact':compact,'is-admin':auth.role==='Admin'}">
    <div class="sp-nav-brand-row">
      <RouterLink to="/dashboard" class="sp-nav-brand" :title="systemPreferences.systemName+' — Dashboard'" :aria-label="systemPreferences.systemName+', về Dashboard'" @click="emit('navigate')">
        <span class="sp-nav-mark" aria-hidden="true">SP</span><span v-if="!compact" class="sp-nav-brand-copy"><strong>{{systemPreferences.systemName}}</strong><small :title="systemPreferences.systemDescription">{{systemPreferences.systemDescription}}</small></span>
      </RouterLink>
      <button type="button" class="sp-nav-toggle" :aria-label="mobile ? 'Đóng menu' : compact ? 'Mở rộng menu' : 'Thu gọn menu'" :title="mobile ? 'Đóng menu' : compact ? 'Mở rộng menu' : 'Thu gọn menu'" @click="emit('toggle')"><AppIcon :name="mobile ? 'close' : compact ? 'expand' : 'collapse'" :size="18" /></button>
    </div>
    <div class="sp-nav-scroll">
      <component :is="group.collapsible?'details':'nav'" v-for="group in groups" :key="group.name" :aria-label="group.name" class="sp-nav-group" :open="group.collapsible && group.items.some(item=>route.path===item.path)?true:undefined">
        <summary v-if="group.collapsible" class="sp-nav-title" :title="compact?group.name:undefined"><span :class="compact?'sp-visually-hidden':''">{{group.name}}</span><AppIcon name="chevron" :size="12" /></summary><p v-else-if="!compact" class="sp-nav-title">{{ group.name }}</p><div v-else class="sp-nav-divider" aria-hidden="true"></div>
        <RouterLink v-for="item in group.items" :key="item.id" :to="destination(item)" class="sp-nav-link" :title="compact ? item.title : undefined" @click="emit('navigate')">
          <AppIcon :name="item.id" /><span :class="compact ? 'sp-visually-hidden' : 'sp-nav-label'">{{ item.title }}</span>
          <span v-if="item.id==='notifications' && unread" class="sp-nav-count" :aria-label="`${unread} thông báo chưa đọc`">{{ unread>99 ? '99+' : unread }}</span>
        </RouterLink>
      </component>
    </div>
    <div class="sp-nav-footer"><span class="sp-nav-footer-mark" aria-hidden="true"></span><div v-if="!compact"><strong>{{systemPreferences.systemName}}</strong><span>Hỗ trợ học tập và hướng dẫn</span></div></div>
  </div>
</template>
<style scoped>
.sp-navigation { height:100%; display:flex; flex-direction:column; min-height:0; background:#fff; color:#4e607a; }
.sp-nav-brand-row { min-height:96px; display:flex; align-items:center; gap:8px; padding:24px 18px 23px 23px; border-bottom:1px solid #edf1f7; }
.sp-nav-brand { display:flex; align-items:center; min-width:0; gap:11px; flex:1; text-decoration:none; }
.sp-nav-mark { display:grid; place-items:center; width:43px; height:43px; flex:none; border-radius:13px; color:#fff; font-size:17px; font-weight:800; background:linear-gradient(140deg,#326cf0,#214fbd); box-shadow:0 4px 10px #2455c41c; }
.sp-nav-brand-copy { min-width:0; }
.sp-nav-brand strong { display:block; color:#1a2e4b; font-size:16px; letter-spacing:-.6px; font-weight:750; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
.sp-nav-brand small { display:block; color:#7c8ca4; font-size:10px; margin-top:5px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
.sp-nav-toggle { width:28px; height:32px; flex:none; display:grid; place-items:center; padding:0; border:0; border-radius:7px; background:transparent; color:#8695ac; cursor:pointer; }
.sp-nav-toggle:hover { color:#245cda; background:#edf3ff; }
.sp-nav-scroll { flex:1; min-height:0; overflow:auto; scrollbar-width:thin; scrollbar-color:#d5dfef transparent; padding:13px 15px 20px; overscroll-behavior:contain; }
.sp-nav-group { margin-bottom:13px; }
.sp-nav-title { margin:18px 14px 9px; font-size:10px; font-weight:750; letter-spacing:1.4px; text-transform:uppercase; color:#8997ac; }
.sp-nav-link { position:relative; display:flex; align-items:center; gap:12px; min-height:44px; padding:11px 13px; margin:4px 0; border-radius:10px; font-size:13px; font-weight:550; line-height:1.5; text-decoration:none; color:#53647e; transition:background .15s,color .15s; }
.sp-nav-link>svg { flex:none; color:#8a9ab0; }
.sp-nav-link:hover { background:#f3f6fc; color:#254fae; }
.sp-nav-link:hover>svg { color:#527ed9; }
.sp-nav-link.router-link-active { background:#eaf1ff; color:#2455c0; font-weight:700; }
.sp-nav-link.router-link-active>svg { color:#2d65da; }
.sp-nav-link.router-link-active::before { content:''; position:absolute; left:0; top:13px; bottom:13px; width:3px; border-radius:0 3px 3px 0; background:#326de7; }
.sp-nav-label { flex:1; min-width:0; }
.sp-nav-count { display:grid; place-items:center; min-width:21px; height:21px; padding:0 5px; border-radius:7px; background:#e3edff; color:#2555bf; font-size:11px; font-weight:750; }
.sp-nav-footer { display:flex; gap:9px; align-items:flex-start; margin:0 21px; padding:19px 2px 23px; border-top:1px solid #edf1f7; }
.sp-nav-footer-mark { width:7px; height:7px; border-radius:50%; background:#97afd8; margin-top:4px; flex:none; }
.sp-nav-footer strong { display:block; color:#6b7f9e; font-size:11px; font-weight:650; }
.sp-nav-footer div>span { display:block; margin-top:5px; font-size:10px; color:#8c9ab0; line-height:1.5; }
.sp-nav-divider { width:24px; margin:15px auto 11px; border-top:1px solid #e9eef6; }
.is-compact .sp-nav-brand-row { flex-direction:column; min-height:124px; padding:20px 10px 10px; gap:9px; }
.is-compact .sp-nav-brand { flex:0; }
.is-compact .sp-nav-toggle { height:26px; width:40px; }
.is-compact .sp-nav-scroll { padding:0 12px 15px; }
.is-compact .sp-nav-link { justify-content:center; padding:12px; }
.is-compact .sp-nav-count { position:absolute; top:1px; right:0; min-width:16px; height:16px; font-size:9px; padding:0 3px; background:#315fca; color:white; }
.is-compact .sp-nav-footer { justify-content:center; padding:21px 0; margin:0 16px; }
.sp-visually-hidden { position:absolute; width:1px; height:1px; padding:0; overflow:hidden; clip-path:inset(50%); white-space:nowrap; }
.sp-navigation :is(a,button):focus-visible { outline:3px solid #a7c2ff; outline-offset:2px; }
.is-admin .sp-nav-group { margin-bottom:5px; }
.is-admin .sp-nav-title { margin-top:13px; margin-bottom:6px; }
.is-admin .sp-nav-link { min-height:39px; padding-top:9px; padding-bottom:9px; margin:2px 0; }
.sp-nav-group>summary { display:flex;align-items:center;justify-content:space-between;gap:8px;cursor:pointer;list-style:none;min-height:29px; }
.sp-nav-group>summary::-webkit-details-marker { display:none; }
.sp-nav-group[open]>summary svg { transform:rotate(90deg); }
.sp-nav-group>summary:focus-visible { outline:3px solid #a7c2ff;outline-offset:2px; }
@media(prefers-reduced-motion:reduce) { .sp-nav-link { transition:none; } }
.sp-nav-footer>div{min-width:0}.sp-nav-footer strong{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
</style>
