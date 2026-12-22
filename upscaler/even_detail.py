"""Second pass for rough surfaces (moss, rock, dirt): make the sharpness even across the picture.

Soft patches are filled with fine detail taken from the same texture's sharp patches."""
import numpy as np
def gauss(a, sig):
    """wrapping blur, so repeating walls stay seamless"""
    h, w = a.shape[:2]; fy, fx = np.fft.fftfreq(h)[:, None], np.fft.rfftfreq(w)[None]; g = np.exp(-2 * (np.pi * sig) ** 2 * (fy ** 2 + fx ** 2))
    if a.ndim == 3: g = g[..., None]
    return np.fft.irfft2(np.fft.rfft2(a, axes=(0, 1)) * g, s=(h, w), axes=(0, 1))
def energy(d, win): return np.sqrt(np.maximum(gauss((d.mean(2)) ** 2, win), 1e-6))
def unevenness(rgb):
    """how much sharpness varies over the picture (0 = even)"""
    e = energy(rgb - gauss(rgb, 4), rgb.shape[0] / 28); return float(np.percentile(e, 90) / np.percentile(e, 10))
def even(rgb, strength=1.0, level=60, seed=5):
    a = rgb.astype(np.float64); h, w, _ = a.shape; rng = np.random.default_rng(seed); k = h / 1024
    for fine, win in ((9 * k, 30 * k), (3 * k, 18 * k)):                      # medium shapes first, then fine grain
        base = gauss(a, fine); d = a - base; e = energy(d, win); goal = np.percentile(e, level); src = d.copy(); have = e ** 2
        for _ in range(4):
            sy, sx = int(rng.integers(h // 5, h * 4 // 5)), int(rng.integers(w // 5, w * 4 // 5)); q = np.roll(src, (sy, sx), (0, 1)); eq = np.roll(e, (sy, sx), (0, 1))
            need = np.sqrt(np.maximum((goal * strength) ** 2 - have, 0)); g = np.where(eq > goal * .7, np.minimum(need / eq, 1), 0); g = gauss(g, win / 3)
            tone = np.clip((base.mean(2) + 12) / (np.roll(base.mean(2), (sy, sx), (0, 1)) + 12), .4, 1.6)      # darker spots get gentler detail
            add = q * (g * tone)[..., None]; a = a + add; have = have + (g * tone * eq) ** 2
    return np.clip(a, 0, 255)
