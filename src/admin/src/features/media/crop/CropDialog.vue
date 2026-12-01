<script setup lang="ts">
// 070 US1–US3 (FR-001 to FR-017): crop and resize an image into a new file. The member picks a
// preset, a custom size or a free crop, places the frame, previews the result and saves; the
// original never changes. The dialog draws a preview-sized variant (IP-10) and sends only numbers:
// the server crops the full original (IP-01). One attempt id per save makes retries safe (IP-07).
// Focus moves in, stays in, and Escape cancels; the caller returns focus to its trigger.
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import {
  ApiError,
  mediaApi,
  type CropArea,
  type CropRequest,
  type CropResult,
  type Derivation,
  type ImagePreset,
  type ImagePresetList,
  type MediaFile,
  type OutputFormat,
  type Size,
} from '../../../api/media'
import CropFrame from './CropFrame.vue'
import { fitCentred, resolve, scaleArea, validateTarget } from './cropGeometry'
import { suggestedName, withExtension } from './suggestedName'

const props = defineProps<{
  siteId: string
  /** The image to crop: the original, never changed. */
  file: MediaFile
  /** Crop again from original (FR-013a): the recipe of an earlier crop of this file. */
  again?: Derivation | null
}>()
const emit = defineEmits<{ saved: [result: CropResult]; open: [result: CropResult]; cancel: [] }>()

const { t, te } = useI18n()
const dialog = ref<HTMLElement | null>(null)
const titleId = `crop-title-${props.file.id}`

type Mode = 'preset' | 'custom' | 'free'

const list = ref<ImagePresetList | null>(null)
const loadError = ref('')
const mode = ref<Mode>('preset')
const presetValue = ref('')
const customWidth = ref(Math.min(props.file.width ?? 1200, 8000))
const customHeight = ref(Math.min(props.file.height ?? 630, 8000))
const area = ref<CropArea>({ x: 0, y: 0, width: props.file.width ?? 1, height: props.file.height ?? 1 })
const enlarge = ref(false)
const format = ref<OutputFormat>('original')
const formatTouched = ref(false)
const fileName = ref('')
const nameTouched = ref(false)
const altText = ref(props.file.altText ?? '')
const attemptId = ref(newAttempt())
const saving = ref(false)
const result = ref<CropResult | null>(null)
const error = ref('')
const canRetry = ref(false)
const notices = ref<string[]>([])
let pendingArea: CropArea | null = null

// Story 3 scenario 4: a member who manages presets can keep a custom size as a site preset.
const naming = ref(false)
const presetName = ref('')
const presetMessage = ref('')
const savingPreset = ref(false)

const imageSize = computed<Size>(() => ({ width: props.file.width ?? 1, height: props.file.height ?? 1 }))

/** The largest admin variant no wider than 1,920 pixels, else the original (IP-10). */
const imageSrc = computed(() => {
  const fitting = props.file.variants.filter((v) => v.width <= 1920)
  return fitting.at(-1)?.path ?? mediaApi.previewUrl(props.siteId, props.file.id)
})

const shownPresets = computed(() => (list.value?.presets ?? []).filter((p) => !p.hidden))

function presetId(preset: ImagePreset): string {
  return preset.kind === 'builtin' ? preset.key : (preset.id ?? '')
}

function presetLabel(preset: ImagePreset): string {
  return preset.kind === 'builtin' ? t(`media.presets.builtin.${preset.key}`) : preset.name
}

const selectedPreset = computed(() => shownPresets.value.find((p) => presetId(p) === presetValue.value) ?? null)

const customProblem = computed(() => validateTarget({ width: customWidth.value, height: customHeight.value }))

/** The size asked for; null for a free crop; undefined while there is no valid choice. */
const target = computed<Size | null | undefined>(() => {
  if (mode.value === 'free') return null
  if (mode.value === 'custom') return customProblem.value ? undefined : { width: customWidth.value, height: customHeight.value }
  return selectedPreset.value ? { width: selectedPreset.value.width, height: selectedPreset.value.height } : undefined
})

const ratio = computed<Size | null>(() => target.value ?? null)
const ratioKey = computed(() => (ratio.value ? `${ratio.value.width}x${ratio.value.height}` : 'free'))

const decision = computed(() => (target.value === undefined ? null : resolve(imageSize.value, area.value, target.value, enlarge.value)))

const resultSize = computed<Size | null>(() =>
  decision.value?.valid ? { width: decision.value.width, height: decision.value.height } : null)

