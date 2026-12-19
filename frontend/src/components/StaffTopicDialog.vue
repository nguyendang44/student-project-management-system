<script setup lang="ts">
import { nextTick, onMounted, onUnmounted, ref } from 'vue'
const props=withDefaults(defineProps<{title:string;busy?:boolean}>(),{busy:false})
const emit=defineEmits<{close:[]}>()
const dialog=ref<HTMLDialogElement|null>(null)
let restoreFocus:HTMLElement|null=null, previousOverflow=''
onMounted(async()=>{restoreFocus=document.activeElement instanceof HTMLElement?document.activeElement:null;previousOverflow=document.body.style.overflow;document.body.style.overflow='hidden';await nextTick();dialog.value?.showModal()})
onUnmounted(()=>{dialog.value?.close();document.body.style.overflow=previousOverflow;if(restoreFocus?.isConnected)restoreFocus.focus()})
function close(){if(!props.busy)emit('close')}
</script>
<template><dialog ref="dialog" class="staff-dialog" aria-labelledby="staff-dialog-title" @cancel.prevent="close"><header><h3 id="staff-dialog-title">{{title}}</h3><button type="button" class="staff-button" :disabled="busy" aria-label="Đóng hộp thoại" @click="close">Đóng</button></header><slot /></dialog></template>
