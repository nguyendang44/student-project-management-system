<script setup lang="ts">
import { useAuthStore } from '../stores/auth'
import StaffTopicsHubView from './StaffTopicsHubView.vue'
import StudentTopicsHubView from './StudentTopicsHubView.vue'
const auth = useAuthStore()
</script>
<template>
  <StaffTopicsHubView v-if="auth.role === 'Lecturer' || auth.role === 'Admin'" />
  <StudentTopicsHubView v-else-if="auth.role === 'Student'" :key="auth.currentUser?.userId" />
</template>
