<script setup lang="ts">
import {onMounted,onUnmounted,ref} from 'vue'
defineProps<{title:string;busy?:boolean}>();const emit=defineEmits<{close:[]}>();const modal=ref<HTMLDialogElement>();let previous:HTMLElement|null=null
onMounted(()=>{previous=document.activeElement as HTMLElement;modal.value?.showModal()});onUnmounted(()=>{modal.value?.close();previous?.focus()})
</script>
<template><dialog ref="modal" class="aw-modal" aria-labelledby="aw-modal-title" @cancel.prevent="!busy&&emit('close')"><section class="admin-workspace"><header class="aw-card-heading"><h3 id="aw-modal-title">{{title}}</h3><button class="aw-button compact" type="button" :disabled="busy" aria-label="Đóng hộp thoại" @click="emit('close')">✕</button></header><slot /></section></dialog></template>
