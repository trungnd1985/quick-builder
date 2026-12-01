<script setup lang="ts">
// 070 FR-004, FR-005, FR-028, research IP-11: the crop frame over the image. It moves and resizes
// by pointer and touch (Pointer Events), by keyboard in steps of 1 and 10 source pixels, and through
// exact number fields; a locked ratio keeps its shape. All geometry is in cropGeometry.ts, in the
// image's upright source pixels; this component only converts to and from the screen.
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { CropArea, Size } from '../../../api/media'
import {
  MIN_SIDE,
  clampMove,
  fitCentred,
  resizeFree,
  resizeFromHandle,
  resizeLocked,
  setWidthLocked,
  toDisplay,
  toSource,
  type Handle,
} from './cropGeometry'

const props = defineProps<{
  src: string
  alt: string
  /** The original's upright size: the space every area is in. */
  imageSize: Size
  /** The locked shape, or null for a free crop. */
  ratio: Size | null
  area: CropArea
}>()
const emit = defineEmits<{ 'update:area': [area: CropArea] }>()

const { t } = useI18n()
const uid = `crop-frame-${Math.random().toString(36).slice(2, 9)}`

const img = ref<HTMLImageElement | null>(null)
const displayed = ref<Size>({ ...props.imageSize })
let observer: ResizeObserver | null = null

/** The image as drawn. Before layout (or in tests) it is taken to be drawn at its own size. */
function measure(): void {
  const width = img.value?.clientWidth ?? 0
  const height = img.value?.clientHeight ?? 0
  displayed.value = width > 0 && height > 0 ? { width, height } : { ...props.imageSize }
}

onMounted(() => {
  measure()
  if (typeof ResizeObserver !== 'undefined' && img.value) {
    observer = new ResizeObserver(measure)
    observer.observe(img.value)
  }
})

onBeforeUnmount(() => {
  observer?.disconnect()
  if (announceTimer) clearTimeout(announceTimer)
})

const box = computed(() => toDisplay(props.area, displayed.value, props.imageSize))
const frameStyle = computed(() => ({
  left: `${(box.value.x / displayed.value.width) * 100}%`,
  top: `${(box.value.y / displayed.value.height) * 100}%`,
  width: `${(box.value.width / displayed.value.width) * 100}%`,
  height: `${(box.value.height / displayed.value.height) * 100}%`,
}))

