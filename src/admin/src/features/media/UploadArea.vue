<script setup lang="ts">
import { nextTick, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ACCEPTED_BY_KIND, ACCEPTED_EXTENSIONS, ApiError, mediaApi, type CropResult, type MediaFile, type MediaKind } from '../../api/media'
import CropDialog from './crop/CropDialog.vue'

// 003 US1: upload by choosing files or dropping them, with progress and a result for each
// file (FR-010, FR-027). Every file is its own request, so one refusal never blocks the
// others (research M-10). The privacy notice sits above the controls, before anything is
// sent: files are public at once, embedded details included (clarifications Q1, Q3).
//
// 070 US2: a finished image that can be cropped offers Crop and resize on its row. In the editor's
// picker such an image is not chosen at once: its row offers Use and Crop and resize, and a crop
// saved there is what the picker chooses (FR-017). Anything else is chosen as soon as it is stored.

const props = defineProps<{
  siteId: string
  /** Uploads land in this folder (013 FR-010); null is the top level. */
  folderId?: string | null
  /** Limits the picker to one kind of file. */
  accept?: MediaKind
  /** In the editor's picker, an upload is chosen; in the library it is only listed. */
  mode?: 'library' | 'picker'
}>()
const emit = defineEmits<{
  /** A new file is in the library: uploaded, or cropped from an upload. */
  uploaded: [file: MediaFile]
  /** Picker only: the file to put in the block. */
  choose: [file: MediaFile]
  /** The member asked to open a file just cropped. */
  open: [file: MediaFile]
}>()

const { t, te } = useI18n()

/** At most this many uploads in flight; the rest wait their turn. */
const CONCURRENCY = 3

type Status = 'queued' | 'uploading' | 'done' | 'failed'

interface Item {
  key: number
  file: File
  status: Status
  percent: number
  reason: string
  /** The stored file, once done. */
  stored?: MediaFile
}

const items = ref<Item[]>([])
const dragging = ref(false)
const input = ref<HTMLInputElement | null>(null)
const cropping = ref<MediaFile | null>(null)
let cropTrigger: HTMLElement | null = null
let nextKey = 0
let active = 0

function choose(): void {
  input.value?.click()
}

function onChosen(event: Event): void {
  const target = event.target as HTMLInputElement
  enqueue(Array.from(target.files ?? []))
  // Allow choosing the same file again later.
  target.value = ''
}

function onDrop(event: DragEvent): void {
  dragging.value = false
  enqueue(Array.from(event.dataTransfer?.files ?? []))
}

function enqueue(files: File[]): void {
  for (const file of files) {
    items.value.push({ key: nextKey++, file, status: 'queued', percent: 0, reason: '' })
  }

  pump()
}

function pump(): void {
  while (active < CONCURRENCY) {
    const item = items.value.find((i) => i.status === 'queued')
    if (!item) {
      return
    }

    active++
    item.status = 'uploading'
    void send(item).finally(() => {
      active--
      pump()
    })
  }
}

async function send(item: Item): Promise<void> {
  try {
    const stored = await mediaApi.upload(
      props.siteId,
      item.file,
      (fraction) => {
        item.percent = Math.round(fraction * 100)
      },
      props.folderId ?? null,
    )
    item.status = 'done'
    item.stored = stored
    emit('uploaded', stored)
    if (props.mode === 'picker' && !stored.canCrop) {
      emit('choose', stored)
    }
  } catch (caught) {
    item.status = 'failed'
    item.reason = reasonFor(caught)
  }
}

function openCrop(file: MediaFile, event: Event): void {
  cropTrigger = event.currentTarget as HTMLElement
  cropping.value = file
}

async function closeCrop(): Promise<void> {
  cropping.value = null
  await nextTick()
  cropTrigger?.focus()
}

function onCropped(result: CropResult): void {
  emit('uploaded', result)
  if (props.mode === 'picker') {
    cropping.value = null
    emit('choose', result)
  }
}

function onOpen(result: CropResult): void {
  cropping.value = null
  emit('open', result)
}

function reasonFor(caught: unknown): string {
  // Error codes are "media.<reason>"; the lookup keys them by <reason>. An unexpected code
  // falls back to a generic message rather than showing a raw key.
  const code = caught instanceof ApiError ? caught.errorCode : undefined
  const key = code?.startsWith('media.') ? `media.errors.${code.slice('media.'.length)}` : undefined
  return key && te(key) ? t(key) : t('media.errors.unknown')
}

function describe(item: Item): string {
  const name = item.file.name
  switch (item.status) {
    case 'queued':
      return t('media.upload.queued', { name })
    case 'uploading':
      return t('media.upload.uploading', { name, percent: item.percent })
    case 'done':
      return t('media.upload.done', { name })
    default:
      return t('media.upload.failed', { name, reason: item.reason })
  }
}
</script>

<template>
  <section
    class="card upload-area"
    aria-labelledby="media-upload-heading"
  >
    <h2 id="media-upload-heading">
      {{ t('media.upload.heading') }}
    </h2>

    <p
      id="media-upload-notice"
      class="notice"
    >
      {{ t('media.upload.notice') }}
    </p>

    <div
      class="drop-zone"
      :class="{ dragging }"
      @dragover.prevent="dragging = true"
      @dragleave="dragging = false"
      @drop.prevent="onDrop"
    >
      <button
        type="button"
        class="primary"
        aria-describedby="media-upload-notice media-upload-types"
        @click="choose"
      >
        {{ t('media.upload.choose') }}
      </button>
      <span class="help">{{ t('media.upload.drop') }}</span>
      <input
        ref="input"
        class="visually-hidden"
        type="file"
        multiple
        tabindex="-1"
        aria-hidden="true"
        :accept="props.accept ? ACCEPTED_BY_KIND[props.accept] : ACCEPTED_EXTENSIONS"
        @change="onChosen"
      >
    </div>
    <p
      id="media-upload-types"
      class="help"
    >
      {{ t('media.upload.types') }}
    </p>

    <!-- Each result is announced as it changes (FR-028). -->
    <ul
      class="upload-results"
      aria-live="polite"
      :aria-label="t('media.upload.resultsLabel')"
    >
      <li
        v-for="item in items"
        :key="item.key"
        :class="`upload-${item.status}`"
      >
        <span>{{ describe(item) }}</span>
        <span
          v-if="item.status === 'done' && item.stored && (item.stored.canCrop || false)"
          class="upload-actions"
        >
          <button
            v-if="mode === 'picker'"
            type="button"
            class="primary"
            @click="emit('choose', item.stored)"
          >
            {{ t('media.crop.use', { name: item.stored.fileName }) }}
          </button>
          <button
            type="button"
            :aria-label="t('media.crop.actionFor', { name: item.stored.fileName })"
            @click="openCrop(item.stored, $event)"
          >
            {{ t('media.crop.action') }}
          </button>
        </span>
        <progress
          v-if="item.status === 'uploading'"
          max="100"
          :value="item.percent"
          :aria-label="item.file.name"
        />
      </li>
    </ul>

    <CropDialog
      v-if="cropping"
      :key="cropping.id"
      :site-id="siteId"
      :file="cropping"
      @saved="onCropped"
      @open="onOpen"
      @cancel="closeCrop"
    />
  </section>
</template>
