<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useNotificationBadgeStore } from '../stores/notificationBadge'
import { v08Api } from '../features/v08/v08.api'
import { useAuthStore } from '../stores/auth'
import AppIcon from './AppIcon.vue'
import {refreshPreferences} from '../features/settings/systemPreferences'
import AppNavigation from './AppNavigation.vue'

const route=useRoute(), router=useRouter(), auth=useAuthStore(), badge=useNotificationBadgeStore()
const unreadV08=computed(()=>badge.unread??0)
const pageTitle=computed(()=>route.path==='/dashboard'&&auth.role==='Admin'?'Tổng quan hệ thống':route.path==='/submissions'&&auth.role==='Lecturer'?'Kết quả sinh viên':String(route.meta.title||'Dashboard'))
const roleNames={ Student:'Sinh viên',Lecturer:'Giảng viên',Admin:'Quản trị viên' }
const roleLabel=computed(()=>auth.role ? roleNames[auth.role] : 'Tài khoản')
const workspaceLabel=computed(()=>`Không gian ${roleLabel.value.toLocaleLowerCase('vi-VN')}`)
const initials=computed(()=>{
  const names=(auth.currentUser?.fullName||'SP').trim().split(/\s+/)
  return (names.length>1 ? names[0]!.slice(0,1)+names[names.length-1]!.slice(0,1) : names[0]!.slice(0,2)).toLocaleUpperCase('vi-VN')
})
const drawer=ref<HTMLDialogElement|null>(null), compact=ref(false), isMobile=ref(false), signingOut=ref(false)
let previousOverflow: string|undefined
let media: MediaQueryList|undefined
function setMobile() {
  isMobile.value=media?.matches??false
  if(!isMobile.value)closeMenu()
}
function openMenu() {
  if(!isMobile.value || !drawer.value || drawer.value.open)return
  previousOverflow=document.body.style.overflow
  document.body.style.overflow='hidden'
  drawer.value.showModal()
}
function restoreScroll() {
  if(previousOverflow!==undefined){ document.body.style.overflow=previousOverflow;previousOverflow=undefined }
}
function closeMenu() { drawer.value?.close();restoreScroll() }
function toggleCompact() {
  compact.value=!compact.value
  try { localStorage.setItem('studentprojects.nav.compact',String(compact.value)) } catch { /* Layout works with storage disabled. */ }
}
function backdrop(event: MouseEvent) { if(event.target===drawer.value)closeMenu() }
function drawerKeys(event: KeyboardEvent) {
  if(event.key!=='Tab' || !drawer.value?.open)return
  const links=Array.from(drawer.value.querySelectorAll<HTMLElement>('a[href],button:not([disabled])'))
    .filter(element=>element.getClientRects().length>0)
  const first=links[0], last=links[links.length-1]
  if(!first || !last)return
  if(event.shiftKey && (document.activeElement===first || document.activeElement===drawer.value)) {
    event.preventDefault();last.focus()
  } else if(!event.shiftKey && document.activeElement===last) { event.preventDefault();first.focus() }
}
watch(()=>route.fullPath,()=>{closeMenu();void refreshPreferences()})
let unreadSequence=0, disposed=false
let v08Timer:ReturnType<typeof setInterval>|undefined
async function reloadUnreadV08() {
  const ticket=badge.ticket(), sequence=++unreadSequence
  if(!ticket)return
  try { const result=await v08Api.notifications({pageSize:1});if(!disposed&&sequence===unreadSequence)badge.publish(ticket,result.unreadCount) }
  catch { /* A notification error must not prevent navigation. */ }
}
onMounted(()=>{
  void refreshPreferences()
  try { compact.value=localStorage.getItem('studentprojects.nav.compact')==='true' } catch { /* Use expanded menu. */ }
  media=window.matchMedia('(max-width: 900px)');setMobile();media.addEventListener('change',setMobile)
  window.addEventListener('focus',reloadUnreadV08);void reloadUnreadV08()
  v08Timer=setInterval(()=>{void reloadUnreadV08()},60000)
})
onUnmounted(()=>{
  disposed=true;restoreScroll();media?.removeEventListener('change',setMobile)
  window.removeEventListener('focus',reloadUnreadV08);if(v08Timer)clearInterval(v08Timer)
})
async function signOut() {
  if(signingOut.value)return
  signingOut.value=true
  try {
    try { await auth.logout() } catch { auth.clear() }
    closeMenu();await router.replace('/login')
  } finally { signingOut.value=false }
}
</script>
<template>
  <div class="app-shell sp-layout" :class="{'sp-layout-compact':compact}">
    <a class="sp-skip" href="#app-main">Chuyển đến nội dung chính</a>
    <aside v-if="!isMobile" id="app-desktop-navigation" class="sp-sidebar" aria-label="Điều hướng chính">
      <AppNavigation :compact="compact" :unread="unreadV08" @toggle="toggleCompact" />
    </aside>
    <dialog id="app-mobile-navigation" ref="drawer" class="sp-nav-drawer" aria-label="Menu điều hướng" @click="backdrop" @keydown="drawerKeys" @close="restoreScroll" @cancel="restoreScroll">
      <AppNavigation mobile :unread="unreadV08" @toggle="closeMenu" @navigate="closeMenu" />
    </dialog>
    <div class="sp-main-column">
      <header class="sp-topbar">
        <div class="sp-page-heading">
          <button type="button" class="sp-icon-button sp-mobile-menu" aria-label="Mở menu điều hướng" aria-haspopup="dialog" aria-controls="app-mobile-navigation" @click="openMenu"><AppIcon name="menu" :size="22" /></button>
          <div class="sp-page-titles"><div class="sp-breadcrumb"><RouterLink to="/dashboard" aria-label="Về Dashboard"><AppIcon name="home" :size="13" /></RouterLink><AppIcon name="chevron" :size="11" /><span>{{ workspaceLabel }}</span></div><h1 :title="pageTitle">{{ pageTitle }}</h1></div>
        </div>
        <div class="sp-topbar-actions">
          <RouterLink to="/notifications" class="sp-icon-button sp-notifications" :aria-label="unreadV08 ? `Thông báo, ${unreadV08} chưa đọc` : 'Thông báo'" title="Thông báo"><AppIcon name="notifications" :size="21" /><span v-if="unreadV08" class="sp-topbar-badge" aria-hidden="true">{{ unreadV08>99?'99+':unreadV08 }}</span></RouterLink>
          <span class="sp-action-divider" aria-hidden="true"></span>
          <RouterLink v-if="auth.role!=='Admin'" to="/profile" class="sp-user-link" :title="`${auth.currentUser?.fullName || ''} — Hồ sơ của tôi`" aria-label="Hồ sơ của tôi"><span class="sp-avatar" aria-hidden="true">{{ initials }}</span><span class="sp-user-copy"><strong>{{ auth.currentUser?.fullName }}</strong><small>{{ roleLabel }}</small></span></RouterLink>
          <div v-else class="sp-user-link" :title="auth.currentUser?.email"><span class="sp-avatar sp-avatar-admin" aria-hidden="true">{{ initials }}</span><span class="sp-user-copy"><strong>{{ auth.currentUser?.fullName }}</strong><small>{{ roleLabel }}</small></span></div>
          <button type="button" class="sp-logout" :disabled="signingOut" :aria-label="signingOut?'Đang đăng xuất':'Đăng xuất'" title="Đăng xuất" @click="signOut"><AppIcon name="logout" :size="18" /><span>{{ signingOut?'Đang thoát…':'Đăng xuất' }}</span></button>
        </div>
      </header>
      <main id="app-main" class="main-content sp-main-content" tabindex="-1"><RouterView /></main>
    </div>
  </div>
