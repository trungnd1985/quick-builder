import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor } from '@testing-library/vue'
import { createI18n } from 'vue-i18n'
import UploadArea from '../../src/features/media/UploadArea.vue'
import type { MediaFile } from '../../src/api/media'
import en from '../../src/i18n/en.json'
import { FakeXhr, SITE, chooseFiles, cropResult, imageFile, stubFetch } from './cropFixtures'

// 070 US2 (tasks T038, T039): finished image uploads offer Crop and resize; documents, animated
// images and failures do not. In the editor's picker an image is not chosen at once: the member
// uses it or crops it, and a crop saved there is what the picker chooses (FR-017).

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

function mount(mode: 'library' | 'picker' = 'library') {
  const uploaded: MediaFile[] = []
  const chosen: MediaFile[] = []
  const view = render(UploadArea, {
    props: { siteId: SITE, mode, onUploaded: (f: MediaFile) => uploaded.push(f), onChoose: (f: MediaFile) => chosen.push(f) },
    global: { plugins: [i18n] },
  })
  const input = view.container.querySelector('input[type=file]') as HTMLInputElement
  return { ...view, input, uploaded, chosen }
}

beforeEach(() => {
  vi.stubGlobal('XMLHttpRequest', FakeXhr)
})

afterEach(() => {
  FakeXhr.replies = []
  vi.unstubAllGlobals()
})

describe('UploadArea, crop after upload', () => {
  it('offers Crop and resize on finished images only', async () => {
    FakeXhr.replies = [
      { status: 201, body: imageFile({ id: 'a', fileName: 'a.jpg' }) },
      { status: 201, body: imageFile({ id: 'b', fileName: 'b.pdf', contentType: 'application/pdf', canCrop: false }) },
      { status: 201, body: imageFile({ id: 'c', fileName: 'c.gif', contentType: 'image/gif', canCrop: false }) },
      { status: 415, body: { title: 'x', status: 415, errorCode: 'media.unsupported_type' } },
    ]
    const view = mount()
    await chooseFiles(view.input, ['a.jpg', 'b.pdf', 'c.gif', 'd.jpg'])

    await waitFor(() => expect(view.uploaded).toHaveLength(3))
    expect(screen.getByRole('button', { name: 'Crop and resize a.jpg' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Crop and resize b.pdf' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Crop and resize c.gif' })).toBeNull()
    expect(screen.getAllByRole('button', { name: /Crop and resize/ })).toHaveLength(1)
  })

  it('adds a crop saved from a row to the library', async () => {
    FakeXhr.replies = [{ status: 201, body: imageFile() }]
    stubFetch({ crops: [{ status: 201, body: cropResult() }] })
    const view = mount()
    await chooseFiles(view.input, ['team.jpg'])

    await fireEvent.click(await screen.findByRole('button', { name: 'Crop and resize team.jpg' }))
    await waitFor(() => expect((screen.getByLabelText('File name') as HTMLInputElement).value).not.toBe(''))
    await fireEvent.click(screen.getByRole('button', { name: 'Save as new file' }))

    await waitFor(() => expect(view.uploaded.map((f) => f.id)).toEqual([imageFile().id, cropResult().id]))
    expect(view.chosen).toEqual([])
  })

  it('in the picker, chooses a document at once but lets the member crop an image', async () => {
    FakeXhr.replies = [
      { status: 201, body: imageFile({ id: 'doc', fileName: 'b.gif', contentType: 'image/gif', canCrop: false }) },
    ]
    const view = mount('picker')
    await chooseFiles(view.input, ['b.gif'])
    await waitFor(() => expect(view.chosen.map((f) => f.id)).toEqual(['doc']))

    FakeXhr.replies = [{ status: 201, body: imageFile() }]
    await chooseFiles(view.input, ['team.jpg'])
    await screen.findByRole('button', { name: 'Use team.jpg' })
    expect(view.chosen).toHaveLength(1)

    await fireEvent.click(screen.getByRole('button', { name: 'Use team.jpg' }))
    expect(view.chosen.map((f) => f.id)).toEqual(['doc', imageFile().id])
  })

  it('in the picker, chooses the crop rather than the original (FR-017)', async () => {
    FakeXhr.replies = [{ status: 201, body: imageFile() }]
    stubFetch({ crops: [{ status: 201, body: cropResult() }] })
    const view = mount('picker')
    await chooseFiles(view.input, ['team.jpg'])

    await fireEvent.click(await screen.findByRole('button', { name: 'Crop and resize team.jpg' }))
    await waitFor(() => expect((screen.getByLabelText('File name') as HTMLInputElement).value).not.toBe(''))
    await fireEvent.click(screen.getByRole('button', { name: 'Save as new file' }))

    await waitFor(() => expect(view.chosen.map((f) => f.id)).toEqual([cropResult().id]))
  })
})
