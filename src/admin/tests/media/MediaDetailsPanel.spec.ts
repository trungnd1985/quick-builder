import { describe, expect, it } from 'vitest'
import { fireEvent, render, screen } from '@testing-library/vue'
import { createI18n } from 'vue-i18n'
import { createMemoryHistory, createRouter } from 'vue-router'
import MediaDetailsPanel from '../../src/features/media/MediaDetailsPanel.vue'
import type { Derivation, MediaFile } from '../../src/api/media'
import en from '../../src/i18n/en.json'
import { SITE, imageFile } from './cropFixtures'

// 070 FR-002, FR-013, FR-013a (tasks T029): Crop and resize from an image's details, what a cropped
// file was made from, and Crop again from original. Names are data: shown as text.

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const router = createRouter({
  history: createMemoryHistory(),
  routes: [{ path: '/sites/:siteId/media', name: 'site-media', component: { template: '<div />' } }],
})

const recipe: Derivation = {
  source: { id: 'source-id', fileName: '<b>team</b>.jpg' },
  sourceContentVersion: 1,
  sourceWidth: 4000,
  sourceHeight: 3000,
  preset: { key: 'banner', id: null, name: null },
  area: { x: 0, y: 900, width: 4000, height: 1250 },
  target: { width: 1920, height: 600 },
  enlarged: false,
  format: 'original',
}

function show(file: MediaFile) {
  const events: { crop: number; cropAgain: number } = { crop: 0, cropAgain: 0 }
  render(MediaDetailsPanel, {
    props: { siteId: SITE, file, canEdit: true, onCrop: () => events.crop++, onCropAgain: () => events.cropAgain++ },
    global: { plugins: [i18n, router] },
  })
  return events
}

describe('MediaDetailsPanel, crops', () => {
  it('offers Crop and resize only when the file can be cropped', async () => {
    const events = show(imageFile())
    await fireEvent.click(screen.getByRole('button', { name: 'Crop and resize' }))
    expect(events.crop).toBe(1)
  })

  it('does not offer it for files that cannot be cropped', () => {
    show(imageFile({ canCrop: false, contentType: 'image/gif' }))
    expect(screen.queryByRole('button', { name: 'Crop and resize' })).toBeNull()
  })

  it('links a crop to the original it was made from, by name as text', () => {
    show(imageFile({ derivation: recipe }))
    const link = screen.getByRole('link', { name: '<b>team</b>.jpg' })
    expect(link.getAttribute('href')).toContain('file=source-id')
    expect(document.querySelector('b')).toBeNull()
  })

  it('says the original is gone, without a link, when it is', () => {
    show(imageFile({ derivation: { ...recipe, source: null } }))
    expect(screen.getByText('an image no longer in the library')).toBeTruthy()
    expect(screen.queryByRole('link')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Crop again from original' })).toBeNull()
  })

  it('offers Crop again while the original is there and the member may upload', async () => {
    const events = show(imageFile({ derivation: recipe }))
    await fireEvent.click(screen.getByRole('button', { name: 'Crop again from original' }))
    expect(events.cropAgain).toBe(1)
  })

  it('offers neither to a member who may not upload', () => {
    show(imageFile({ canCrop: false, derivation: recipe }))
    expect(screen.queryByRole('button', { name: 'Crop and resize' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Crop again from original' })).toBeNull()
  })
})