const reduced = computed(() => (decision.value?.valid ? decision.value.reducedFrom : null))
const tooSmall = computed(() => !!reduced.value || (decision.value?.valid && decision.value.enlarged))

const transparencyRisk = computed(() =>
  format.value === 'jpeg' && ['image/png', 'image/webp', 'image/avif'].includes(props.file.contentType))

const label = computed(() => (mode.value === 'preset' && selectedPreset.value ? presetLabel(selectedPreset.value) : null))

const canSave = computed(() => !saving.value && !result.value && !!resultSize.value && fileName.value.trim().length > 0)

/** The preview box shows exactly the area, at the result's shape (CSS only, IP-10). */
const preview = computed(() => {
  const a = area.value
  return {
    box: { aspectRatio: `${a.width} / ${a.height}` },
    image: {
      width: `${(imageSize.value.width / a.width) * 100}%`,
      left: `${(-a.x / a.width) * 100}%`,
      top: `${(-a.y / a.height) * 100}%`,
    },
  }
})

function newAttempt(): string {
  return crypto.randomUUID()
}

// A new shape starts from the largest centred frame, unless Crop again set one.
watch(ratioKey, () => {
  if (pendingArea) {
    area.value = pendingArea
    pendingArea = null
  } else {
    area.value = fitCentred(imageSize.value, ratio.value)
  }
}, { flush: 'sync' })

// A preset's default format, until the member chooses one (FR-006a).
watch(selectedPreset, (preset) => {
  if (preset && !formatTouched.value) format.value = preset.format
}, { flush: 'sync' })

watch(mode, (next) => {
  if (next !== 'preset' && !formatTouched.value) format.value = 'original'
}, { flush: 'sync' })

// The suggested name follows the choices until the member edits it; its extension always follows the format.
watch([label, resultSize, format], () => {
  if (!nameTouched.value) {
    if (resultSize.value) {
      fileName.value = suggestedName(props.file.fileName, props.file.contentType, label.value, resultSize.value.width, resultSize.value.height, format.value)
    }
  } else {
    fileName.value = withExtension(fileName.value, format.value, props.file.fileName, props.file.contentType)
  }
}, { immediate: true })

// Any change makes a new attempt: only an unchanged retry may answer with an earlier file (IP-07).
watch([mode, presetValue, customWidth, customHeight, area, enlarge, format, fileName, altText], () => {
  if (!saving.value) attemptId.value = newAttempt()
}, { deep: true })

onMounted(async () => {
  await nextTick()
  dialog.value?.querySelector<HTMLElement>('input:not([disabled]), select, button')?.focus()

  try {
    list.value = await mediaApi.getPresets(props.siteId)
  } catch {
    loadError.value = t('media.presets.error')
  }

  if (props.again) {
    applyAgain(props.again)
  } else if (shownPresets.value.length > 0) {
    presetValue.value = presetId(shownPresets.value[0]!)
  } else {
    mode.value = 'custom'
  }

  // Before anything is chosen there is no shape: start from the right frame now.
  if (!props.again && mode.value === 'custom') area.value = fitCentred(imageSize.value, ratio.value)
})

/** Crop again from original (FR-013a): the recorded settings, over the original as it is now. */
function applyAgain(recipe: Derivation): void {
  format.value = recipe.format
  formatTouched.value = true
  enlarge.value = recipe.enlarged

  // The recorded frame, moved onto the original as it is now. It is set aside first: choosing
  // the mode or preset below changes the shape, which would otherwise fit a fresh frame.
  const shape = recipe.target
  const from = { width: recipe.sourceWidth, height: recipe.sourceHeight }
  if (from.width !== imageSize.value.width || from.height !== imageSize.value.height) {
    notices.value.push(t('media.crop.frameAdjusted'))
  }
  pendingArea = scaleArea(recipe.area, from, imageSize.value, shape)
  const placed = pendingArea

  if (shape === null) {
    mode.value = 'free'
  } else {
    const same = shownPresets.value.find((p) =>
      recipe.preset
      && ((p.kind === 'builtin' && p.key === recipe.preset.key) || (p.kind === 'custom' && p.id === recipe.preset.id))
      && p.width === shape.width && p.height === shape.height)
    if (same) {
      mode.value = 'preset'
      presetValue.value = presetId(same)
    } else {
      mode.value = 'custom'
      customWidth.value = shape.width
      customHeight.value = shape.height
      if (recipe.preset) notices.value.push(t('media.crop.presetGone'))
    }
  }

  // The shape did not change (it was already this one): place the frame directly.
  if (pendingArea) {
    pendingArea = null
    area.value = placed
  }
}

