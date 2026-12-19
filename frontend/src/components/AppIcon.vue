<script setup lang="ts">
import { computed } from 'vue'
const props = withDefaults(defineProps<{ name: string; size?: number }>(), { size: 20 })
const icons: Record<string, string[]> = {
  dashboard: ['M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z'],
  notifications: ['M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4'],
  guidance: ['M6 3h13v18H6zM3 7h5M3 12h5M3 17h5M11 8h4M11 12h4M11 16h2'],
  projectshub: ['M3 7h7l2 2h9v11H3zM3 7V4h7l2 3M7 16v-2m5 2v-4m5 4v-6'],
  submissions: ['M14 2H5v20h14V7zM14 2v6h5M12 18v-7m-3 3 3-3 3 3'],
  evaluations: ['M9 5H5v17h14V5h-4M9 3h6v5H9zM8 15l3 3 5-6'],
  ai: ['M8 4H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h3M16 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 8l-4 4 4 4M14 8l4 4-4 4'],
  gitprogress: ['M6 3v12m0 4v2M18 3v2m0 4v12M6 5h7a5 5 0 0 1 5 5M6 14a5 5 0 0 0 5 5h7', 'M6 15a2 2 0 1 0 0 4 2 2 0 0 0 0-4M18 5a2 2 0 1 0 0 4 2 2 0 0 0 0-4'],
  topicshub: ['M4 3h6a3 3 0 0 1 3 3v15a4 4 0 0 0-3-2H4zM13 6a3 3 0 0 1 3-3h5v16h-5a4 4 0 0 0-3 2'],
  lecturershub: ['M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8M17 4a4 4 0 0 1 0 7M22 21v-2a4 4 0 0 0-3-3.8'],
  lecturerconfirmation: ['M12 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8M3 21v-2a4 4 0 0 1 4-4h5M15 18l2 2 5-6'],
  statistics: ['M4 3v18h17M8 17v-5M13 17V7M18 17V4'],
  reports: ['M14 2H5v20h14V7zM14 2v6h5M8 12h7M8 16h7'],
  users: ['M15 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2M8 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8M19 8v6m-3-3h6'],
  periods: ['M4 5h16v16H4zM8 3v4M16 3v4M4 10h16M8 14h2M14 14h2M8 18h2'],
  automation: ['M12 8v4l3 2M21 12a9 9 0 1 1-3-6.7M21 3v5h-5'],
  audit: ['M5 3h14v18H5zM8 7h8M8 11h8M8 15h5M8 18h2'],
  errors: ['m12 3 10 18H2L12 3ZM12 9v5M12 17h.01'],
  settings: ['M9 3h6l1 3 3 1 2 5-2 5-3 1-1 3H9l-1-3-3-1-2-5 2-5 3-1 1-3ZM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6'],
  proposals: ['M8 17h8M9 21h6M8 14a6 6 0 1 1 8 0v3H8z'],
  menu: ['M4 6h16M4 12h16M4 18h16'],
  close: ['m6 6 12 12M6 18 18 6'],
  collapse: ['M3 4h18v16H3zM9 4v16m7-12-4 4 4 4'],
  expand: ['M3 4h18v16H3zM9 4v16m4-12 4 4-4 4'],
  profile: ['M20 21v-2a6 6 0 0 0-6-6h-4a6 6 0 0 0-6 6v2M12 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8'],
  logout: ['M9 4H4v16h5M10 12h11m-4-4 4 4-4 4'],
  home: ['m3 10 9-7 9 7v11H3zM9 21v-8h6v8'],
  chevron: ['m9 5 7 7-7 7'],
}
const paths = computed(() => icons[props.name] ?? icons.reports)
</script>
<template>
  <svg :width="size" :height="size" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"><path v-for="(d, i) in paths" :key="i" :d="d" /></svg>
</template>
