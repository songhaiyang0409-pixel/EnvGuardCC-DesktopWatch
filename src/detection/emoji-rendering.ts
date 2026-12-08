// Returns only a categorical result. Pixel buffers stay in this function.
export type EmojiRendering = 'color' | 'monochrome' | 'unconfirmed';

export function measureEmojiRendering(): EmojiRendering {
  try {
    const canvas = document.createElement('canvas');
    canvas.width = 64; canvas.height = 56;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    if (!ctx) return 'unconfirmed';
    ctx.font = '32px system-ui, sans-serif';
    ctx.fillStyle = '#000';
    function draw(glyph: string) {
      ctx!.clearRect(0, 0, 64, 56);
      ctx!.fillText(glyph, 4, 40);
      return ctx!.getImageData(0, 0, 64, 56).data;
    }
    function ink(data: Uint8ClampedArray, colorOnly = false) {
      let count = 0;
      for (let i = 0; i < data.length; i += 4) {
        if (data[i + 3] < 128) continue;
        if (!colorOnly || Math.max(data[i], data[i+1], data[i+2]) - Math.min(data[i], data[i+1], data[i+2]) > 35) count++;
      }
      return count;
    }
    const same = (a: Uint8ClampedArray, b: Uint8ClampedArray) => a.length === b.length && a.every((v, i) => v === b[i]);
    const blank = draw('');
    const control = draw('A');
    if (ink(blank) || ink(control) < 12 || ink(control, true) > 6) return 'unconfirmed';
    const missing = draw('\u0378');
    const face = draw('😀');
    const rocket = draw('🚀');
    if (same(face, rocket) || same(face, missing) || same(rocket, missing) || Math.min(ink(face), ink(rocket)) < 12) return 'unconfirmed';
    return ink(face, true) >= 12 && ink(rocket, true) >= 12 ? 'color' : 'monochrome';
  } catch { return 'unconfirmed'; }
}