async function saveAsPreset(): Promise<void> {
  const current = list.value
  const name = presetName.value.trim()
  if (!current || !name || customProblem.value) return

  savingPreset.value = true
  presetMessage.value = ''
  try {
    const added: ImagePreset = { kind: 'custom', id: null, name, width: customWidth.value, height: customHeight.value, format: format.value }
    const saved = await mediaApi.savePresets(props.siteId, current.revision, [...current.presets, added])
    list.value = saved
    naming.value = false
    presetName.value = ''
    presetMessage.value = t('media.crop.presetSaved', { name })
    const created = saved.presets.find((p) => p.kind === 'custom' && p.name === name)
    if (created) {
      mode.value = 'preset'
      presetValue.value = presetId(created)
    }
  } catch (caught) {
    if (caught instanceof ApiError && caught.errorCode === 'media.conflict') {
      list.value = await mediaApi.getPresets(props.siteId).catch(() => list.value)
      presetMessage.value = t('media.crop.presetConflict')
    } else {
      const code = caught instanceof ApiError ? caught.errorCode : undefined
      const key = code?.startsWith('media.') ? `media.errors.${code.slice('media.'.length)}` : undefined
      presetMessage.value = key && te(key) ? t(key) : t('media.presets.error')
    }
  } finally {
    savingPreset.value = false
  }
}

function chooseFormat(next: OutputFormat): void {
  format.value = next
  formatTouched.value = true
}

function onName(next: string): void {
  fileName.value = next
  nameTouched.value = true
}

function requestBody(): CropRequest {
  return {
    attemptId: attemptId.value,
    expectedContentVersion: props.file.contentVersion,
    area: { ...area.value },
    target: mode.value === 'free'
      ? { free: true }
      : mode.value === 'custom'
        ? { width: customWidth.value, height: customHeight.value }
        : { preset: presetValue.value },
    enlarge: enlarge.value,
    format: format.value,
    fileName: fileName.value.trim(),
    altText: altText.value,
  }
}

async function save(): Promise<void> {
  if (!canSave.value) return
  saving.value = true
  error.value = ''
  canRetry.value = false

  try {
    const saved = await mediaApi.crop(props.siteId, props.file.id, requestBody())
    result.value = saved
    emit('saved', saved)
  } catch (caught) {
    error.value = reasonFor(caught)
    if (caught instanceof ApiError && caught.errorCode === 'media.preset_not_found') {
      list.value = await mediaApi.getPresets(props.siteId).catch(() => list.value)
    }
  } finally {
    saving.value = false
  }
}

function reasonFor(caught: unknown): string {
  const code = caught instanceof ApiError ? caught.errorCode : undefined
  switch (code) {
    case 'media.conflict':
      return t('media.crop.changed')
    case 'media.not_found':
      return t('media.crop.notFound')
    case 'media.busy':
      canRetry.value = true
      return t('media.crop.busy')
    case 'media.storage_unavailable':
      canRetry.value = true
      break
  }
  const key = code?.startsWith('media.') ? `media.errors.${code.slice('media.'.length)}` : undefined
  return key && te(key) ? t(key) : t('media.errors.crop_failed')
}

const savedMessage = computed(() => {
  const r = result.value
  if (!r) return ''
  const name = r.fileName
  const lines = [r.reducedFrom
    ? t('media.crop.savedReduced', { name, width: r.width ?? 0, height: r.height ?? 0 })
    : t('media.crop.saved', { name })]
  if (r.placedAtTopLevel) lines.push(t('media.crop.placedAtTopLevel', { name }))
  return lines.join(' ')
})

function onKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && !saving.value) {
    event.preventDefault()
    event.stopPropagation()
    emit('cancel')
    return
  }

  if (event.key !== 'Tab' || !dialog.value) return
  const order = Array.from(dialog.value.querySelectorAll<HTMLElement>(
    'button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex="0"]',
  ))
  if (order.length === 0) return

  const index = order.indexOf(document.activeElement as HTMLElement)
  const next = event.shiftKey ? order[(index - 1 + order.length) % order.length] : order[(index + 1) % order.length]
  event.preventDefault()
  event.stopPropagation()
  next?.focus()
}
</script>

