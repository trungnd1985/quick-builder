import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen } from '@testing-library/vue'
import { createI18n } from 'vue-i18n'
import axe from 'axe-core'
import CropFrame from '../../src/features/media/crop/CropFrame.vue'
import type { CropArea, Size } from '../../src/api/media'
import en from '../../src/i18n/en.json'

// 070 FR-004, FR-028, research IP-11 (tasks T027): the frame moves and resizes by pointer, touch and
// keyboard in source pixels, keeps its ratio when locked, stays inside the image, has exact number
// fields, and announces where it is.

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const image: Size = { width: 4000, height: 3000 }

function renderFrame(area: CropArea, ratio: Size | null = { width: 1920, height: 600 }) {
  const updates: CropArea[] = []
  const view = render(CropFrame, {
    props: {
      src: '/img.jpg',
      alt: '',
      imageSize: image,
      ratio,
      area,
      'onUpdate:area': (next: CropArea) => {
        updates.push(next)
        void view.rerender({ area: next })
      },
    },
    global: { plugins: [i18n] },
  })
  const last = (): CropArea => updates.at(-1) ?? area
  return { ...view, updates, last }
}

const frame = () => screen.getByRole('group', { name: 'Crop frame' })

/** Types into a number field the way a member does: the frame follows when the field is left. */
async function enter(label: string, value: string): Promise<void> {
  const input = screen.getByLabelText(label) as HTMLInputElement
  input.value = value
  await fireEvent.change(input)
}

afterEach(() => {
  vi.useRealTimers()
})

describe('CropFrame', () => {
  it('is a labelled, described group the keyboard can reach', async () => {
    const { container } = renderFrame({ x: 0, y: 875, width: 4000, height: 1250 })
    expect(frame().getAttribute('tabindex')).toBe('0')
    expect(frame().getAttribute('aria-describedby')).toBeTruthy()
    const results = await axe.run(container)
    expect(results.violations).toEqual([])
  })

  it('moves one source pixel per arrow and ten with Shift, stopping at the edges', async () => {
    const view = renderFrame({ x: 100, y: 100, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: 'ArrowRight' })
    expect(view.last()).toEqual({ x: 101, y: 100, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: 'ArrowDown', shiftKey: true })
    expect(view.last()).toEqual({ x: 101, y: 110, width: 1920, height: 600 })
    for (let i = 0; i < 20; i++) await fireEvent.keyDown(frame(), { key: 'ArrowUp', shiftKey: true })
    expect(view.last().y).toBe(0)
  })

  it('resizes about its centre with + and −, keeping the ratio', async () => {
    const view = renderFrame({ x: 1000, y: 1000, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: '+', shiftKey: true })
    expect(view.last().width).toBe(1930)
    expect(view.last().height).toBe(603)
    await fireEvent.keyDown(frame(), { key: '-' })
    expect(view.last().width).toBe(1929)
    await fireEvent.keyDown(frame(), { key: 'ArrowRight', ctrlKey: true })
    expect(view.last().width).toBe(1930)
  })

  it('centres with Home and fills with End', async () => {
    const view = renderFrame({ x: 0, y: 0, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: 'Home' })
    expect(view.last()).toEqual({ x: 1040, y: 1200, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: 'End' })
    expect(view.last()).toEqual({ x: 0, y: 875, width: 4000, height: 1250 })
  })

  it('has exact number fields, the height following the width when locked', async () => {
    const view = renderFrame({ x: 0, y: 875, width: 4000, height: 1250 })
    await enter('Width', '3200')
    expect(view.last()).toEqual({ x: 0, y: 875, width: 3200, height: 1000 })
    await enter('X', '500')
    expect(view.last().x).toBe(500)
    expect((screen.getByLabelText('Height') as HTMLInputElement).value).toBe('1000')
  })

  it('lets a free frame take any shape from its fields', async () => {
    const view = renderFrame({ x: 0, y: 0, width: 4000, height: 3000 }, null)
    await enter('Width', '2000')
    await enter('Height', '1500')
    expect(view.last()).toEqual({ x: 0, y: 0, width: 2000, height: 1500 })
  })

  it('moves by pointer drag, in source pixels', async () => {
    const view = renderFrame({ x: 100, y: 100, width: 1920, height: 600 })
    // jsdom lays nothing out, so the frame shows the image at its own size: 1 screen pixel is 1 source pixel.
    await fireEvent.pointerDown(frame(), { clientX: 10, clientY: 10, pointerId: 1, button: 0 })
    await fireEvent.pointerMove(frame(), { clientX: 60, clientY: 30, pointerId: 1 })
    await fireEvent.pointerUp(frame(), { clientX: 60, clientY: 30, pointerId: 1 })
    expect(view.last()).toEqual({ x: 150, y: 120, width: 1920, height: 600 })
  })

  it('resizes by dragging a corner, keeping the ratio', async () => {
    const view = renderFrame({ x: 1000, y: 1000, width: 1920, height: 600 })
    const corner = view.container.querySelector('[data-handle="se"]') as HTMLElement
    await fireEvent.pointerDown(corner, { clientX: 0, clientY: 0, pointerId: 2, button: 0 })
    await fireEvent.pointerMove(corner, { clientX: 80, clientY: 0, pointerId: 2 })
    await fireEvent.pointerUp(corner, { clientX: 80, clientY: 0, pointerId: 2 })
    expect(view.last()).toEqual({ x: 1000, y: 1000, width: 2000, height: 625 })
  })

  it('offers corner handles only when the ratio is locked', () => {
    const locked = renderFrame({ x: 0, y: 875, width: 4000, height: 1250 })
    expect(locked.container.querySelectorAll('[data-handle]')).toHaveLength(4)
    locked.unmount()
    const free = renderFrame({ x: 0, y: 0, width: 4000, height: 3000 }, null)
    expect(free.container.querySelectorAll('[data-handle]')).toHaveLength(8)
  })

  it('scales about the centre with the frame size slider', async () => {
    const view = renderFrame({ x: 0, y: 875, width: 4000, height: 1250 })
    await fireEvent.update(screen.getByLabelText('Frame size'), '2000')
    expect(view.last()).toEqual({ x: 1000, y: 1188, width: 2000, height: 625 })
  })

  it('announces where the frame is, once it settles', async () => {
    vi.useFakeTimers()
    renderFrame({ x: 100, y: 100, width: 1920, height: 600 })
    await fireEvent.keyDown(frame(), { key: 'ArrowRight' })
    await fireEvent.keyDown(frame(), { key: 'ArrowRight' })
    const status = screen.getByRole('status')
    expect(status.textContent?.trim()).toBe('')
    await vi.advanceTimersByTimeAsync(600)
    expect(status.textContent).toContain('Crop 1920 × 600 at 102, 100')
  })
})
