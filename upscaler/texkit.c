// Fast helpers for upscale_zones.py: PNG unfiltering, DXT decode, DXT1/DXT5 encode.
#include <stdint.h>
#include <string.h>
#include <math.h>
#include <stdlib.h>
#define API __declspec(dllexport)
typedef uint8_t u8; typedef uint16_t u16; typedef uint32_t u32;

API void unfilter(const u8 *in, int h, int stride, int bpp, u8 *out) {
    for (int y = 0; y < h; y++) {
        int f = in[0]; const u8 *s = in + 1; u8 *d = out + (size_t)y * stride; const u8 *p = y ? d - stride : 0;
        for (int x = 0; x < stride; x++) {
            int a = x >= bpp ? d[x - bpp] : 0, b = p ? p[x] : 0, c = (p && x >= bpp) ? p[x - bpp] : 0, v = 0;
            if (f == 1) v = a; else if (f == 2) v = b; else if (f == 3) v = (a + b) >> 1;
            else if (f == 4) { int q = a + b - c, pa = abs(q - a), pb = abs(q - b), pc = abs(q - c); v = (pa <= pb && pa <= pc) ? a : pb <= pc ? b : c; }
            d[x] = (u8)(s[x] + v);
        }
        in += stride + 1;
    }
}
static void un565(int c, int *o) { int r = c >> 11, g = (c >> 5) & 63, b = c & 31; o[0] = (r << 3) | (r >> 2); o[1] = (g << 2) | (g >> 4); o[2] = (b << 3) | (b >> 2); }
static void palette(int c0, int c1, int four, int p[4][3]) {
    un565(c0, p[0]); un565(c1, p[1]);
    for (int k = 0; k < 3; k++) { if (four) { p[2][k] = (2 * p[0][k] + p[1][k]) / 3; p[3][k] = (p[0][k] + 2 * p[1][k]) / 3; } else { p[2][k] = (p[0][k] + p[1][k]) / 2; p[3][k] = 0; } }
}
API void dxt_decode(const u8 *b, int w, int h, int five, u8 *out) {
    for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4) {
        int al[16]; for (int i = 0; i < 16; i++) al[i] = 255;
        if (five) {
            int a[8]; a[0] = b[0]; a[1] = b[1]; uint64_t bits = 0; for (int i = 0; i < 6; i++) bits |= (uint64_t)b[2 + i] << (8 * i);
            if (a[0] > a[1]) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a[0] + i * a[1]) / 7; else { for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a[0] + i * a[1]) / 5; a[6] = 0; a[7] = 255; }
            for (int i = 0; i < 16; i++) al[i] = a[(bits >> (3 * i)) & 7]; b += 8;
        }
        int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8, p[4][3], four = five || c0 > c1; u32 ix = b[4] | b[5] << 8 | b[6] << 16 | (u32)b[7] << 24; palette(c0, c1, four, p); b += 8;
        for (int i = 0; i < 16; i++) { int px = x + (i & 3), py = y + (i >> 2), k = (ix >> (2 * i)) & 3; if (px >= w || py >= h) continue;
            u8 *o = out + ((size_t)py * w + px) * 4; o[0] = p[k][0]; o[1] = p[k][1]; o[2] = p[k][2]; o[3] = (!four && k == 3) ? 0 : al[i]; }
    }
}
static int q565(const float *c) { int r = (int)(c[0] * 31 / 255 + .5f), g = (int)(c[1] * 63 / 255 + .5f), b = (int)(c[2] * 31 / 255 + .5f);
    r = r < 0 ? 0 : r > 31 ? 31 : r; g = g < 0 ? 0 : g > 63 ? 63 : g; b = b < 0 ? 0 : b > 31 ? 31 : b; return r << 11 | g << 5 | b; }
