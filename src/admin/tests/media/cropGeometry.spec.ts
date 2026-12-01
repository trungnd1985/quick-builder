import { readFileSync } from 'node:fs'
import { resolve as resolvePath } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  clampMove,
  fitCentred,
  resizeFree,
  resizeFromHandle,
  resizeLocked,
  resolve,
  scaleArea,
  setWidthLocked,
  toDisplay,
  toSource,
  validateTarget,
} from '../../src/features/media/crop/cropGeometry'
import type { CropArea, Size } from '../../src/api/media'

// 070 research IP-02, IP-03, IP-10, IP-11, IP-12 (tasks T021). The shared cases are the same file
// CropPlanTests.cs reads, so the dialog's preview and the server's result always agree (IP-13).

interface Vector {
  name: string
  image: [number, number]
  area: [number, number, number, number]
  target: { width: number; height: number } | { free: true }
  enlarge: boolean
  maxPixels?: number
  expect:
    | { valid: false; field: 'area' | 'target' }
    | { width: number; height: number; enlarged: boolean; reducedFrom: [number, number] | null }
}

// Vitest runs from src/admin.
const vectors = (
  JSON.parse(readFileSync(resolvePath(process.cwd(), '../../tests/fixtures/media/crop-vectors.json'), 'utf8')) as { cases: Vector[] }
).cases

const area = (x: number, y: number, width: number, height: number): CropArea => ({ x, y, width, height })
const size = (width: number, height: number): Size => ({ width, height })

describe('the shared crop cases', () => {
  it.each(vectors.map((v) => [v.name, v] as const))('%s', (_name, v) => {
    const target = 'free' in v.target ? null : size(v.target.width, v.target.height)
    const decision = resolve(size(...v.image), area(...v.area), target, v.enlarge, v.maxPixels)

    if ('valid' in v.expect) {
      expect(decision.valid).toBe(false)
      if (!decision.valid) expect(decision.field).toBe(v.expect.field)
      return
    }

    expect(decision.valid).toBe(true)
    if (decision.valid) {
      expect([decision.width, decision.height]).toEqual([v.expect.width, v.expect.height])
      expect(decision.enlarged).toBe(v.expect.enlarged)
      expect(decision.reducedFrom ? [decision.reducedFrom.width, decision.reducedFrom.height] : null).toEqual(v.expect.reducedFrom)
    }
  })
})

describe('fitting a frame', () => {
  it('centres the largest frame of the ratio that fits', () => {
    expect(fitCentred(size(4000, 3000), size(1920, 600))).toEqual(area(0, 875, 4000, 1250))
    expect(fitCentred(size(4000, 3000), size(1080, 1080))).toEqual(area(500, 0, 3000, 3000))
    expect(fitCentred(size(800, 1200), size(1920, 600))).toEqual(area(0, 475, 800, 250))
  })

  it('takes the whole image for a free crop', () => {
    expect(fitCentred(size(3000, 2000), null)).toEqual(area(0, 0, 3000, 2000))
  })

  it('always fits the shared rules', () => {
    for (const [w, h, tw, th] of [
      [4000, 3000, 1200, 630],
      [801, 599, 728, 90],
      [333, 777, 1080, 1920],
    ]) {
      const frame = fitCentred(size(w, h), size(tw, th))
      expect(Math.abs(frame.width * th - frame.height * tw)).toBeLessThanOrEqual(Math.max(tw, th))
      expect(frame.x + frame.width).toBeLessThanOrEqual(w)
      expect(frame.y + frame.height).toBeLessThanOrEqual(h)
    }
  })
})

