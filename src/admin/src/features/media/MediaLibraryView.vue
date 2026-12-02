<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { mediaApi, type CropResult, type Derivation, type MediaFile } from '../../api/media'
import { useSitesStore } from '../../app/sitesStore'
import MediaBrowser from './MediaBrowser.vue'
import MediaDetailsPanel from './MediaDetailsPanel.vue'
import ReplaceDialog from './ReplaceDialog.vue'
import UsageList from './UsageList.vue'
import CropDialog from './crop/CropDialog.vue'

// 003 and 013: one site's media library — folders, search, upload, browse, copy and delete
// (MediaBrowser), and a file's details with its alternative text (MediaDetailsPanel).

const { t } = useI18n()
const route = useRoute()
const sites = useSitesStore()

const siteId = computed(() => String(route.params.siteId))
const site = computed(() => sites.sites.find((s) => s.id === siteId.value))
const hostNames = computed(() => site.value?.hostNames ?? [])

const heading = ref<HTMLElement | null>(null)
const browser = ref<InstanceType<typeof MediaBrowser> | null>(null)
const details = ref<MediaFile | null>(null)
const detailsTrigger = ref<HTMLElement | null>(null)
const replacing = ref(false)
const replaceButton = ref<HTMLButtonElement | null>(null)

// 070: the crop dialog, over the file in the details panel or over the original a crop was made from.
const cropping = ref<{ file: MediaFile; again: Derivation | null } | null>(null)
const cropTrigger = ref<HTMLElement | null>(null)
const cropError = ref('')

onMounted(async () => {
  if (sites.sites.length === 0) {
    await sites.load()
  }

  // 013 MV-21: the storage check links straight to a file's details.
  const linked = typeof route.query.file === 'string' ? route.query.file : null
  if (linked) {
    try {
      details.value = await mediaApi.get(siteId.value, linked)
      detailsTrigger.value = heading.value
    } catch {
      // Gone since the check ran: the library itself is still the right place to land.
    }
  }
})

function openDetails(file: MediaFile, trigger: HTMLElement): void {
  details.value = file
  detailsTrigger.value = trigger
}

async function closeDetails(): Promise<void> {
  details.value = null
  await nextTick()
  detailsTrigger.value?.focus()
}

function onChanged(file: MediaFile): void {
  details.value = file
  browser.value?.update(file)
}

async function closeReplace(): Promise<void> {
  replacing.value = false
  await nextTick()
  replaceButton.value?.focus()
}

// 013 US6: the new version replaces the old in the panel and the list; the address changed.
async function onReplaced(file: MediaFile): Promise<void> {
  onChanged(file)
  await closeReplace()
}

async function reloadDetails(): Promise<void> {
  if (!details.value) return
  const fresh = await mediaApi.get(siteId.value, details.value.id)
  onChanged(fresh)
}

function openCrop(trigger: HTMLElement): void {
  if (!details.value) return
  cropError.value = ''
  cropTrigger.value = trigger
  cropping.value = { file: details.value, again: null }
}

/** FR-013a: the original as it is now, with the recorded settings. */
async function openCropAgain(trigger: HTMLElement): Promise<void> {
  const recipe = details.value?.derivation
  if (!recipe?.source) return
  cropError.value = ''
  cropTrigger.value = trigger
  try {
    const original = await mediaApi.get(siteId.value, recipe.source.id)
    cropping.value = { file: original, again: recipe }
  } catch {
    cropError.value = t('media.crop.notFound')
  }
}

async function closeCrop(): Promise<void> {
  cropping.value = null
  await nextTick()
  cropTrigger.value?.focus()
}

/** The new file joins the list at once (US2 scenario 2), wherever it was saved. */
function onCropped(result: CropResult): void {
  browser.value?.add(result)
}

async function openCropped(result: CropResult): Promise<void> {
  cropping.value = null
  details.value = result
  detailsTrigger.value = heading.value
  await nextTick()
}

async function onDeleted(file: MediaFile): Promise<void> {
  if (details.value?.id === file.id) {
    details.value = null
  }

  // The trigger row is gone, so focus returns to the page heading instead.
  await nextTick()
  heading.value?.focus()
}
</script>

<template>
  <section aria-labelledby="media-heading">
    <header class="page-header">
      <div>
        <h1
          id="media-heading"
          ref="heading"
          tabindex="-1"
        >
          {{ t('media.title', { site: site?.name ?? '' }) }}
        </h1>
        <p class="subtitle">
          {{ t('media.subtitle') }}
        </p>
      </div>
      <div class="page-links">
        <RouterLink :to="{ name: 'site-media-presets', params: { siteId } }">
          {{ t('media.presets.link') }}
        </RouterLink>
        <RouterLink :to="{ name: 'sites' }">
          {{ t('media.back') }}
        </RouterLink>
      </div>
    </header>

    <p
      v-if="site && hostNames.length === 0"
      class="card notice"
    >
      {{ t('media.noHost') }}
    </p>

    <div class="media-library">
      <MediaBrowser
        ref="browser"
        :site-id="siteId"
        :host-names="hostNames"
        mode="library"
        @details="openDetails"
        @deleted="onDeleted"
      />

      <MediaDetailsPanel
        v-if="details"
        :key="details.id"
        :site-id="siteId"
        :file="details"
        :can-edit="true"
        @close="closeDetails"
        @changed="onChanged"
        @reload="reloadDetails"
        @crop="openCrop"
        @crop-again="openCropAgain"
      >
        <template #usage="{ file }">
          <UsageList
            :site-id="siteId"
            :file="file"
          />
        </template>
        <template #replace="{ file }">
          <p
            v-if="file.canReplace || file.usage.inLiveUse"
            class="media-details__replace"
          >
            <button
              ref="replaceButton"
              type="button"
              @click="replacing = true"
            >
              {{ t('media.replace.button') }}
            </button>
          </p>
          <ReplaceDialog
            v-if="replacing"
            :site-id="siteId"
            :file="file"
            @replaced="onReplaced"
            @cancel="closeReplace"
          />
        </template>
      </MediaDetailsPanel>
    </div>

    <p
      v-if="cropError"
      class="error"
      role="alert"
    >
      {{ cropError }}
    </p>

    <CropDialog
      v-if="cropping"
      :key="cropping.file.id"
      :site-id="siteId"
      :file="cropping.file"
      :again="cropping.again"
      @saved="onCropped"
      @open="openCropped"
      @cancel="closeCrop"
    />
  </section>
</template>
