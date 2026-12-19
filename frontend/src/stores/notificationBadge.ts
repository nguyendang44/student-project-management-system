import { computed, ref, watch } from 'vue'
import { defineStore } from 'pinia'
import { useAuthStore } from './auth'
type Ticket = { actor: string; generation: number; serial: number }
export const useNotificationBadgeStore = defineStore('notification-badge', () => {
  const auth = useAuthStore(), unread = ref<number | null>(null), mutating = ref(false)
  let generation = 0, serial = 0, applied = 0
  const actor = computed(() => auth.currentUser?.userId ?? '')
  watch(actor, () => { generation++; applied = 0; unread.value = null; mutating.value = false }, { flush: 'sync' })
  function ticket(): Ticket | null { return !actor.value || mutating.value ? null : { actor: actor.value, generation, serial: ++serial } }
  function publish(t: Ticket | null, count: number) {
    if (!t || t.actor !== actor.value || t.generation !== generation || t.serial < applied || !Number.isInteger(count) || count < 0) return
    applied = t.serial; unread.value = count
  }
  function beginMutation(): Ticket | null {
    if (!actor.value || mutating.value) return null
    generation++; mutating.value = true
    return { actor: actor.value, generation, serial: ++serial }
  }
  function finishMutation(t: Ticket, count?: number) {
    if (t.actor !== actor.value || t.generation !== generation) return false
    generation++; mutating.value = false
    if (count != null) publish(ticket(), count)
    return true
  }
  return { unread, mutating, ticket, publish, beginMutation, finishMutation }
})
