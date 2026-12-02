/* =========================================================================
 * NESIA DOWNLOADER V3 — PURE FORMAT & SANITIZATION HELPERS
 * ========================================================================= */

import { PlatformType } from './types.js';

export function escapeHtml(raw: string | null | undefined): string {
  if (!raw) return '';
  return raw
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export function sanitizeMediaUrl(url: string | null | undefined): string {
  if (!url) return '';
  const trimmed = url.trim();
  if (
    trimmed.startsWith('https://') ||
    trimmed.startsWith('http://') ||
    trimmed.startsWith('data:image/')
  ) {
    return trimmed;
  }
  return '';
}

export function platformDisplayName(platform: PlatformType): string {
  switch (platform) {
    case 'Instagram': return 'Instagram';
    case 'TikTok': return 'TikTok';
    case 'X': return 'X (Twitter)';
    case 'YouTubeMusic': return 'YouTube Music';
    case 'YouTube': return 'YouTube';
    default: return 'Media';
  }
}

export function platformSubtitle(platform: PlatformType): string {
  switch (platform) {
    case 'Instagram': return 'Posts, Reels, Carousels, Stories, Highlights & Profiles';
    case 'TikTok': return 'Watermark-free Videos, Photo Slideshows & Profiles';
    case 'X': return 'Videos, GIFs & Photos from Posts';
    case 'YouTubeMusic': return 'Tracks, Albums & Playlists with Album Art';
    case 'YouTube': return 'Videos up to 4K, Audio Extracts & Playlists';
    default: return 'Paste any supported link to inspect and download';
  }
}

export function platformPlaceholder(platform: PlatformType): string {
  switch (platform) {
    case 'Instagram': return 'Paste Instagram link or @username...';
    case 'TikTok': return 'Paste TikTok link or @username...';
    case 'X': return 'Paste X (Twitter) link...';
    case 'YouTubeMusic': return 'Paste YouTube Music link...';
    case 'YouTube': return 'Paste YouTube link...';
    default: return 'Paste media link...';
  }
}

export function formatCompactNumber(num: number): string {
  if (!Number.isFinite(num) || num < 0) return '0';
  if (num >= 1_000_000) return `${(num / 1_000_000).toFixed(1).replace(/\.0$/, '')}M`;
  if (num >= 1_000) return `${(num / 1_000).toFixed(1).replace(/\.0$/, '')}K`;
  return String(num);
}

export function formatQualityLabel(raw: string | null | undefined, isAudio = false): string {
  if (!raw || !raw.trim()) return isAudio ? '320 kbps' : '1080p HD';
  const clean = raw
    .replace(/\(Terbaik\)/gi, '')
    .replace(/\(Sedang\)/gi, '')
    .replace(/\(Hemat data\)/gi, '')
    .replace(/\(Maksimal\)/gi, '')
    .replace(/\(Tinggi\)/gi, '')
    .replace(/\(Standar\)/gi, '')
    .replace(/\(Bitrate Tertinggi\)/gi, '')
    .replace(/\(Resolusi Asli\)/gi, '')
    .replace(/\(Full HD\)/gi, '')
    .trim();

  const lower = clean.toLowerCase();
  if (lower === 'terbaik' || lower === 'best') return 'Original';
  if (lower === 'sedang' || lower === 'medium') return 'Standard';
  if (lower === 'hemat data' || lower === 'data saver') return 'Data Saver';
  if (lower === 'original' || lower === 'original audio') return isAudio ? 'Original Audio' : 'Original';
  if (clean === '1080p') return '1080p HD';
  if (clean === '1440p') return '1440p 2K';
  if (clean === '2160p') return '2160p 4K';
  return clean || raw;
}

export function normalizeDefaultQuality(raw: string | null | undefined): 'Best' | 'Medium' | 'Data Saver' {
  const lower = (raw || '').toLowerCase();
  if (lower.includes('hemat') || lower.includes('saver') || lower.includes('low')) return 'Data Saver';
  if (lower.includes('sedang') || lower.includes('medium')) return 'Medium';
  return 'Best';
}
