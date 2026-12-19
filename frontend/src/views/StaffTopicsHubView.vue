<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute,useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import AppIcon from '../components/AppIcon.vue'
import StaffTopicDirectory from '../components/StaffTopicDirectory.vue'
import StaffTopicRequests from '../components/StaffTopicRequests.vue'
const auth=useAuthStore(),route=useRoute(),router=useRouter()
const tabs=[{id:'topics',label:'Danh sách đề tài',icon:'reports'},{id:'requests',label:'Yêu cầu hướng dẫn',icon:'lecturerconfirmation'},{id:'history',label:'Lịch sử đăng ký',icon:'automation'}] as const
type Tab=typeof tabs[number]['id']
const active=computed<Tab>(()=>route.query.tab==='registrations'?'history':tabs.some(t=>t.id===route.query.tab)?route.query.tab as Tab:'topics')
const buttons=ref<HTMLButtonElement[]>([])
function select(tab:Tab){if(active.value!==tab)void router.push({path:'/topic-hub',query:{...route.query,tab},hash:route.hash})}
function keydown(event:KeyboardEvent,index:number){const next=event.key==='Home'?0:event.key==='End'?2:event.key==='ArrowRight'?(index+1)%3:event.key==='ArrowLeft'?(index+2)%3:-1;if(next<0)return;event.preventDefault();buttons.value[next]?.focus();select(tabs[next]!.id)}
</script>
<template><section class="topic-staff" :key="auth.currentUser?.userId"><header class="staff-page-heading"><h2>Đề tài và đăng ký</h2><p>Tra cứu đề tài, theo dõi đăng ký và xử lý yêu cầu hướng dẫn.</p></header>
<div class="staff-tabs" role="tablist" aria-label="Đề tài và đăng ký"><button v-for="(tab,index) in tabs" :id="`staff-tab-${tab.id}`" :key="tab.id" ref="buttons" type="button" role="tab" :aria-selected="active===tab.id" :aria-controls="`staff-panel-${tab.id}`" :tabindex="active===tab.id?0:-1" :class="{active:active===tab.id}" @click="select(tab.id)" @keydown="keydown($event,index)"><AppIcon :name="tab.icon" :size="23" />{{tab.label}}</button></div>
<div :id="`staff-panel-${active}`" role="tabpanel" :aria-labelledby="`staff-tab-${active}`" class="staff-panel"><StaffTopicDirectory v-if="active==='topics'" /><StaffTopicRequests v-else :key="active" :history="active==='history'" /></div>
</section></template>
<style src="../styles/staffTopics.css"></style>