describe('moving and resizing', () => {
  const image = size(4000, 3000)

  it('moves by whole source pixels and stops at the edges', () => {
    const frame = area(100, 100, 2000, 625)
    expect(clampMove(frame, image, 10, -1)).toEqual(area(110, 99, 2000, 625))
    expect(clampMove(frame, image, -500, 0)).toEqual(area(0, 100, 2000, 625))
    expect(clampMove(frame, image, 5000, 5000)).toEqual(area(2000, 2375, 2000, 625))
  })

  it('resizes about the centre keeping the ratio', () => {
    const frame = area(1000, 1000, 1920, 600)
    const bigger = resizeLocked(frame, image, size(1920, 600), 10)
    expect(bigger.width).toBe(1930)
    expect(bigger.height).toBe(603)
    expect(bigger.x).toBe(995)

    const smaller = resizeLocked(frame, image, size(1920, 600), -1)
    expect(smaller.width).toBe(1919)
  })

  it('never grows past the image or shrinks under 16 pixels', () => {
    const frame = fitCentred(image, size(1920, 600))
    expect(resizeLocked(frame, image, size(1920, 600), 500)).toEqual(frame)
    const tiny = resizeLocked(area(0, 0, 64, 20), image, size(1920, 600), -1000)
    expect(Math.min(tiny.width, tiny.height)).toBeGreaterThanOrEqual(16)
  })

  it('sets an exact width, height following it', () => {
    expect(setWidthLocked(area(0, 0, 1920, 600), image, size(1920, 600), 3200)).toEqual(area(0, 0, 3200, 1000))
  })

  it('moves free edges independently and keeps the frame inside', () => {
    const frame = area(100, 100, 1000, 1000)
    expect(resizeFree(frame, image, { right: 50, bottom: -20 })).toEqual(area(100, 100, 1050, 980))
    expect(resizeFree(frame, image, { left: -200 })).toEqual(area(0, 100, 1100, 1000))
    expect(resizeFree(frame, image, { left: 990 })).toEqual(area(1084, 100, 16, 1000))
  })
})

describe('the dialog image and Crop again', () => {
  it('maps between the displayed image and source pixels', () => {
    const image = size(4000, 3000)
    const display = size(800, 600)
    expect(toSource(100, display, image)).toBe(500)
    expect(toDisplay(area(500, 250, 2000, 625), display, image)).toEqual({ x: 100, y: 50, width: 400, height: 125 })
  })

  it('scales a recorded area to the original\'s new size and keeps it inside', () => {
    expect(scaleArea(area(0, 900, 4000, 1250), size(4000, 3000), size(3000, 2000), size(1920, 600))).toEqual(area(0, 600, 3000, 938))
    const scaled = scaleArea(area(2000, 1500, 2000, 1500), size(4000, 3000), size(1000, 1000), null)
    expect(scaled.x + scaled.width).toBeLessThanOrEqual(1000)
    expect(scaled.y + scaled.height).toBeLessThanOrEqual(1000)
  })
})

describe('typed sizes', () => {
  it.each([
    [16, 8000, null],
    [15, 400, 'range'],
    [400, 8001, 'range'],
    [12.5, 400, 'whole'],
    [Number.NaN, 400, 'whole'],
  ])('%s × %s', (w, h, problem) => {
    expect(validateTarget(size(w, h))).toBe(problem)
  })
})

describe('dragging a handle', () => {
  const image = size(4000, 3000)

  it('keeps the opposite corner of a locked frame where it is', () => {
    const start = area(1000, 1000, 1920, 600)
    expect(resizeFromHandle(start, image, size(1920, 600), 'se', 80, 0)).toEqual(area(1000, 1000, 2000, 625))
    expect(resizeFromHandle(start, image, size(1920, 600), 'nw', -80, 0)).toEqual(area(920, 975, 2000, 625))
  })

  it('stops a locked frame at the edge it grows towards', () => {
    const start = area(3000, 2000, 640, 200)
    const grown = resizeFromHandle(start, image, size(1920, 600), 'se', 5000, 0)
    expect(grown.x + grown.width).toBeLessThanOrEqual(4000)
    expect(grown.y + grown.height).toBeLessThanOrEqual(3000)
    expect(grown.x).toBe(3000)
  })

  it('moves only the named edges of a free frame', () => {
    expect(resizeFromHandle(area(100, 100, 500, 500), image, null, 'e', 30, 99)).toEqual(area(100, 100, 530, 500))
    expect(resizeFromHandle(area(100, 100, 500, 500), image, null, 'nw', 50, -50)).toEqual(area(150, 50, 450, 550))
  })
})
