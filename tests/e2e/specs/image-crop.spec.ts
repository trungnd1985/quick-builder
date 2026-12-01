// 070 (tasks T061): crop and resize an image into a new file, by keyboard only, then manage the
// site's presets. Every screen and the dialog are scanned with axe (SC-006), and the dialog must be
// usable within two seconds (SC-002).
import { mkdtemp, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { deflateSync } from 'node:zlib'
import { expect, test } from '../fixtures/index.js'
import { CropDialog, ImagePresetsScreen, MediaScreen } from '../pages/media.js'

const CRC_TABLE = Array.from({ length: 256 }, (_, n) => {
  let c = n
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
  return c >>> 0
})

function crc(bytes: Buffer): number {
  let c = 0xffffffff
  for (const b of bytes) c = CRC_TABLE[(c ^ b) & 0xff]! ^ (c >>> 8)
  return (c ^ 0xffffffff) >>> 0
}

function chunk(type: string, data: Buffer): Buffer {
  const length = Buffer.alloc(4)
  length.writeUInt32BE(data.length)
  const body = Buffer.concat([Buffer.from(type, 'ascii'), data])
  const sum = Buffer.alloc(4)
  sum.writeUInt32BE(crc(body))
  return Buffer.concat([length, body, sum])
}

/** A width × height PNG, blue above and amber below, written to a temporary file. */
async function photo(name: string, width: number, height: number): Promise<string> {
  const header = Buffer.alloc(13)
  header.writeUInt32BE(width, 0)
  header.writeUInt32BE(height, 4)
  header[8] = 8
  header[9] = 2
  const rows: Buffer[] = []
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + width * 3)
    const colour = y < height / 2 ? [40, 110, 200] : [230, 170, 40]
    for (let x = 0; x < width; x++) row.set(colour, 1 + x * 3)
    rows.push(row)
  }

  const png = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', header),
    chunk('IDAT', deflateSync(Buffer.concat(rows))),
    chunk('IEND', Buffer.alloc(0)),
  ])
  const file = path.join(await mkdtemp(path.join(tmpdir(), 'qb-crop-')), name)
  await writeFile(file, png)
  return file
}

test('an image is cropped to a preset by keyboard, and presets are managed', async ({ page, kind, scan, seed }) => {
  const site = await seed.site('Crops')
  const media = new MediaScreen(page, kind, scan)
  const crop = new CropDialog(page, scan)

  await test.step('upload a photo', async () => {
    await media.open(site)
    await media.upload(await photo('wide.png', 2400, 1600), 'wide.png')
  })

  await test.step('the dialog is usable within two seconds', async () => {
    const started = Date.now()
    await page.getByRole('button', { name: 'Crop and resize wide.png' }).click()
    await expect(crop.frame).toBeVisible()
    await expect(crop.dialog.getByLabel('File name')).not.toHaveValue('')
    expect(Date.now() - started).toBeLessThan(2000)
    await crop.waitLoaded()
  })

  await test.step('choose Banner and place the frame with the keyboard', async () => {
    await crop.dialog.getByLabel('Presets').selectOption('banner')
    await expect(crop.dialog.getByText('Result: 1920 × 600 px')).toBeVisible()
    await crop.dialog.getByRole('group', { name: 'Crop frame' }).press('Home')
    await crop.dialog.getByRole('group', { name: 'Crop frame' }).press('Shift+ArrowUp')
    await crop.dialog.getByRole('group', { name: 'Crop frame' }).press('ArrowUp')
    await expect(crop.dialog.getByLabel('Y', { exact: true })).toHaveValue('414')
    await expect(crop.dialog.getByRole('status').filter({ hasText: 'Crop 2400 × 750 at 0, 414' })).toBeAttached()
  })

  await test.step('save it as a new file', async () => {
    await crop.dialog.getByRole('button', { name: 'Save as new file' }).press('Enter')
    await expect(crop.dialog.getByText('wide-banner-hero-1920x600.png was saved.')).toBeVisible()
    await crop.dialog.getByRole('button', { name: 'Open wide-banner-hero-1920x600.png' }).click()
  })

  await test.step('the crop says what it was made from', async () => {
    const details = page.getByRole('complementary', { name: 'wide-banner-hero-1920x600.png' })
    await expect(details.getByRole('link', { name: 'wide.png' })).toBeVisible()
    await expect(details.getByText('1920 × 600 px')).toBeVisible()
    await expect(details.getByRole('button', { name: 'Crop again from original' })).toBeVisible()
  })

  await test.step('add a preset of the site\'s own and hide a built-in', async () => {
    await page.getByRole('link', { name: 'Image presets' }).click()
    const presets = new ImagePresetsScreen(page, kind, scan)
    await presets.waitLoaded()
    await page.getByRole('button', { name: 'Add a preset' }).click()
    await page.getByLabel('Name').fill('Ad slot')
    await page.getByLabel('Width (px)').fill('728')
    await page.getByLabel('Height (px)').fill('90')
    await page.getByLabel('Hide Portrait / story').uncheck()
    await page.getByRole('button', { name: 'Save presets' }).click()
    await expect(page.getByText('The presets were saved.')).toBeAttached()
    await scan('media-presets')
  })

  await test.step('the crop dialog offers the new preset and not the hidden one', async () => {
    await media.open(site)
    await page.getByRole('button', { name: 'Details of wide.png' }).click()
    await page.getByRole('button', { name: 'Crop and resize', exact: true }).click()
    await crop.waitLoaded()
    const options = await crop.dialog.getByLabel('Presets').getByRole('option').allTextContents()
    expect(options.map((o) => o.trim())).toContain('Ad slot (728 × 90)')
    expect(options.join('|')).not.toContain('Portrait / story')
  })
})