static int assign(const u8 px[16][4], const u8 *solid, int c0, int c1, int four, u8 *ix) {
    int p[4][3], err = 0, n = four ? 4 : 3; palette(c0, c1, four, p);
    for (int i = 0; i < 16; i++) { if (!solid[i]) { ix[i] = 3; continue; } int best = 1 << 30;
        for (int k = 0; k < n; k++) { int a = px[i][0] - p[k][0], b = px[i][1] - p[k][1], c = px[i][2] - p[k][2], e = 3 * a * a + 6 * b * b + c * c; if (e < best) { best = e; ix[i] = (u8)k; } } err += best; }
    return err;
}
static void color_block(const u8 px[16][4], int cut, u8 *out) {
    u8 solid[16], ix[16], bx[16]; int n = 0; float m[3] = {0}, C[6] = {0};
    for (int i = 0; i < 16; i++) { solid[i] = !cut || px[i][3] >= 128; if (solid[i]) { n++; for (int k = 0; k < 3; k++) m[k] += px[i][k]; } }
    if (!n) { memset(out, 0, 4); memset(out + 4, 255, 4); return; }
    int four = n == 16; for (int k = 0; k < 3; k++) m[k] /= n;
    for (int i = 0; i < 16; i++) if (solid[i]) { float a = px[i][0] - m[0], b = px[i][1] - m[1], c = px[i][2] - m[2]; C[0] += a * a; C[1] += a * b; C[2] += a * c; C[3] += b * b; C[4] += b * c; C[5] += c * c; }
    float v[3] = {.577f, .577f, .577f};
    for (int t = 0; t < 6; t++) { float a = C[0] * v[0] + C[1] * v[1] + C[2] * v[2], b = C[1] * v[0] + C[3] * v[1] + C[4] * v[2], c = C[2] * v[0] + C[4] * v[1] + C[5] * v[2], l = sqrtf(a * a + b * b + c * c); if (l < 1e-6f) break; v[0] = a / l; v[1] = b / l; v[2] = c / l; }
    float lo = 1e9f, hi = -1e9f; for (int i = 0; i < 16; i++) if (solid[i]) { float d = (px[i][0] - m[0]) * v[0] + (px[i][1] - m[1]) * v[1] + (px[i][2] - m[2]) * v[2]; if (d < lo) lo = d; if (d > hi) hi = d; }
    float in = (hi - lo) / 32; lo += in; hi -= in; float e0[3], e1[3]; for (int k = 0; k < 3; k++) { e0[k] = m[k] + hi * v[k]; e1[k] = m[k] + lo * v[k]; }
    int b0 = 0, b1 = 0, be = 1 << 30; static const float W4[4] = {1, 0, 2 / 3.f, 1 / 3.f}, W3[4] = {1, 0, .5f, 0};
    for (int it = 0; it < 3; it++) {
        int c0 = q565(e0), c1 = q565(e1); if (four ? c0 < c1 : c0 > c1) { int t = c0; c0 = c1; c1 = t; }
        int e = assign(px, solid, c0, c1, four && c0 != c1, ix); if (e < be) { be = e; b0 = c0; b1 = c1; memcpy(bx, ix, 16); }
        float aa = 0, bb = 0, ab = 0, ax[3] = {0}, bx_[3] = {0}; const float *W = (four && c0 != c1) ? W4 : W3;
        for (int i = 0; i < 16; i++) if (solid[i]) { float a = W[ix[i]], b = 1 - a; aa += a * a; bb += b * b; ab += a * b; for (int k = 0; k < 3; k++) { ax[k] += a * px[i][k]; bx_[k] += b * px[i][k]; } }
        float det = aa * bb - ab * ab; if (fabsf(det) < 1e-4f) break; for (int k = 0; k < 3; k++) { e0[k] = (ax[k] * bb - bx_[k] * ab) / det; e1[k] = (bx_[k] * aa - ax[k] * ab) / det; }
    }
    u32 bits = 0; for (int i = 0; i < 16; i++) bits |= (u32)bx[i] << (2 * i);
    out[0] = (u8)b0; out[1] = (u8)(b0 >> 8); out[2] = (u8)b1; out[3] = (u8)(b1 >> 8); memcpy(out + 4, &bits, 4);
}
static void alpha_block(const u8 px[16][4], u8 *out) {
    int hi = 0, lo = 255; for (int i = 0; i < 16; i++) { if (px[i][3] > hi) hi = px[i][3]; if (px[i][3] < lo) lo = px[i][3]; }
    uint64_t bits = 0; if (hi > lo) { int a[8]; a[0] = hi; a[1] = lo; for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * hi + i * lo) / 7;
        for (int i = 0; i < 16; i++) { int b = 999, k = 0; for (int j = 0; j < 8; j++) { int d = abs(px[i][3] - a[j]); if (d < b) { b = d; k = j; } } bits |= (uint64_t)k << (3 * i); } }
    out[0] = (u8)hi; out[1] = (u8)lo; for (int i = 0; i < 6; i++) out[2 + i] = (u8)(bits >> (8 * i));
}
// mode 0 = DXT1 solid, 1 = DXT1 with cutout, 5 = DXT5
API int dxt_encode(const u8 *rgba, int w, int h, int mode, u8 *out) {
    u8 *o = out;
    for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4) { u8 px[16][4];
        for (int i = 0; i < 16; i++) { int sx = x + (i & 3), sy = y + (i >> 2); if (sx >= w) sx = w - 1; if (sy >= h) sy = h - 1; memcpy(px[i], rgba + ((size_t)sy * w + sx) * 4, 4); }
        if (mode == 5) { alpha_block(px, o); o += 8; } color_block(px, mode == 1, o); o += 8; }
    return (int)(o - out);
}