</template>
<style scoped>
.sp-layout { display:grid; grid-template-columns:276px minmax(0,1fr); min-height:100vh; background:#f5f7fc; }
.sp-layout-compact { grid-template-columns:84px minmax(0,1fr); }
.sp-sidebar { min-width:0; height:100vh; height:100svh; position:sticky; top:0; border-right:1px solid #e6ecf5; background:#fff; }
.sp-main-column { min-width:0; }
.sp-topbar { position:sticky; top:0; z-index:20; display:flex; align-items:center; justify-content:space-between; gap:24px; min-height:96px; padding:21px clamp(22px,3vw,44px); border-bottom:1px solid #e6ecf5; background:#ffffffed; backdrop-filter:blur(12px); }
.sp-page-heading { display:flex; align-items:center; gap:13px; min-width:0; }
.sp-page-titles { min-width:0; }
.sp-breadcrumb { display:flex; align-items:center; gap:7px; color:#8492a8; font-size:11px; line-height:1.4; }
.sp-breadcrumb a { display:flex; padding:2px; color:#8b9bb3; border-radius:4px; }
.sp-breadcrumb a:hover { color:#245cda; }
.sp-breadcrumb>svg { color:#a4b0c3; flex:none; }
.sp-breadcrumb span { white-space:nowrap; }
.sp-page-titles h1 { font-size:23px; line-height:1.35; font-weight:750; letter-spacing:-.6px; color:#1c304c; margin:6px 0 0; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.sp-topbar-actions { display:flex; align-items:center; gap:20px; flex:none; }
.sp-icon-button { position:relative; display:grid; place-items:center; flex:none; width:42px; height:42px; padding:0; color:#6b7d98; border:1px solid #e5ebf5; border-radius:12px; background:#fff; cursor:pointer; text-decoration:none; }
.sp-icon-button:hover { color:#245dd8; background:#f3f7ff; border-color:#cbdcfa; }
.sp-topbar-badge { position:absolute; right:-5px; top:-5px; min-width:19px; height:19px; display:grid; place-items:center; border:2px solid #fff; border-radius:7px; padding:0 3px; background:#eb5d72; color:#fff; font-size:9px; font-weight:750; }
.sp-action-divider { width:1px; height:31px; background:#e6ebf3; }
.sp-user-link { display:flex; align-items:center; gap:11px; min-width:0; color:inherit; border-radius:10px; text-decoration:none; }
.sp-avatar { display:grid; place-items:center; width:40px; height:40px; flex:none; border-radius:12px; background:#eaf0ff; color:#2f5fbd; font-size:13px; font-weight:750; border:1px solid #dce6fa; }
.sp-avatar-admin { color:#6b4ca6; background:#f2edfc; border-color:#e8dff8; }
.sp-user-copy { max-width:175px; }
.sp-user-copy strong { display:block; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; color:#344867; font-size:13px; line-height:1.4; font-weight:700; }
.sp-user-copy small { display:block; font-size:11px; line-height:1.5; color:#8a98ae; margin-top:2px; }
.sp-user-link[href]:hover .sp-user-copy strong { color:#2457c6; }
.sp-user-link[href]:hover .sp-avatar { background:#e0eaff; }
.sp-logout { display:flex; align-items:center; justify-content:center; gap:8px; min-height:38px; padding:9px 13px; border:1px solid #dfe7f4; border-radius:10px; background:#fff; color:#5a6d8b; font-size:12px; font-weight:650; cursor:pointer; white-space:nowrap; }
.sp-logout:hover:not(:disabled) { color:#ba4358; border-color:#f1d2da; background:#fff8fa; }
.sp-logout:disabled { opacity:.6; cursor:wait; }
.sp-main-content { width:100%; outline:none; }
.sp-mobile-menu { display:none; }
.sp-nav-drawer { height:100vh; height:100svh; max-height:none; width:min(300px,calc(100vw - 40px)); max-width:none; margin:0 auto 0 0; padding:0; border:0; border-right:1px solid #e4eaf5; background:#fff; color:#223550; box-shadow:10px 0 45px #1b355d1a; }
.sp-nav-drawer::backdrop { background:#14213c66; backdrop-filter:blur(2px); }
.sp-nav-drawer :deep(.sp-nav-brand-row) { padding-top:22px; padding-bottom:21px; }
.sp-skip { position:fixed; z-index:100; top:10px; left:15px; padding:12px 18px; background:#1d50bf; color:#fff; border-radius:8px; transform:translateY(-160%); font-size:14px; }
.sp-skip:focus { transform:translateY(0); }
.sp-topbar :is(a,button):focus-visible { outline:3px solid #a7c2ff; outline-offset:3px; }
@media(max-width:1150px) { .sp-topbar { gap:16px; padding-left:24px; padding-right:24px; }.sp-topbar-actions { gap:14px; }.sp-user-copy { max-width:110px; }.sp-logout span { display:none; }.sp-logout { width:39px; height:39px; padding:8px; } }
@media(max-width:900px) { .sp-layout,.sp-layout-compact { grid-template-columns:minmax(0,1fr); }.sp-sidebar { display:none; }.sp-mobile-menu { display:grid; }.sp-topbar { min-height:86px; padding:16px 22px; }.sp-user-copy { max-width:140px; } }
@media(max-width:600px) { .sp-topbar { min-height:78px; gap:10px; padding:13px 16px; }.sp-page-heading { gap:9px; flex:1; }.sp-topbar-actions { gap:9px; }.sp-page-titles h1 { font-size:17px; letter-spacing:-.4px; max-width:100%; margin-top:4px; }.sp-breadcrumb { font-size:9px; gap:3px; }.sp-breadcrumb>a,.sp-breadcrumb>svg { display:none; }.sp-icon-button { width:36px; height:38px; border-radius:10px; }.sp-user-copy,.sp-action-divider { display:none; }.sp-avatar { width:35px; height:37px; border-radius:10px; font-size:11px; }.sp-logout { height:37px; width:33px; padding:6px; border-color:transparent; }.sp-user-link { gap:0; }.sp-topbar-badge { right:-3px; }.sp-main-content { padding:20px 16px 40px; } }
</style>
