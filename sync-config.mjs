// Merges Settle's config.js + config.local.js into tizen-nui/res/config.json (gitignored, never printed!)
// and copies crisp brand PNG fallbacks into tizen-nui/res/brands/.
import { readFileSync, writeFileSync, mkdirSync, copyFileSync, existsSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { join, resolve } from 'node:path';
import vm from 'node:vm';

const root = resolve(import.meta.dirname);
const settleSrc = resolve(root, '..', 'settle', 'src');
const resDir = join(root, 'tizen-nui', 'res');
const brandsOut = join(resDir, 'brands');
mkdirSync(brandsOut, { recursive: true });
mkdirSync(join(root, 'tizen-nui', 'shared', 'res'), { recursive: true });
mkdirSync(join(root, 'tizen-nui', 'lib'), { recursive: true });

// Evaluate config.local.js + config.js in an isolated VM context (never logs keys)
const ctx = { window: {} };
const localPath = join(settleSrc, 'js', 'config.local.js');
if (existsSync(localPath)) {
  vm.runInNewContext(readFileSync(localPath, 'utf8'), ctx);
}
vm.runInNewContext(readFileSync(join(settleSrc, 'js', 'config.js'), 'utf8'), ctx);

const cfg = ctx.window.LAUNCHER_CONFIG || {};
const out = {
  locale: cfg.locale || 'en-US',
  region: cfg.region || 'US',
  pcUrl: cfg.pcUrl || '',
  weather: {
    latitude: cfg.weather?.latitude ?? 40.7128,
    longitude: cfg.weather?.longitude ?? -74.0060,
    label: cfg.weather?.label || 'New York',
    timezone: cfg.weather?.timezone || 'auto'
  },
  wallpaper: {
    queries: Array.isArray(cfg.wallpaper?.query)
      ? cfg.wallpaper.query
      : [String(cfg.wallpaper?.query || 'mountain landscape')],
    width: 1280,
    height: 720
  },
  keys: {
    tmdb: cfg.keys?.tmdb || '',
    unsplash: cfg.keys?.unsplash || '',
    omdb: cfg.keys?.omdb || ''
  },
  controlCenter: {
    vetroPort: cfg.controlCenter?.vetroPort || 8099,
    vetroHost: cfg.controlCenter?.vetroHost || '',
    pictureModes: (cfg.controlCenter?.pictureModes || [[65536, 'Dynamic'], [65537, 'Standard'], [65552, 'Eco'], [65538, 'Movie']])
      .map(([code, name]) => ({ code: Number(code), name: String(name) })),
    soundModes: (cfg.controlCenter?.soundModes || [[1, 'Standard'], [5, 'Amplify']])
      .map(([code, name]) => ({ code: Number(code), name: String(name) })),
    inputs: (cfg.controlCenter?.inputs || [
      { type: 13, label: 'HDMI 1' }, { type: 14, label: 'HDMI 2' },
      { type: 15, label: 'HDMI 3' }, { type: 16, label: 'HDMI 4' }, { type: 0, label: 'TV' }
    ]).map((i) => ({ type: Number(i.type), label: String(i.label) }))
  },
  samsungHome: cfg.samsungHome || ['com.samsung.tv.home.media', 'com.samsung.tv.home.sidebar', 'com.samsung.tv.coba.newhome'],
  nuvio: {
    operation: cfg.nuvio?.operation || 'http://tizen.org/appcontrol/operation/default',
    key: cfg.nuvio?.key || 'contentTarget',
    apps: (cfg.nuvio?.apps || [
      { appId: 'NuvioTV002.Nuvio', link: 'nuvio-legacy://meta/{type}/{tmdb}' },
      { appId: 'NuvioTV001.NuvioTV', link: 'nuvio://tmdb/{type}/{tmdb}' }
    ])
  }
};

writeFileSync(join(resDir, 'config.json'), JSON.stringify(out, null, 2), 'utf8');
copyFileSync(join(settleSrc, 'icon.png'), join(root, 'tizen-nui', 'shared', 'res', 'SettleRust.png'));

// Generate crisp PNG brand marks for apps without PNG icons on TV (YouTube, Apps, Sources) using Python PIL
const py = `
from PIL import Image, ImageDraw
import os
out = r"${brandsOut}"

def save(name, im):
    im.save(os.path.join(out, name), "PNG")

# YouTube play badge (256x256 transparent)
im = Image.new("RGBA", (256, 256), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.rounded_rectangle([24, 56, 232, 200], radius=36, fill=(255, 0, 0, 255))
d.polygon([(104, 94), (104, 162), (168, 128)], fill=(255, 255, 255, 255))
save("youtube.png", im)

# Apps 3x3 grid icon
im = Image.new("RGBA", (128, 128), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
for r in range(3):
    for c in range(3):
        x, y = 20 + c * 34, 20 + r * 34
        d.rounded_rectangle([x, y, x + 20, y + 20], radius=5, fill=(244, 242, 238, 255))
save("apps.png", im)

# Sources HDMI trapezoid icon
im = Image.new("RGBA", (128, 128), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.polygon([(14, 34), (114, 34), (114, 68), (96, 94), (32, 94), (14, 68)], outline=(244, 242, 238, 255), width=8)
d.line([(36, 62), (92, 62)], fill=(244, 242, 238, 255), width=8)
save("sources.png", im)

# Weather icons (sun, moon, cloud, rain)
im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.ellipse([18, 18, 46, 46], fill=(251, 191, 36, 255))
for dx, dy in [(0,-24),(0,24),(-24,0),(24,0),(-17,-17),(17,17),(-17,17),(17,-17)]:
    d.line([(32 + dx*0.65, 32 + dy*0.65), (32 + dx, 32 + dy)], fill=(251, 191, 36, 255), width=4)
save("wx_sun.png", im)

im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.ellipse([12, 12, 52, 52], fill=(226, 232, 240, 255))
d.ellipse([24, 6, 58, 44], fill=(0, 0, 0, 0))
save("wx_moon.png", im)

im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.ellipse([12, 26, 36, 50], fill=(203, 213, 225, 255))
d.ellipse([22, 14, 48, 40], fill=(203, 213, 225, 255))
d.ellipse([34, 24, 56, 48], fill=(203, 213, 225, 255))
d.rectangle([22, 34, 46, 50], fill=(203, 213, 225, 255))
save("wx_cloud.png", im)

im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.ellipse([12, 16, 36, 38], fill=(203, 213, 225, 255))
d.ellipse([22, 8, 46, 32], fill=(203, 213, 225, 255))
d.ellipse([34, 16, 54, 38], fill=(203, 213, 225, 255))
d.rectangle([22, 24, 44, 38], fill=(203, 213, 225, 255))
for x in (20, 32, 44):
    d.line([(x, 44), (x - 4, 56)], fill=(96, 165, 250, 255), width=4)
save("wx_rain.png", im)
print("Generated brand & weather PNGs OK")
`;
execFileSync('python', ['-'], { input: py, stdio: ['pipe', 'inherit', 'inherit'] });
console.log(`Synced config.json (region=${out.region}, tmdb=${out.keys.tmdb ? 'yes' : 'no'}, unsplash=${out.keys.unsplash ? 'yes' : 'no'})`);
