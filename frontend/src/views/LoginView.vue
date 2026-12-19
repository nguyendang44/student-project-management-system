<script setup lang="ts">
import { nextTick, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { HttpError } from '../api/client'

const email = ref('')
const password = ref('')
const busy = ref(false)
const error = ref('')
const invalidCredentials = ref(false)
const showPassword = ref(false)
const capsLock = ref(false)
const passwordInput = ref<HTMLInputElement | null>(null)
const errorNotice = ref<HTMLParagraphElement | null>(null)
const helpDialog = ref<HTMLDialogElement | null>(null)
const helpTitle = ref('Khôi phục mật khẩu')
const auth = useAuthStore()
const router = useRouter()
const route = useRoute()

function clearError() { error.value = ''; invalidCredentials.value = false }
function checkCaps(event: KeyboardEvent) { capsLock.value = event.getModifierState?.('CapsLock') ?? false }
async function togglePassword() {
  showPassword.value = !showPassword.value
  await nextTick()
  passwordInput.value?.focus({ preventScroll: true })
}
function openHelp(title: string) {
  helpTitle.value = title
  helpDialog.value?.showModal()
}
async function submit() {
  if (busy.value) return
  clearError()
  if (!email.value.trim() || !password.value) { error.value = 'Vui lòng nhập email và mật khẩu.'; return }
  busy.value = true
  try {
    await auth.login(email.value.trim(), password.value)
    showPassword.value = false
    capsLock.value = false
    const requested = route.query.next
    const next = typeof requested === 'string' && requested.startsWith('/') &&
      !requested.startsWith('//') && !/[\\\u0000-\u001f]/.test(requested) ? requested : '/dashboard'
    await router.replace(next)
  } catch (err) {
    if (err instanceof HttpError) {
      invalidCredentials.value = err.status === 401
      error.value = err.status === 401 ? 'Email hoặc mật khẩu không đúng. Vui lòng kiểm tra lại.'
        : err.status === 403 ? 'Tài khoản chưa được phép truy cập. Vui lòng liên hệ quản trị viên.'
        : err.status === 429 ? 'Bạn đã thử đăng nhập nhiều lần. Vui lòng đợi một lát rồi thử lại.'
        : err.status >= 500 ? 'Hệ thống đang gặp sự cố. Vui lòng thử lại sau.'
        : 'Chưa thể đăng nhập. Vui lòng kiểm tra thông tin và thử lại.'
    } else {
      error.value = err instanceof TypeError
        ? 'Không kết nối được máy chủ. Vui lòng kiểm tra kết nối rồi thử lại.'
        : 'Không thể hoàn tất đăng nhập. Vui lòng thử lại.'
    }
    await nextTick()
    errorNotice.value?.focus({ preventScroll: true })
  } finally { busy.value = false }
}
</script>

<template>
  <main class="signin-page">
    <div class="signin-shell">
      <section class="signin-intro" aria-label="Giới thiệu StudentProjects">
        <div class="signin-brand">
          <span class="signin-brand-mark" aria-hidden="true">SP</span>
          <div><strong>StudentProjects</strong><span>Hệ thống quản lý đồ án sinh viên</span></div>
        </div>
        <div class="signin-message">
          <h2>Theo dõi đồ án. <br>Kết nối hướng dẫn. <br>Ghi nhận tiến độ.</h2>
          <p>Quản lý công việc và báo cáo trong cùng một hệ thống.</p>
        </div>
        <ul class="signin-features">
          <li><span class="signin-feature-icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m3 5 2 2 3-4M11 5h10M3 12l2 2 3-4m3 2h10M3 19l2 2 3-4m3 2h10" /></svg></span><span>Theo dõi tiến độ và Milestone</span></li>
          <li><span class="signin-feature-icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M21 11.5a9 9 0 0 1-9 8.5 11 11 0 0 1-4-.8L3 21l1.8-5a9 9 0 1 1 16.2-4.5Z" /><path d="M8 11h.01M12 11h.01M16 11h.01" stroke-width="3" /></svg></span><span>Trao đổi với giảng viên hướng dẫn</span></li>
          <li><span class="signin-feature-icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M8 4H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2h-3M9 2h6v4H9zM7 11h10M7 15h5m2 2 2 2 4-4" /></svg></span><span>Đối chiếu báo cáo với GitHub</span></li>
        </ul>
        <div class="signin-art" aria-hidden="true">
          <div class="art-orbit orbit-one"></div><div class="art-orbit orbit-two"></div>
          <div class="art-card art-back"></div><div class="art-card art-middle"></div>
          <div class="art-card art-front">
            <div class="art-row"><span class="art-check">✓</span><i></i></div>
            <div class="art-row"><span class="art-check">✓</span><i></i></div>
            <div class="art-row"><span class="art-check art-pending"></span><i></i></div>
          </div>
          <div class="art-done"><svg viewBox="0 0 24 24"><path d="m5 12 4 4L19 6" /></svg></div>
        </div>
      </section>

      <section class="signin-form-panel" aria-labelledby="signin-title">
        <header class="signin-heading"><h1 id="signin-title">Đăng nhập</h1><p>Chào mừng bạn quay lại StudentProjects</p></header>
        <p v-if="route.query.passwordChanged === '1'" class="signin-success" role="status">Đã đổi mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.</p>
        <form class="signin-form" :aria-busy="busy" @submit.prevent="submit">
          <div class="signin-field">
            <label for="signin-email">Email</label>
            <div class="signin-input-wrap">
              <svg class="signin-input-icon" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="m3 7 9 6 9-6" /></svg>
              <input id="signin-email" v-model.trim="email" name="email" type="email" autocomplete="username" autocapitalize="none" :spellcheck="false" required maxlength="256" placeholder="Nhập email của bạn" :disabled="busy" :aria-invalid="invalidCredentials || undefined" :aria-describedby="error ? 'signin-error' : undefined" @input="clearError">
            </div>
          </div>
          <div class="signin-field">
            <label for="signin-password">Mật khẩu</label>
            <div class="signin-input-wrap">
              <svg class="signin-input-icon" viewBox="0 0 24 24" aria-hidden="true"><rect x="4" y="10" width="16" height="11" rx="2" /><path d="M8 10V7a4 4 0 0 1 8 0v3" /></svg>
              <input id="signin-password" ref="passwordInput" v-model="password" name="password" :type="showPassword ? 'text' : 'password'" autocomplete="current-password" required placeholder="Nhập mật khẩu" class="signin-password" :disabled="busy" :aria-invalid="invalidCredentials || undefined" :aria-describedby="[error ? 'signin-error' : '', capsLock ? 'signin-caps' : ''].filter(Boolean).join(' ') || undefined" @input="clearError" @keydown="checkCaps" @keyup="checkCaps" @blur="capsLock = false">
              <button class="signin-eye" type="button" :aria-label="showPassword ? 'Ẩn mật khẩu' : 'Hiện mật khẩu'" :aria-pressed="showPassword" :disabled="busy" @click="togglePassword">
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z" /><circle cx="12" cy="12" r="3" /><path v-if="showPassword" d="m3 3 18 18" /></svg>
              </button>
            </div>
            <p v-if="capsLock" id="signin-caps" class="signin-caps" role="status">Caps Lock đang bật.</p>
          </div>
          <div class="signin-forgot"><button type="button" class="signin-link" @click="openHelp('Khôi phục mật khẩu')">Quên mật khẩu?</button></div>
          <p v-if="error" id="signin-error" ref="errorNotice" class="signin-error" role="alert" tabindex="-1">{{ error }}</p>
          <button class="signin-submit" type="submit" :disabled="busy">
            <span v-if="busy" class="signin-spinner" aria-hidden="true"></span><span aria-live="polite">{{ busy ? 'Đang đăng nhập…' : 'Đăng nhập' }}</span>
            <svg v-if="!busy" viewBox="0 0 24 24" aria-hidden="true"><path d="M4 12h16m-6-6 6 6-6 6" /></svg>
          </button>
        </form>
        <div class="signin-account-help"><span>Chưa có tài khoản?</span> <button type="button" class="signin-link" @click="openHelp('Liên hệ quản trị viên')">Liên hệ quản trị viên</button></div>
        <p class="signin-safety"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m12 2 8 3v6c0 5-8 11-8 11S4 16 4 11V5l8-3Z" /><path d="m8 11 3 3 5-5" /></svg><span>Đăng xuất sau khi dùng máy tính chung.</span></p>
      </section>
    </div>
    <footer class="signin-footer">StudentProjects <span aria-hidden="true">—</span> Hệ thống quản lý đồ án sinh viên</footer>
    <dialog ref="helpDialog" class="signin-dialog" aria-labelledby="signin-help-title" aria-describedby="signin-help-description">
      <h2 id="signin-help-title">{{ helpTitle }}</h2>
      <p id="signin-help-description">Vui lòng liên hệ quản trị viên hoặc bộ phận quản lý đồ án của đơn vị để được cấp tài khoản hoặc đặt lại mật khẩu.</p>
      <p>Cung cấp email tài khoản và mã sinh viên hoặc mã giảng viên để hỗ trợ xác minh. Không gửi mật khẩu của bạn cho người khác.</p>
      <form method="dialog"><button autofocus type="submit">Đã hiểu</button></form>
    </dialog>
  </main>
</template>

<style scoped>
.signin-page { min-height:100vh; min-height:100svh; display:flex; flex-direction:column; align-items:center; justify-content:center; gap:24px; padding:40px 28px 26px; color:#14213d; background:radial-gradient(ellipse at 15% 35%,#e6efff 0,transparent 55%),radial-gradient(ellipse at 95% 85%,#e8f1ff 0,transparent 45%),#f3f6fd; }
.signin-shell { width:100%; max-width:1200px; display:grid; grid-template-columns:1.08fr 1fr; background:#fff; border:1px solid #e1e8f6; border-radius:24px; overflow:hidden; box-shadow:0 22px 70px #385e9b12; }
.signin-intro { position:relative; isolation:isolate; overflow:hidden; display:flex; flex-direction:column; padding:44px 48px 24px; background:linear-gradient(135deg,#e3ebff,#d7e3ff 75%,#dce9ff); }
.signin-intro::before { content:''; position:absolute; z-index:-1; border:1px solid #a8c2ff70; border-radius:50%; width:640px; height:570px; top:-360px; left:260px; transform:rotate(25deg); }
.signin-brand { display:flex; gap:16px; align-items:center; }
.signin-brand-mark { width:62px; height:62px; flex:none; display:grid; place-items:center; border-radius:15px; background:linear-gradient(145deg,#2868f7,#1650cf); color:#fff; font-size:28px; font-weight:800; box-shadow:0 5px 12px #2057db13; }
.signin-brand strong { display:block; font-size:26px; font-weight:750; letter-spacing:-.8px; }
.signin-brand span:not(.signin-brand-mark) { display:block; margin-top:5px; font-size:14px; color:#425674; line-height:1.5; }
.signin-message { margin-top:36px; }
.signin-message h2 { margin:0; font-size:clamp(28px,3.1vw,40px); letter-spacing:-1.3px; line-height:1.3; font-weight:780; color:#101f42; }
.signin-message p { font-size:16px; line-height:1.7; margin:16px 0 0; color:#435676; max-width:440px; }
.signin-features { display:grid; gap:17px; margin:27px 0 0; padding:0; list-style:none; }
.signin-features li { display:flex; align-items:center; gap:16px; font-size:15px; font-weight:650; line-height:1.5; }
.signin-feature-icon { display:grid; place-items:center; width:44px; height:44px; flex:none; border-radius:12px; color:#2359dc; background:#f6f9ff9c; }
.signin-feature-icon svg { width:25px; height:25px; fill:none; stroke:currentColor; stroke-width:1.8; stroke-linecap:round; stroke-linejoin:round; }
.signin-art { position:relative; height:175px; width:100%; margin:15px auto 0; }
.art-card { position:absolute; width:215px; height:126px; border:1.5px solid #fff; border-radius:16px; box-shadow:0 13px 24px #4774c72b; }
.art-back { left:calc(50% - 150px); top:23px; transform:rotate(-12deg); background:linear-gradient(145deg,#f7faffad,#c0d2fc); }
.art-middle { left:calc(50% - 107px); top:40px; transform:rotate(-6deg); background:linear-gradient(145deg,#f4f8ffe6,#c1d3ff); }
.art-front { left:calc(50% - 63px); top:52px; padding:22px; transform:rotate(-5deg); background:linear-gradient(145deg,#fff,#f2f6ff); }
.art-row { display:flex; align-items:center; gap:12px; margin-bottom:9px; }
.art-check { display:grid; place-items:center; background:#3975fa; color:white; width:21px; height:21px; flex:none; border-radius:50%; font-weight:700; font-size:14px; }
.art-row i { display:block; background:#c0d2fe; height:9px; width:125px; border-radius:9px; }
.art-row:last-child i { width:90px; background:#d9e2f5; }
.art-pending { background:transparent; border:3px solid #c5cfe2; }
.art-done { position:absolute; width:49px; height:49px; border-radius:50%; background:linear-gradient(135deg,#4580ff,#1c55df); color:#fff; display:grid; place-items:center; left:calc(50% + 125px); top:127px; box-shadow:0 8px 12px #3062d92b; }
.art-done svg { width:30px; height:30px; fill:none; stroke:currentColor; stroke-width:2.6; stroke-linecap:round; stroke-linejoin:round; }
.art-orbit { position:absolute; width:600px; height:130px; border:1px solid #9ebcfa7a; border-radius:50%; top:100px; left:-150px; transform:rotate(9deg); z-index:-1; }
.orbit-two { left:100px; top:65px; transform:rotate(-20deg); }
.signin-form-panel { align-self:center; padding:52px 48px 42px; min-width:0; }
.signin-heading h1 { margin:0; font-size:38px; letter-spacing:-1.1px; line-height:1.25; color:#101d3b; }
.signin-heading p { margin:13px 0 0; font-size:16px; color:#56637a; line-height:1.6; }
.signin-form { margin-top:36px; }
.signin-field + .signin-field { margin-top:25px; }
.signin-field label { display:block; margin-bottom:10px; font-size:15px; font-weight:650; }
.signin-input-wrap { position:relative; }
.signin-input-wrap input { display:block; width:100%; min-width:0; min-height:52px; padding:13px 15px 13px 46px; background:#fff; border:1px solid #c3cde0; border-radius:10px; color:#20314f; font-size:15px; line-height:1.5; transition:border-color .15s,box-shadow .15s; }
.signin-input-wrap input::placeholder { color:#748099; opacity:1; }
.signin-input-wrap input:focus { outline:none; border-color:#2d63df; box-shadow:0 0 0 3px #dce8ff; }
.signin-input-wrap input:disabled { background:#f5f7fb; }
.signin-input-wrap input[aria-invalid=true] { border-color:#be3f3f; }
.signin-input-wrap input.signin-password { padding-right:51px; }
.signin-input-icon { position:absolute; top:15px; left:15px; width:22px; height:22px; color:#6e7c94; fill:none; stroke:currentColor; stroke-width:1.7; pointer-events:none; }
.signin-eye { position:absolute; right:4px; top:4px; display:grid; place-items:center; width:44px; height:44px; border:0; border-radius:7px; color:#687891; background:transparent; cursor:pointer; padding:10px; }
.signin-eye svg { width:23px; height:23px; fill:none; stroke:currentColor; stroke-width:1.6; stroke-linecap:round; }
.signin-eye:hover { background:#f0f5ff; color:#245bd8; }
.signin-forgot { display:flex; justify-content:flex-end; margin-top:15px; }
.signin-link { display:inline; border:0; padding:0; background:none; color:#2257cc; cursor:pointer; font-size:14px; line-height:1.5; font-weight:600; text-align:inherit; }
.signin-link:hover { text-decoration:underline; text-underline-offset:3px; }
.signin-submit { display:flex; align-items:center; justify-content:center; gap:12px; width:100%; position:relative; margin-top:30px; border:0; border-radius:10px; background:#245be0; color:white; font-size:16px; font-weight:700; padding:15px 45px; min-height:54px; cursor:pointer; box-shadow:0 3px 6px #2254ca12; transition:background .15s; }
.signin-submit:hover:not(:disabled) { background:#1d4fc8; }
.signin-submit svg { width:23px; height:23px; position:absolute; right:20px; fill:none; stroke:currentColor; stroke-width:1.8; stroke-linecap:round; stroke-linejoin:round; }
.signin-submit:disabled { opacity:.7; cursor:wait; }
.signin-eye:disabled { opacity:.5; cursor:wait; }
.signin-account-help { border-top:1px solid #dde4f0; padding-top:24px; margin-top:30px; color:#33435d; text-align:center; font-size:14px; line-height:1.8; }
.signin-account-help .signin-link { margin-left:4px; }
.signin-safety { display:flex; justify-content:center; align-items:flex-start; gap:10px; margin:26px 0 0; color:#61708a; font-size:13px; line-height:1.6; }
.signin-safety svg { width:22px; height:24px; flex:none; fill:none; stroke:currentColor; stroke-width:1.6; stroke-linecap:round; stroke-linejoin:round; }
.signin-footer { text-align:center; color:#5e7193; font-size:13px; line-height:1.6; }
.signin-footer span { padding:0 4px; }
.signin-success { margin:22px 0 0; padding:12px 14px; border:1px solid #b8ddcd; background:#f0faf5; color:#21664a; border-radius:9px; font-size:14px; line-height:1.6; }
.signin-error { margin:17px 0 0; padding:12px 14px; border:1px solid #f4b5b5; background:#fff3f3; color:#a22929; border-radius:9px; font-size:14px; line-height:1.6; }
.signin-caps { margin:8px 0 0; color:#8c5700; font-size:13px; }
.signin-page button:focus-visible { outline:3px solid #7ca6ff; outline-offset:4px; }
.signin-spinner { width:18px; height:18px; border:2px solid #ffffff66; border-top-color:#fff; border-radius:50%; animation:signin-spin 1s linear infinite; }
.signin-dialog { width:min(440px,calc(100vw - 36px)); max-height:calc(100svh - 36px); margin:auto; border:1px solid #d8e2f2; border-radius:18px; padding:28px; color:#20314f; box-shadow:0 24px 80px #14213d30; }
.signin-dialog::backdrop { background:#13213c66; }
.signin-dialog h2 { font-size:22px; margin:0 0 16px; }
.signin-dialog p { font-size:15px; line-height:1.7; color:#52627a; }
.signin-dialog button { display:block; margin:24px 0 0 auto; border:0; border-radius:8px; background:#245be0; color:#fff; padding:11px 22px; font-weight:650; cursor:pointer; }
@keyframes signin-spin { to { transform:rotate(360deg); } }
@media(min-width:1500px) { .signin-page { padding-top:56px; padding-bottom:36px; gap:28px; } }
@media(max-width:1050px) and (min-width:761px) { .signin-intro { padding:38px 30px 25px; }.signin-form-panel { padding:42px 32px; }.signin-brand strong { font-size:23px; }.signin-brand span:not(.signin-brand-mark) { font-size:12px; }.signin-brand-mark { width:52px; height:52px; font-size:24px; }.signin-message h2 { font-size:31px; }.signin-features li { font-size:14px; } }
@media(max-width:760px) { .signin-page { padding:22px 16px; gap:20px; justify-content:flex-start; }.signin-shell { max-width:500px; grid-template-columns:1fr; border-radius:20px; }.signin-intro { padding:26px 25px; }.signin-brand-mark { width:48px; height:48px; font-size:22px; border-radius:12px; }.signin-brand { gap:12px; }.signin-brand strong { font-size:23px; }.signin-brand span:not(.signin-brand-mark) { font-size:12px; }.signin-message { margin-top:22px; }.signin-message h2 { font-size:27px; letter-spacing:-.7px; line-height:1.3; }.signin-message h2 br { display:none; }.signin-message h2 br::after { content:' '; }.signin-message p { font-size:14px; margin-top:12px; }.signin-features,.signin-art { display:none; }.signin-form-panel { padding:30px 25px; }.signin-heading h1 { font-size:30px; }.signin-heading p { font-size:14px; }.signin-form { margin-top:26px; }.signin-account-help { padding-top:20px; }.signin-safety { margin-top:22px; }.signin-footer { max-width:310px; font-size:12px; } }
@media(prefers-reduced-motion:reduce) { .signin-spinner { animation:none; }.signin-input-wrap input,.signin-submit { transition:none; } }
</style>