<template>
  <Teleport to="body">
    <div
      class="dialog-backdrop"
      @click.self="!saving && emit('cancel')"
    >
      <div
        ref="dialog"
        class="card dialog dialog--wide crop-dialog"
        role="dialog"
        aria-modal="true"
        :aria-labelledby="titleId"
        data-qb-dialog
        @keydown="onKeydown"
      >
        <h2 :id="titleId">
          {{ t('media.crop.title', { name: file.fileName }) }}
        </h2>
        <p class="help">
          {{ t('media.crop.intro') }}
        </p>

        <p
          v-for="notice in notices"
          :key="notice"
          class="notice"
        >
          {{ notice }}
        </p>
        <p
          v-if="loadError"
          class="error"
          role="alert"
        >
          {{ loadError }}
        </p>

        <template v-if="!result">
          <div class="crop-dialog__layout">
            <div class="crop-dialog__choices">
              <fieldset>
                <legend>{{ t('media.crop.mode.legend') }}</legend>
                <label
                  v-for="m in (['preset', 'custom', 'free'] as const)"
                  :key="m"
                  class="crop-dialog__mode"
                >
                  <input
                    v-model="mode"
                    type="radio"
                    name="crop-mode"
                    :value="m"
                    :disabled="m === 'preset' && shownPresets.length === 0"
                  >
                  {{ t(`media.crop.mode.${m}`) }}
                </label>
              </fieldset>

              <div
                v-if="mode === 'preset'"
                class="field"
              >
                <label :for="`${titleId}-preset`">{{ t('media.crop.presets') }}</label>
                <select
                  :id="`${titleId}-preset`"
                  v-model="presetValue"
                >
                  <option
                    v-for="preset in shownPresets"
                    :key="presetId(preset)"
                    :value="presetId(preset)"
                  >
                    {{ t('media.crop.presetOption', { name: presetLabel(preset), width: preset.width, height: preset.height }) }}
                  </option>
                </select>
              </div>

              <div
                v-if="mode === 'custom'"
                class="crop-dialog__custom"
              >
                <div class="field">
                  <label :for="`${titleId}-w`">{{ t('media.crop.custom.width') }}</label>
                  <input
                    :id="`${titleId}-w`"
                    v-model.number="customWidth"
                    type="number"
                    inputmode="numeric"
                    min="16"
                    max="8000"
                    step="1"
                    :aria-invalid="customProblem !== null"
                    :aria-describedby="`${titleId}-custom-help`"
                  >
                </div>
                <div class="field">
                  <label :for="`${titleId}-h`">{{ t('media.crop.custom.height') }}</label>
                  <input
                    :id="`${titleId}-h`"
                    v-model.number="customHeight"
                    type="number"
                    inputmode="numeric"
                    min="16"
                    max="8000"
                    step="1"
                    :aria-invalid="customProblem !== null"
                    :aria-describedby="`${titleId}-custom-help`"
                  >
                </div>
                <p
                  :id="`${titleId}-custom-help`"
                  :class="customProblem ? 'error' : 'help'"
                >
                  {{ customProblem === 'whole' ? t('media.crop.custom.whole') : t('media.crop.custom.range') }}
                </p>
                <template v-if="list?.canManage && customProblem === null">
                  <button
                    v-if="!naming"
                    type="button"
                    @click="naming = true"
                  >
                    {{ t('media.crop.saveAsPreset') }}
                  </button>
                  <div
                    v-else
                    class="field"
                  >
                    <label :for="`${titleId}-preset-name`">{{ t('media.crop.saveAsPresetName') }}</label>
                    <input
                      :id="`${titleId}-preset-name`"
                      v-model="presetName"
                      type="text"
                      maxlength="60"
                    >
                    <button
                      type="button"
                      :disabled="savingPreset || presetName.trim().length === 0"
                      @click="saveAsPreset"
                    >
                      {{ t('media.crop.saveAsPresetSave') }}
                    </button>
                  </div>
                </template>
              </div>

              <p
                v-if="presetMessage"
                role="status"
              >
                {{ presetMessage }}
              </p>

              <p
                v-if="resultSize"
                class="crop-dialog__result"
              >
                {{ t('media.crop.result', { width: resultSize.width, height: resultSize.height }) }}
              </p>

              <template v-if="target && tooSmall">
                <p
                  v-if="reduced"
                  class="notice"
                >
                  {{ t('media.crop.smallArea', {
                    width: area.width, height: area.height,
                    resultWidth: resultSize?.width ?? 0, resultHeight: resultSize?.height ?? 0,
                    targetWidth: target.width, targetHeight: target.height,
                  }) }}
                </p>
                <label class="crop-dialog__check">
                  <input
                    v-model="enlarge"
                    type="checkbox"
                  >
                  {{ t('media.crop.enlarge') }}
                </label>
                <p
                  v-if="enlarge"
                  class="notice"
                >
                  {{ t('media.crop.enlargeWarning') }}
                </p>
              </template>

              <div class="field">
                <label :for="`${titleId}-format`">{{ t('media.crop.format') }}</label>
                <select
                  :id="`${titleId}-format`"
                  :value="format"
                  @change="chooseFormat(($event.target as HTMLSelectElement).value as OutputFormat)"
                >
                  <option
                    v-for="f in (['original', 'jpeg', 'png', 'webp'] as const)"
                    :key="f"
                    :value="f"
                  >
                    {{ t(`media.crop.formats.${f}`) }}
                  </option>
                </select>
              </div>
              <p
                v-if="transparencyRisk"
                class="notice"
              >
                {{ t('media.crop.transparencyWarning') }}
              </p>

              <div class="field">
                <label :for="`${titleId}-name`">{{ t('media.crop.name') }}</label>
                <input
                  :id="`${titleId}-name`"
                  :value="fileName"
                  type="text"
                  maxlength="255"
                  @input="onName(($event.target as HTMLInputElement).value)"
                >
              </div>
              <div class="field">
                <label :for="`${titleId}-alt`">{{ t('media.crop.altText') }}</label>
                <textarea
                  :id="`${titleId}-alt`"
                  v-model="altText"
                  rows="2"
                  maxlength="300"
                  :aria-describedby="`${titleId}-alt-help`"
                />
                <p
                  :id="`${titleId}-alt-help`"
                  class="help"
                >
                  {{ t('media.crop.altTextHelp') }}
                </p>
              </div>
            </div>

            <div class="crop-dialog__image">
              <CropFrame
                v-model:area="area"
                :src="imageSrc"
                :alt="file.altText ?? ''"
                :image-size="imageSize"
                :ratio="ratio"
              />
              <figure
                v-if="resultSize"
                class="crop-dialog__preview"
              >
                <figcaption>{{ t('media.crop.preview') }}</figcaption>
                <div
                  class="crop-dialog__preview-box"
                  :style="preview.box"
                >
                  <img
                    :src="imageSrc"
                    alt=""
                    :style="preview.image"
                  >
                </div>
              </figure>
            </div>
          </div>
        </template>

        <p
          v-else
          role="status"
        >
          {{ savedMessage }}
        </p>

        <p
          v-if="error"
          class="error"
          role="alert"
        >
          {{ error }}
        </p>
        <p
          v-if="saving"
          role="status"
        >
          {{ t('media.crop.saving') }}
        </p>

        <div class="actions">
          <template v-if="result">
            <button
              type="button"
              class="primary"
              @click="emit('open', result)"
            >
              {{ t('media.crop.open', { name: result.fileName }) }}
            </button>
            <button
              type="button"
              @click="emit('cancel')"
            >
              {{ t('media.details.closeButton') }}
            </button>
          </template>
          <template v-else>
            <button
              type="button"
              class="primary"
              :disabled="!canSave"
              @click="save"
            >
              {{ canRetry ? t('media.crop.retry') : t('media.crop.save') }}
            </button>
            <button
              type="button"
              :disabled="saving"
              @click="emit('cancel')"
            >
              {{ t('media.crop.cancel') }}
            </button>
          </template>
        </div>
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.crop-dialog__layout {
  display: grid;
  grid-template-columns: minmax(16rem, 22rem) 1fr;
  gap: 1.5rem;
}

@media (max-width: 48rem) {
  .crop-dialog__layout {
    grid-template-columns: 1fr;
  }
}

.crop-dialog__mode,
.crop-dialog__check {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}

.crop-dialog__custom {
  display: flex;
  flex-wrap: wrap;
  gap: 0 1rem;
}

.crop-dialog__custom input {
  width: 7rem;
}

.crop-dialog__result {
  font-weight: 600;
}

.crop-dialog__preview {
  margin: 1rem 0 0;
  max-width: 24rem;
}

.crop-dialog__preview-box {
  position: relative;
  overflow: hidden;
  width: 100%;
  border: 1px solid var(--border, #ccc);
}

.crop-dialog__preview-box img {
  position: absolute;
  max-width: none;
  height: auto;
}
</style>
