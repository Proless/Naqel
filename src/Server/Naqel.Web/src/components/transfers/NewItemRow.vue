<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { bytes } from '../../lib/format'
import { placeText, typeLooks } from '../../lib/transfers'
import { iconFor, nameOf, type NewItem } from '../../lib/new-transfers'
import { useNewTransfer } from '../../stores/new-transfer'

// Something in New to transfer, a file or a link: what it is, whether that makes a download, an upload, a copy or a move, where it's
// from, how big it is where that's known, and why it couldn't be added; more of a link is in its slots, on the line with what
// it is (about) and below it
const props = defineProps<{ item: NewItem; title?: string; image?: string | null; facts?: string; busy?: boolean }>()
const draft = useNewTransfer()
const { t } = useI18n()
const name = computed(() => props.title || nameOf(props.item))
const type = computed(() => typeLooks[draft.typeFor(props.item)])
// Of a folder where it's in too, not itself
const from = computed(() => placeText(props.item.file ? props.item.reference.replace(/\/$/, '') : props.item.reference))
const size = computed(() => draft.sizeOf(props.item))
// Not twice, where its resolver said the same as it looked at it
const problem = computed(() => (props.item.problem?.error === draft.stateOf(props.item.reference)?.error ? undefined : props.item.problem?.error))
</script>

<template>
  <li class="item" :data-reference="item.reference" :aria-busy="busy">
    <img v-if="image" :src="image" alt="" class="item__image" />
    <span v-else class="item__tile" aria-hidden="true"><UIcon :name="iconFor(item)" /></span>
    <div class="item__what">
      <p class="item__name" :title="item.file && item.device ? name : item.reference"><bdi>{{ name }}</bdi></p>
      <div class="item__about">
        <span class="item__type"><UIcon :name="type.icon" aria-hidden="true" />{{ type.label }}</span>
        <span v-if="from" class="item__from"><bdi>{{ from }}</bdi></span>
        <slot name="about" />
        <span v-if="facts">{{ facts }}</span>
      </div>
    </div>
    <span v-if="size !== null" class="item__size">{{ bytes(size) }}</span>
    <AppButton kind="quiet" square icon="i-lucide-x" class="item__remove" :aria-label="t('transfers.adding.remove', { name })" @click="draft.remove(item.reference)" />
    <div v-if="$slots.default || problem" class="item__more">
      <p v-if="problem" class="item__problem" role="alert">{{ problem }}</p>
      <slot />
    </div>
  </li>
</template>

<style scoped>
.item {
  display: grid;
  grid-template: 'tile what size remove' auto '. more more more' auto / auto minmax(0, 1fr) auto auto;
  align-items: center;
  gap: 0 var(--space-3);
  padding-block: var(--space-3);
}
.item + .item {
  border-top: var(--line-thin) solid var(--color-divider);
}
.item__tile {
  display: inline-flex;
  grid-area: tile;
  align-items: center;
  justify-content: center;
  width: var(--control-md);
  height: var(--control-md);
  border-radius: var(--radius-sm);
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
  font-size: var(--icon-lg);
}
.item__image {
  grid-area: tile;
  width: var(--row-thumbnail-width);
  aspect-ratio: 16 / 9;
  object-fit: cover;
  border-radius: var(--radius-sm);
}
.item__what {
  grid-area: what;
  min-width: 0;
}
.item__name {
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
  overflow-wrap: anywhere;
}
/* What's said about it, with a line before each, which is cut off where it starts a line of text */
.item__about {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-0-5) var(--space-4);
  overflow: clip;
  overflow-clip-margin: var(--space-1);
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.item__about > :deep(*) {
  position: relative;
  min-width: 0;
}
.item__about > :deep(* + *)::before {
  position: absolute;
  inset-block: var(--space-1);
  inset-inline-start: calc(-1 * var(--space-2));
  border-inline-start: var(--line-thin) solid var(--color-border-strong);
  content: '';
}
.item__type {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1-5);
  font-weight: var(--weight-semibold);
}
.item__from {
  overflow-wrap: anywhere;
}
.item__size {
  grid-area: size;
  font-weight: var(--weight-medium);
  white-space: nowrap;
}
.item__remove {
  grid-area: remove;
}
.item__more {
  display: flex;
  grid-area: more;
  flex-direction: column;
  gap: var(--space-3);
  min-width: 0;
  margin-top: var(--space-2);
}
.item__more:empty {
  display: none;
}
.item__problem {
  color: var(--color-danger);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
@container sheet (max-width: 639px) {
  .item {
    grid-template-areas: 'tile what size remove' 'more more more more';
    gap: 0 var(--space-2);
  }
  .item__image {
    width: calc(var(--row-thumbnail-width) * 0.7);
  }
}
</style>
