<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { usersApi } from '../features/users/users.api'
import { authApi } from '../features/auth/auth.api'
import { HttpError } from '../api/client'
import { useAuthStore } from '../stores/auth'
import type { ManagedUser } from '../features/users/users.types'

const router=useRouter(), auth=useAuthStore()
const profile=ref<ManagedUser|null>(null), loading=ref(true), loadError=ref(''), changing=ref(false), changeError=ref('')
const helpDialog=ref<HTMLDialogElement|null>(null), errorNotice=ref<HTMLParagraphElement|null>(null)
const passwordForm=reactive({currentPassword:'',newPassword:'',confirmPassword:''})
type PasswordKey=keyof typeof passwordForm
const visible=reactive<Record<PasswordKey,boolean>>({currentPassword:false,newPassword:false,confirmPassword:false})
const fields:{key:PasswordKey;label:string;autocomplete:string;placeholder:string}[]=[
  {key:'currentPassword',label:'Mật khẩu hiện tại',autocomplete:'current-password',placeholder:'Nhập mật khẩu hiện tại'},
  {key:'newPassword',label:'Mật khẩu mới',autocomplete:'new-password',placeholder:'Nhập mật khẩu mới'},
  {key:'confirmPassword',label:'Xác nhận mật khẩu mới',autocomplete:'new-password',placeholder:'Nhập lại mật khẩu mới'},
]
const fieldError=ref<PasswordKey|null>(null), capsField=ref<PasswordKey|null>(null)
const roleLabel=computed(()=>profile.value?.role==='Lecturer'?'Giảng viên':'Sinh viên')
const initials=computed(()=>{
  const parts=(profile.value?.fullName||'SP').trim().split(/\s+/)
  return (parts.length>1?parts[0]!.slice(0,1)+parts[parts.length-1]!.slice(0,1):parts[0]!.slice(0,2)).toLocaleUpperCase('vi-VN')
})
const details=computed(()=>profile.value ? [
  {label:'Họ tên',value:profile.value.fullName}, {label:'Email',value:profile.value.email},
  ...(profile.value.role==='Student'?[{label:'Mã sinh viên',value:profile.value.studentCode},{label:'Khoa',value:profile.value.faculty}]
    :[{label:'Chuyên môn',value:profile.value.specialty}]),
  {label:'Vai trò',value:roleLabel.value}, {label:'Trạng thái',value:profile.value.isActive?'Đang hoạt động':'Đã khóa'},
]:[])
let disposed=false, loadSequence=0
function resetPasswords() { for(const {key} of fields){passwordForm[key]='';visible[key]=false}capsField.value=null }
async function loadProfile() {
  const actor=auth.currentUser?.userId, sequence=++loadSequence
  loading.value=true;loadError.value='';profile.value=null
  try {
    const result=await usersApi.ownProfile()
    if(!disposed && sequence===loadSequence && auth.currentUser?.userId===actor)profile.value=result
  } catch(err) {
    if(!disposed && sequence===loadSequence)loadError.value=err instanceof HttpError && err.status===401
      ? 'Phiên đăng nhập đã hết hiệu lực. Vui lòng đăng nhập lại.' : 'Chưa tải được hồ sơ. Vui lòng thử lại.'
  } finally { if(!disposed && sequence===loadSequence)loading.value=false }
}
function clearChangeError() { changeError.value='';fieldError.value=null }
function checkCaps(event:KeyboardEvent,key:PasswordKey) { capsField.value=event.getModifierState?.('CapsLock')?key:null }
async function fail(message:string,key?:PasswordKey) {
  changeError.value=message;fieldError.value=key??null
  await nextTick();errorNotice.value?.focus({preventScroll:true})
}
async function changePassword() {
  if(changing.value || !profile.value || !profile.value.isActive)return
  clearChangeError()
  if(!passwordForm.currentPassword){await fail('Vui lòng nhập mật khẩu hiện tại.','currentPassword');return}
  if(!passwordForm.newPassword.trim() || passwordForm.newPassword.length<12 || passwordForm.newPassword.length>128){await fail('Mật khẩu mới cần từ 12 đến 128 ký tự.','newPassword');return}
  if(passwordForm.newPassword!==passwordForm.confirmPassword){await fail('Xác nhận mật khẩu mới chưa khớp.','confirmPassword');return}
  if(passwordForm.newPassword===passwordForm.currentPassword){await fail('Mật khẩu mới cần khác mật khẩu hiện tại.','newPassword');return}
  const actor=auth.currentUser?.userId, token=auth.accessToken
  changing.value=true
  try {
    await authApi.changePassword({...passwordForm})
    resetPasswords()
    if(auth.currentUser?.userId===actor && auth.accessToken===token) {
      auth.clear()
      await router.replace({path:'/login',query:{passwordChanged:'1'}})
    }
  } catch(err) {
    if(disposed || auth.currentUser?.userId!==actor || auth.accessToken!==token)return
    if(err instanceof HttpError && err.status===401){resetPasswords();auth.clear();await router.replace('/login');return}
    if(err instanceof HttpError) {
      const messages:Record<string,string>={CURRENT_PASSWORD_INCORRECT:'Mật khẩu hiện tại không đúng.',PASSWORD_CONFIRMATION_MISMATCH:'Xác nhận mật khẩu mới chưa khớp.',PASSWORD_UNCHANGED:'Mật khẩu mới cần khác mật khẩu hiện tại.',INVALID_PASSWORD:'Mật khẩu mới cần từ 12 đến 128 ký tự.'}
      const code=err.payload?.code??''
      await fail(messages[code]??(err.status===429?'Bạn đã thử nhiều lần. Vui lòng đợi một lát rồi thử lại.':err.status===404?'Chức năng đổi mật khẩu chưa sẵn sàng. Vui lòng liên hệ quản trị viên.':'Chưa đổi được mật khẩu. Vui lòng thử lại.'),code==='CURRENT_PASSWORD_INCORRECT'?'currentPassword':undefined)
    } else await fail('Không kết nối được máy chủ. Vui lòng kiểm tra kết nối rồi thử lại.')
  } finally { if(!disposed)changing.value=false }
}
onMounted(()=>{void loadProfile()})
onUnmounted(()=>{disposed=true;loadSequence++;resetPasswords()})
</script>
<template>
  <section class="profile-page" aria-labelledby="profile-title" :aria-busy="loading">
    <header class="profile-heading"><span class="profile-eyebrow">TÀI KHOẢN</span><h2 id="profile-title">Hồ sơ của tôi</h2><p>Thông tin tài khoản và bảo mật của bạn.</p></header>
    <div v-if="loading" class="profile-state" role="status">Đang tải hồ sơ…</div>
    <div v-else-if="loadError" class="profile-state profile-load-error"><p role="alert">{{ loadError }}</p><button type="button" class="profile-secondary" @click="loadProfile">Thử lại</button></div>
    <template v-else-if="profile">
      <div class="profile-grid">
        <aside class="profile-card identity-card" aria-label="Thông tin nhận diện">
          <span class="identity-avatar" aria-hidden="true">{{ initials }}</span><h3>{{ profile.fullName }}</h3><span class="identity-role">{{ roleLabel }}</span>
          <p class="identity-status" :class="{'is-inactive':!profile.isActive}"><span aria-hidden="true"></span>{{ profile.isActive?'Đang hoạt động':'Đã khóa' }}</p>
          <p class="identity-email"><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="m3 7 9 6 9-6" /></svg><span>{{ profile.email }}</span></p>
          <p class="identity-note">Thông tin do quản trị viên quản lý</p>
        </aside>
        <article class="profile-card personal-card" aria-labelledby="personal-title">
          <div class="profile-card-heading"><h3 id="personal-title"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 21v-2a6 6 0 0 0-6-6h-4a6 6 0 0 0-6 6v2M12 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8" /></svg>Thông tin cá nhân</h3><span class="readonly-badge">Chỉ xem</span></div>
          <dl class="profile-details"><div v-for="detail in details" :key="detail.label"><dt>{{ detail.label }}</dt><dd :class="{'is-empty':!detail.value?.trim()}">{{ detail.value?.trim() || 'Chưa cập nhật' }}</dd></div></dl>
          <div class="profile-support"><div><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v6M12 7h.01" /></svg><p>Thông tin chưa chính xác? Liên hệ quản trị viên để cập nhật.</p></div><button type="button" class="profile-secondary" @click="helpDialog?.showModal()">Liên hệ quản trị viên</button></div>
        </article>
      </div>
      <section class="profile-card password-card" aria-labelledby="password-title" :aria-busy="changing">
        <div class="profile-card-heading"><h3 id="password-title"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m12 2 8 3v6c0 5-8 11-8 11S4 16 4 11V5l8-3Z" /><path d="m8 11 3 3 5-5" /></svg>Đổi mật khẩu</h3></div>
        <p class="password-description">Sử dụng mật khẩu riêng để bảo vệ tài khoản của bạn.</p>
        <form @submit.prevent="changePassword">
          <div class="password-fields"><div v-for="field in fields" :key="field.key" class="password-field">
            <label :for="`profile-${field.key}`">{{ field.label }}</label><div class="password-input-wrap">
              <input :id="`profile-${field.key}`" v-model="passwordForm[field.key]" :name="field.key" :type="visible[field.key]?'text':'password'" :autocomplete="field.autocomplete" :placeholder="field.placeholder" required :maxlength="field.key==='currentPassword'?1024:128" :minlength="field.key==='currentPassword'?undefined:12" :disabled="changing || !profile.isActive" :aria-invalid="fieldError===field.key || undefined" :aria-describedby="[fieldError===field.key?'profile-password-error':'',field.key!=='currentPassword'?'profile-password-policy':'',capsField===field.key?'profile-caps':''].filter(Boolean).join(' ')||undefined" @input="clearChangeError" @keydown="checkCaps($event,field.key)" @keyup="checkCaps($event,field.key)" @blur="capsField=null">
              <button type="button" :aria-label="`${visible[field.key]?'Ẩn':'Hiện'} ${field.label.toLocaleLowerCase('vi-VN')}`" :aria-pressed="visible[field.key]" :disabled="changing || !profile.isActive" @click="visible[field.key]=!visible[field.key]"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z" /><circle cx="12" cy="12" r="3" /><path v-if="visible[field.key]" d="m3 3 18 18" /></svg></button>
            </div>
          </div></div>
          <p v-if="capsField" id="profile-caps" class="password-caps" role="status">Caps Lock đang bật.</p>
          <p id="profile-password-policy" class="password-policy">Mật khẩu mới từ 12 đến 128 ký tự, khác mật khẩu hiện tại. Sau khi đổi, bạn cần đăng nhập lại; các phiên cũ sẽ hết hiệu lực.</p>
          <p v-if="changeError" id="profile-password-error" ref="errorNotice" class="password-error" role="alert" tabindex="-1">{{ changeError }}</p>
          <div class="password-actions"><p><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v6M12 7h.01" /></svg>Không chia sẻ mật khẩu với người khác.</p><button type="submit" class="profile-primary" :disabled="changing || !profile.isActive"><span v-if="changing" class="profile-spinner" aria-hidden="true"></span>{{ changing?'Đang đổi mật khẩu…':'Đổi mật khẩu' }}</button></div>
        </form>
      </section>
    </template>
    <dialog ref="helpDialog" class="profile-dialog" aria-labelledby="profile-help-title" aria-describedby="profile-help-description"><h3 id="profile-help-title">Cập nhật thông tin hồ sơ</h3><p id="profile-help-description">Liên hệ quản trị viên hoặc bộ phận quản lý đồ án của đơn vị để cập nhật thông tin. Cung cấp họ tên, email tài khoản và nội dung cần điều chỉnh.</p><p v-if="profile" class="profile-help-email">Email tài khoản: <strong>{{ profile.email }}</strong></p><p>Không gửi mật khẩu cho người khác.</p><form method="dialog"><button autofocus type="submit" class="profile-primary">Đã hiểu</button></form></dialog>
  </section>
