// 070 FR-011, research IP-06: the name the dialog suggests for a crop,
// `<original stem>-<preset or "crop">-<width>x<height>.<extension of the output format>`. The
// server cleans whatever name is sent and sets its extension from the format, so this only has
// to be a good suggestion.

import type { OutputFormat } from '../../../api/media'

const EXTENSION_BY_FORMAT: Record<Exclude<OutputFormat, 'original'>, string> = { jpeg: 'jpg', png: 'png', webp: 'webp' }
const EXTENSION_BY_TYPE: Record<string, string> = { 'image/jpeg': 'jpg', 'image/png': 'png', 'image/webp': 'webp', 'image/avif': 'avif' }

/** Lower-case ASCII letters and digits joined by hyphens, accents folded: "Banner / hero" → "banner-hero". */
export function slug(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{M}+/gu, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
}

/** A name without its extension. */
export function stem(name: string): string {
  const dot = name.lastIndexOf('.')
  return dot > 0 ? name.slice(0, dot) : name
}

/** The extension a crop is saved with: the output format's, or the original's own. */
export function extensionFor(format: OutputFormat, originalName: string, originalType: string): string {
  if (format !== 'original') return EXTENSION_BY_FORMAT[format]
  const dot = originalName.lastIndexOf('.')
  return dot > 0 && dot < originalName.length - 1 ? originalName.slice(dot + 1).toLowerCase() : (EXTENSION_BY_TYPE[originalType] ?? 'jpg')
}

/** The suggested name; `label` is the preset's displayed name, or null for a custom size or free crop. */
export function suggestedName(
  originalName: string,
  originalType: string,
  label: string | null,
  width: number,
  height: number,
  format: OutputFormat,
): string {
  const part = (label && slug(label)) || 'crop'
  return `${stem(originalName)}-${part}-${width}x${height}.${extensionFor(format, originalName, originalType)}`
}

/** `name` with its extension set to the output format's. */
export function withExtension(name: string, format: OutputFormat, originalName: string, originalType: string): string {
  return `${stem(name)}.${extensionFor(format, originalName, originalType)}`
}