const handles = computed<Handle[]>(() => (props.ratio ? ['nw', 'ne', 'sw', 'se'] : ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w']))

const maxWidth = computed(() => fitCentred(props.imageSize, props.ratio).width)
const minWidth = computed(() => Math.min(MIN_SIDE, props.imageSize.width))

function update(next: CropArea): void {
  if (next.x !== props.area.x || next.y !== props.area.y || next.width !== props.area.width || next.height !== props.area.height) {
    emit('update:area', next)
  }
}

/** Grows (positive) or shrinks the frame about its centre. */
function grow(delta: number): void {
  if (props.ratio) {
    update(resizeLocked(props.area, props.imageSize, props.ratio, delta))
  } else {
    const half = delta / 2
    update(resizeFree(props.area, props.imageSize, { left: -Math.floor(half), right: Math.ceil(half), top: -Math.floor(half), bottom: Math.ceil(half) }))
  }
}

function onKeydown(event: KeyboardEvent): void {
  const step = event.shiftKey ? 10 : 1
  const resizing = event.ctrlKey || event.metaKey

  switch (event.key) {
    case 'ArrowLeft':
    case 'ArrowRight':
    case 'ArrowUp':
    case 'ArrowDown': {
      const sign = event.key === 'ArrowRight' || event.key === 'ArrowDown' ? 1 : -1
      const horizontal = event.key === 'ArrowLeft' || event.key === 'ArrowRight'
      if (resizing) {
        if (props.ratio) {
          // Right and Up grow, Left and Down shrink.
          grow((event.key === 'ArrowRight' || event.key === 'ArrowUp' ? 1 : -1) * step)
        } else {
          update(resizeFree(props.area, props.imageSize, horizontal ? { right: sign * step } : { bottom: sign * step }))
        }
      } else {
        update(clampMove(props.area, props.imageSize, horizontal ? sign * step : 0, horizontal ? 0 : sign * step))
      }
      break
    }
    case '+':
    case '=':
      grow(step)
      break
    case '-':
    case '_':
      grow(-step)
      break
    case 'Home':
      update(clampMove(
        { ...props.area, x: Math.floor((props.imageSize.width - props.area.width) / 2), y: Math.floor((props.imageSize.height - props.area.height) / 2) },
        props.imageSize, 0, 0))
      break
    case 'End':
      update(fitCentred(props.imageSize, props.ratio))
      break
    default:
      return
  }

  event.preventDefault()
}

// --- Pointer and touch -------------------------------------------------------------------

interface Drag {
  pointerId: number
  handle: Handle | null
  startX: number
  startY: number
  start: CropArea
}

let drag: Drag | null = null

function onPointerDown(event: PointerEvent, handle: Handle | null): void {
  if (event.button !== 0) return
  event.preventDefault()
  event.stopPropagation()
  ;(event.currentTarget as HTMLElement | null)?.setPointerCapture?.(event.pointerId)
  drag = { pointerId: event.pointerId, handle, startX: event.clientX, startY: event.clientY, start: { ...props.area } }
}

function onPointerMove(event: PointerEvent): void {
  if (!drag || event.pointerId !== drag.pointerId) return
  const dx = toSource(event.clientX - drag.startX, displayed.value, props.imageSize)
  const dy = Math.round(((event.clientY - drag.startY) * props.imageSize.height) / displayed.value.height)
  update(drag.handle
    ? resizeFromHandle(drag.start, props.imageSize, props.ratio, drag.handle, dx, dy)
    : clampMove(drag.start, props.imageSize, dx, dy))
}

function onPointerUp(event: PointerEvent): void {
  if (!drag || event.pointerId !== drag.pointerId) return
  ;(event.currentTarget as HTMLElement | null)?.releasePointerCapture?.(event.pointerId)
  drag = null
}

// --- Exact fields and the size slider ----------------------------------------------------

function onField(field: keyof CropArea, raw: string): void {
  const value = Math.round(Number(raw))
  if (!Number.isFinite(value)) return

  if (field === 'x' || field === 'y') {
    update(clampMove(props.area, props.imageSize, field === 'x' ? value - props.area.x : 0, field === 'y' ? value - props.area.y : 0))
  } else if (props.ratio) {
    const width = field === 'width' ? value : Math.round((value * props.ratio.width) / props.ratio.height)
    update(setWidthLocked(props.area, props.imageSize, props.ratio, width))
  } else {
    update(resizeFree(props.area, props.imageSize, field === 'width'
      ? { right: value - props.area.width }
      : { bottom: value - props.area.height }))
  }
}

function onSize(raw: string): void {
  const width = Math.round(Number(raw))
  if (Number.isFinite(width)) grow(width - props.area.width)
}

// --- Announcements, once the frame settles (FR-028) --------------------------------------

const announcement = ref('')
let announceTimer: ReturnType<typeof setTimeout> | null = null

watch(
  () => ({ ...props.area }),
  (area) => {
    if (announceTimer) clearTimeout(announceTimer)
    announceTimer = setTimeout(() => {
      announcement.value = t('media.crop.frame.announce', { width: area.width, height: area.height, x: area.x, y: area.y })
    }, 500)
  },
)
</script>

<template>
  <div class="crop-frame">
    <div class="crop-frame__stage">
      <img
        ref="img"
        class="crop-frame__image"
        :src="src"
        :alt="alt"
        draggable="false"
        @load="measure"
      >
      <div
        class="crop-frame__shade"
        aria-hidden="true"
      >
        <div
          class="crop-frame__hole"
          :style="frameStyle"
        />
      </div>
      <div
        class="crop-frame__frame"
        role="group"
        tabindex="0"
        :aria-label="t('media.crop.frame.label')"
        :aria-describedby="`${uid}-help`"
        :style="frameStyle"
        @keydown="onKeydown"
        @pointerdown="onPointerDown($event, null)"
        @pointermove="onPointerMove"
        @pointerup="onPointerUp"
        @pointercancel="onPointerUp"
      >
        <span
          v-for="handle in handles"
          :key="handle"
          class="crop-frame__handle"
          :class="`crop-frame__handle--${handle}`"
          :data-handle="handle"
          aria-hidden="true"
          @pointerdown="onPointerDown($event, handle)"
          @pointermove="onPointerMove"
          @pointerup="onPointerUp"
          @pointercancel="onPointerUp"
        />
      </div>
    </div>

    <p
      :id="`${uid}-help`"
      class="help"
    >
      {{ t('media.crop.frame.help') }}
    </p>

    <div class="crop-frame__size field">
      <label :for="`${uid}-size`">{{ t('media.crop.zoom') }}</label>
      <input
        :id="`${uid}-size`"
        type="range"
        :min="minWidth"
        :max="maxWidth"
        step="1"
        :value="area.width"
        @input="onSize(($event.target as HTMLInputElement).value)"
      >
    </div>

    <fieldset class="crop-frame__fields">
      <legend>{{ t('media.crop.fields.legend') }}</legend>
      <label
        v-for="field in (['x', 'y', 'width', 'height'] as const)"
        :key="field"
      >
        {{ t(`media.crop.fields.${field}`) }}
        <input
          type="number"
          inputmode="numeric"
          min="0"
          step="1"
          :value="area[field]"
          @change="onField(field, ($event.target as HTMLInputElement).value)"
        >
      </label>
    </fieldset>

    <p
      class="visually-hidden"
      role="status"
    >
      {{ announcement }}
    </p>
  </div>
</template>

<style scoped>
.crop-frame__stage {
  position: relative;
  display: inline-block;
  max-width: 100%;
  line-height: 0;
  touch-action: none;
  user-select: none;
}

.crop-frame__image {
  display: block;
  max-width: 100%;
  max-height: 60vh;
}

.crop-frame__shade {
  position: absolute;
  inset: 0;
  overflow: hidden;
  pointer-events: none;
}

/* Darkens the image outside the frame. The shadow is clipped to the image by the shade: on the
   frame itself it would spread over the whole dialog and page. */
.crop-frame__hole {
  position: absolute;
  box-shadow: 0 0 0 100vmax rgb(0 0 0 / 45%);
}

.crop-frame__frame {
  position: absolute;
  box-sizing: border-box;
  border: 2px solid #fff;
  outline: 1px solid rgb(0 0 0 / 60%);
  cursor: move;
}

.crop-frame__frame:focus-visible {
  outline: 3px solid var(--focus, #1a73e8);
  outline-offset: 2px;
}

.crop-frame__handle {
  position: absolute;
  width: 14px;
  height: 14px;
  margin: -7px;
  background: #fff;
  border: 1px solid rgb(0 0 0 / 60%);
}

.crop-frame__handle--nw { top: 0; left: 0; cursor: nwse-resize; }
.crop-frame__handle--n { top: 0; left: 50%; cursor: ns-resize; }
.crop-frame__handle--ne { top: 0; left: 100%; cursor: nesw-resize; }
.crop-frame__handle--e { top: 50%; left: 100%; cursor: ew-resize; }
.crop-frame__handle--se { top: 100%; left: 100%; cursor: nwse-resize; }
.crop-frame__handle--s { top: 100%; left: 50%; cursor: ns-resize; }
.crop-frame__handle--sw { top: 100%; left: 0; cursor: nesw-resize; }
.crop-frame__handle--w { top: 50%; left: 0; cursor: ew-resize; }

.crop-frame__fields {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem 1rem;
}

.crop-frame__fields input {
  width: 6rem;
}
</style>
