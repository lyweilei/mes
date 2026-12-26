<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'

import documents from './login-documents.zh-CN.json'

const route = useRoute()
const documentText = computed(() =>
  route.params.document === 'service' ? documents.service : documents.personal,
)
</script>

<template>
  <main class="legal-page">
    <article>
      <h1>{{ documentText.title }}</h1>
      <p>{{ documentText.intro }}</p>
      <section v-for="([heading, ...paragraphs], index) in documentText.sections" :key="heading">
        <h2>{{ index + 1 }}. {{ heading }}</h2>
        <p v-for="paragraph in paragraphs" :key="paragraph">{{ paragraph }}</p>
      </section>
    </article>
  </main>
</template>

<style scoped>
@reference './theme.css';

:global(html:has(.legal-page)),
:global(body:has(.legal-page)) {
  @apply tw:min-w-0;
}
.legal-page {
  @apply tw:bg-white tw:min-h-screen tw:text-body tw:leading-[1.9] tw:text-[16px];
}
article {
  @apply tw:mx-auto tw:max-w-[760px] tw:px-[22px] tw:py-[40px];
}
h1 {
  @apply tw:text-[26px] tw:text-heading tw:mt-0;
}
h2 {
  @apply tw:text-[19px] tw:text-heading tw:mt-[28px] tw:mb-[8px];
}
p {
  @apply tw:mt-[8px] tw:mb-[12px];
}
</style>