</template>
<style scoped>
.profile-page { color:#263a58; }
.profile-heading { margin:16px 0 26px; }
.profile-eyebrow { display:inline-block; color:#3e64af; background:#e9efff; padding:7px 11px; font-size:10px; font-weight:750; letter-spacing:.9px; border-radius:6px; }
.profile-heading h2 { margin:17px 0 9px; color:#1c304d; font-size:28px; letter-spacing:-.7px; }
.profile-heading>p { margin:0; color:#8090a7; font-size:14px; line-height:1.6; }
.profile-grid { display:grid; grid-template-columns:260px minmax(0,1fr); gap:20px; align-items:stretch; }
.profile-card { border:1px solid #e2e9f3; border-radius:17px; background:#fff; box-shadow:0 4px 15px #274f8d03; min-width:0; }
.identity-card { padding:28px 24px 22px; text-align:center; display:flex; flex-direction:column; align-items:center; }
.identity-avatar { display:grid; place-items:center; flex:none; width:94px; height:94px; border-radius:50%; background:linear-gradient(135deg,#e5edff,#dbe7ff); color:#265dd4; font-size:32px; font-weight:750; }
.identity-card h3 { font-size:22px; letter-spacing:-.4px; margin:16px 0 13px; overflow-wrap:anywhere; line-height:1.4; }
.identity-role { background:#eaf1ff; color:#2c5abd; font-size:12px; font-weight:600; padding:5px 13px; border-radius:7px; }
.identity-status { display:flex; align-items:center; gap:8px; font-size:12px; color:#6e819d; margin:14px 0 0; }
.identity-status>span { width:8px; height:8px; border-radius:50%; background:#56b98f; }
.identity-status.is-inactive>span { background:#bd6c79; }
.identity-email { width:100%; display:flex; align-items:flex-start; gap:10px; padding-top:21px; margin:0; margin-top:auto; color:#4e6383; font-size:12px; line-height:1.6; text-align:left; }
.identity-email span { overflow-wrap:anywhere; min-width:0; }
.identity-email svg { width:18px; height:18px; flex:none; color:#8195b6; margin-top:1px; }
.identity-note { width:100%; font-size:11px; color:#8191a8; line-height:1.6; font-style:italic; padding-top:14px; border-top:1px solid #e6edf6; margin:18px 0 0; }
.personal-card { display:flex; flex-direction:column; padding:25px 26px 24px; }
.profile-card-heading { display:flex; align-items:center; flex-wrap:wrap; gap:12px; }
.profile-card-heading h3 { display:flex; align-items:center; gap:11px; font-size:18px; font-weight:700; margin:0; color:#1e3558; line-height:1.5; }
.profile-card-heading h3 svg { width:23px; height:25px; color:#47658b; flex:none; }
.readonly-badge { display:inline-block; color:#6c7d97; background:#f0f3f9; padding:4px 9px; border-radius:5px; font-size:11px; }
.profile-details { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); column-gap:28px; margin:20px 0 25px; }
.profile-details>div { min-width:0; display:flex; flex-direction:column; gap:7px; padding:15px 0; border-bottom:1px solid #edf1f7; }
.profile-details dt { font-size:12px; font-weight:600; color:#7e8da4; }
.profile-details dd { margin:0; color:#354b6b; font-size:14px; line-height:1.6; overflow-wrap:anywhere; }
.profile-details dd.is-empty { color:#94a1b5; font-style:italic; }
.profile-support { display:flex; gap:14px; justify-content:space-between; align-items:center; margin-top:auto; border-radius:10px; padding:13px 15px; background:#f0f5ff; }
.profile-support>div { display:flex; gap:10px; align-items:flex-start; }
.profile-support svg { width:19px; height:19px; flex:none; color:#4776db; margin-top:1px; }
.profile-support p { margin:0; font-size:12px; line-height:1.6; color:#58719b; }
.profile-secondary { flex:none; border:1px solid #bfcfed; color:#3262bb; padding:9px 12px; border-radius:8px; background:#fff; font-size:11px; font-weight:600; cursor:pointer; line-height:1.5; }
.profile-secondary:hover { background:#f6f9ff; border-color:#8bacdf; }
.password-card { padding:25px 27px 24px; margin-top:22px; }
.password-description { margin:8px 0 27px; color:#8794a8; font-size:13px; line-height:1.6; }
.password-fields { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:22px; }
.password-field { min-width:0; }
.password-field>label { display:block; font-size:12px; font-weight:650; margin-bottom:10px; }
.password-input-wrap { position:relative; }
.password-input-wrap input { display:block; width:100%; min-width:0; min-height:45px; border:1px solid #d8e1ef; border-radius:9px; padding:11px 44px 11px 13px; color:#2b4161; background:#fff; font-size:13px; }
.password-input-wrap input::placeholder { color:#a1adc0; }
.password-input-wrap input:focus { outline:none; border-color:#719de7; box-shadow:0 0 0 3px #e6eeff; }
.password-input-wrap input:disabled { background:#f6f8fb; }
.password-input-wrap input[aria-invalid=true] { border-color:#cb6676; }
.password-input-wrap button { display:grid; place-items:center; width:39px; height:39px; position:absolute; right:3px; top:3px; padding:10px; border:0; background:transparent; border-radius:6px; color:#8092ae; cursor:pointer; }
.password-input-wrap button:hover { background:#f2f6fe; color:#3c68b9; }
.password-input-wrap button svg { width:20px; height:20px; }
.password-policy { margin:15px 0 0; color:#8996ac; font-size:11px; line-height:1.7; }
.password-actions { display:flex; align-items:center; justify-content:space-between; gap:18px; margin-top:24px; }
.password-actions>p { display:flex; align-items:center; gap:8px; color:#7b8da7; font-size:12px; margin:0; line-height:1.7; }
.password-actions svg { width:17px; height:17px; flex:none; color:#7f95b6; }
.profile-primary { display:flex; align-items:center; justify-content:center; gap:8px; min-height:42px; padding:11px 20px; border:0; border-radius:9px; background:#2a60dc; color:#fff; font-size:13px; font-weight:650; cursor:pointer; white-space:nowrap; }
.profile-primary:hover:not(:disabled) { background:#214fc0; }
.profile-page button:disabled { opacity:.6; cursor:wait; }
.profile-page svg { fill:none; stroke:currentColor; stroke-width:1.6; stroke-linecap:round; stroke-linejoin:round; }
.profile-page button:focus-visible { outline:3px solid #acc8fa; outline-offset:3px; }
.profile-state { border:1px solid #e1e8f3; background:#fff; padding:28px; border-radius:15px; color:#71819b; font-size:14px; line-height:1.6; }
.profile-load-error>p { margin:0 0 15px; color:#a44456; }
.password-error { border:1px solid #edbbc3; background:#fff5f6; color:#a44456; border-radius:8px; font-size:13px; line-height:1.6; margin:14px 0 0; padding:11px 13px; }
.password-caps { color:#99650d; font-size:12px; margin:10px 0 0; }
.profile-spinner { width:16px; height:16px; border:2px solid #ffffff66; border-top-color:#fff; border-radius:50%; animation:profile-spin 1s linear infinite; }
@keyframes profile-spin { to { transform:rotate(360deg); } }
.profile-dialog { width:min(450px,calc(100vw - 36px)); max-height:calc(100svh - 36px); margin:auto; border:1px solid #dce5f3; border-radius:17px; padding:27px; color:#2a3e5b; box-shadow:0 20px 60px #19315322; }
.profile-dialog::backdrop { background:#17294266; }
.profile-dialog h3 { margin:0 0 16px; font-size:20px; }
.profile-dialog p { font-size:14px; color:#6b7f9a; line-height:1.7; }
.profile-dialog form { display:flex; justify-content:flex-end; margin-top:22px; }
.profile-help-email { overflow-wrap:anywhere; }
@media(max-width:1150px) { .profile-grid { grid-template-columns:220px minmax(0,1fr); }.profile-support { align-items:flex-start; flex-direction:column; }.personal-card { padding:23px; }.password-fields { gap:16px; } }
@media(max-width:700px) { .profile-grid { grid-template-columns:1fr; }.profile-heading { margin-top:4px; }.profile-heading h2 { font-size:25px; }.identity-card { padding:24px; }.identity-email { justify-content:center; text-align:center; margin-top:0; }.identity-note { max-width:330px; }.profile-details { column-gap:20px; }.personal-card { padding:23px; }.password-card { padding:23px; }.password-fields { grid-template-columns:1fr; gap:19px; }.password-input-wrap input { font-size:16px; }.password-actions { flex-direction:column; align-items:stretch; }.password-actions .profile-primary { width:100%; }.password-actions>p { font-size:11px; } }
@media(max-width:420px) { .profile-details { grid-template-columns:1fr; }.profile-card-heading { gap:9px; }.profile-card-heading h3 { font-size:17px; }.profile-support { padding:12px; } }
@media(prefers-reduced-motion:reduce) { .profile-spinner { animation:none; } }
</style>
