// The figure of the window: threads of the fibration of Hopf, laid from four dimensions into our
// three. The same as in macos/App/Cloud.swift, written there for Metal. Nothing is stored: every
// thread and every particle finds its place from its number.
cbuffer U : register(b0) {
  float2 size, centre, limit, none; float4 eye;
  float unit, bloom, busy, on, bad, turn, wave, sweep, fade, loose, flash, rush, tilt, roll, thick;
  int threads, pieces, dust;
  // The button in the middle: radius, pointer on it, pressed, bright.
  float4 hub;
  // Two signs, how far it is from the first to the second, and the progress around the button or -1.
  float4 signs;
  // Something is going on, how much of the button there is, and the angle of the light around it.
  float4 rest;
};
static const float TAU = 6.2831853;
float hash(int i, int k) {
  uint n = uint(i) * 1973u + uint(k) * 9277u + 26699u;
  n = (n ^ 61u) ^ (n >> 16); n *= 9u; n ^= n >> 4; n *= 0x27d4eb2du; n ^= n >> 15;
  return float(n & 0xffffffu) / 16777216.0;
}

// the ground
float4 sheet(uint i : SV_VertexID) : SV_Position {
  return float4(float2(i & 1, i >> 1) * 4.0 - 1.0, 0.0, 1.0);
}
// Only light. The window below has the colour of the night itself.
float4 back(float4 at : SV_Position) : SV_Target {
  float2 q = (at.xy - centre) / unit;
  float r = length(q * float2(0.86, 1.0));
  float light = fade * ((0.050 + 0.055 * on + 0.03 * busy) * exp(-0.55 * r * r) + 0.030 * on * exp(-0.13 * r * r));
  float3 c = lerp(float3(0.42, 0.18, 1.0), float3(1.0, 0.36, 0.20), 0.45 * bad) * light;
  // Without the noise the steps of so dark a colour are visible.
  c += (hash(int(at.x) + 4096 * int(at.y), 3) - 0.5) / 255.0 * smoothstep(0.0, 0.004, light);
  return float4(max(c, 0.0), 0.0);
}

// the threads
struct Thread { float eta, phi, h; };
Thread pick(int k) {
  Thread t;
  t.eta = thick * bloom;
  t.phi = TAU * float(k) / float(threads) + 0.10 * turn;
  t.h = hash(k, 1);
  return t;
}
// Where on its thread the light is that runs along it.
float runner(Thread t) { return frac(t.h * 7.31 + 0.055 * wave * (0.8 + 0.5 * frac(t.h * 13.7))); }
float2 spin(float2 v, float a) { return float2(v.x * cos(a) - v.y * sin(a), v.x * sin(a) + v.y * cos(a)); }
// A place on a thread, as we see it: x to the right, y up, z to us.
float3 place(float eta, float phi, float psi) {
  float4 q = float4(cos(eta) * cos(psi + phi), cos(eta) * sin(psi + phi), sin(eta) * cos(psi), sin(eta) * sin(psi));
  // It turns slowly in the fourth dimension: the ring grows on one side and thins on the other.
  q.xw = spin(q.xw, 0.05 * bloom * sin(0.53 * turn));
  q.yw = spin(q.yw, 0.04 * bloom * sin(0.37 * turn + 1.0));
  float3 p = q.xyz / (1.0 - q.w);
  p /= sqrt(1.0 + 0.05 * dot(p, p));
  p.yz = spin(p.yz, -(tilt + 0.06 * sin(0.61 * turn) - 0.20 * eye.y * eye.z));
  p.xy = spin(p.xy, roll);
  p.xz = spin(p.xz, -0.24 * eye.x * eye.z);
  return p;
}
float2 screen(float3 p) { return centre + float2(p.x, -p.y) * (6.0 / (6.0 - p.z)) * unit; }
struct Lit { float v; float head; float3 colour; float soft; };
Lit shine(float3 p, float3 n, float3 along, float psi, Thread t, float2 at) {
  float front = smoothstep(-1.0, 1.0, p.z);
  float swing = 0.45 * sin(0.45 * turn);
  float3 s = normalize(float3(-0.55 + swing, 0.70, 0.60)), h = normalize(s + float3(0.0, 0.0, 1.0));
  float3 s2 = normalize(float3(0.80, -0.45 + swing, 0.35)), h2 = normalize(s2 + float3(0.0, 0.0, 1.0));
  float f = saturate(0.30 + 0.70 * dot(n, s)), f2 = saturate(0.20 + 0.80 * dot(n, s2));
  float a = dot(along, h), a2 = dot(along, h2);
  float sheen = pow(saturate(1.0 - a * a), 22.0) * f + 0.45 * pow(saturate(1.0 - a2 * a2), 30.0) * f2;
  float rim = pow(saturate(1.0 - abs(n.z)), 4.0);
  float v = (0.13 + 0.22 * f + 1.05 * sheen + 0.30 * rim) * lerp(0.17, 1.0, front);
  // Light runs along some of the threads, along more of them when there is more traffic.
  float level = max(on * (0.34 + 0.66 * rush), max(0.55 * busy, 0.05));
  float some = smoothstep(t.h - 0.10, t.h + 0.02, level) * (1.0 - bad);
  float d = frac(runner(t) - psi / TAU + 1.0);
  float tail = some * exp(-7.0 * d), head = some * exp(-60.0 * d) * step(d, 0.5);
  v += (0.62 * tail + 0.6 * head) * lerp(0.25, 1.0, front);
  float2 q = (at - centre) / unit;
  float ring = (length(q) - 0.3 - 2.3 * flash) / 0.24;
  v += 0.55 * exp(-ring * ring) * (1.0 - flash);
  float2 off = float2(q.x, -q.y) - eye.xy;
  v += 0.35 * eye.z * exp(-dot(off, off) / 0.10) * front;
  // The threads are drawn when the window opens, and torn while there is trouble.
  v *= smoothstep(0.0, 0.10, 1.35 * (1.0 - loose) - 0.30 * t.h - frac(psi / TAU + t.h));
  float gap = smoothstep(0.30, 0.42, abs(frac(2.0 * psi / TAU + 3.0 * t.h + 0.02 * wave) - 0.5) * 2.0);
  v *= lerp(1.0, gap, bad);
  float2 close = smoothstep(limit - 0.16 * unit, limit, at);
  v *= (1.0 - close.x) * (1.0 - close.y) * fade;
  float3 deep = lerp(float3(0.50, 0.10, 0.92), float3(0.22, 0.17, 0.98), 0.5 + 0.5 * n.x);
  float3 c = lerp(deep, float3(0.66, 0.50, 1.0), smoothstep(0.10, 0.65, v));
  c = lerp(c, float3(0.97, 0.94, 1.0), smoothstep(0.55, 1.15, v));
  c = lerp(c, float3(1.0, 0.52, 0.32), bad * step(0.45, t.h));
  Lit o;
  o.v = v; o.head = head; o.colour = c; o.soft = smoothstep(0.55, 2.1, abs(p.z - 0.45));
  return o;
}
struct Seen { float3 p, n, along, next; };
Seen look(Thread t, float psi) {
  float3 p = place(t.eta, t.phi, psi), a = place(t.eta, t.phi, psi + 0.012), b = place(t.eta, t.phi + 0.012, psi);
  Seen s;
  s.p = p; s.n = normalize(cross(b - p, a - p)); s.along = normalize(a - p); s.next = a;
  return s;
}
float4 spot(float2 a) { return float4(a.x / size.x * 2.0 - 1.0, 1.0 - a.y / size.y * 2.0, 0.0, 1.0); }

struct L { float4 at : SV_Position; float3 colour : A; float v : B; nointerpolation float wide : C; };
L strands(uint i : SV_VertexID, uint k : SV_InstanceID) {
  Thread t = pick(int(k));
  float psi = TAU * float(i / 2) / float(pieces);
  Seen s = look(t, psi);
  float2 a = screen(s.p), b = screen(s.next), d = normalize(b - a + 1e-5);
  Lit o = shine(s.p, s.n, s.along, psi, t, a);
  float one = unit / 118.0, wide = one * (0.36 + 0.42 * saturate(o.v) + 0.9 * o.soft);
  float side = (i & 1) ? 1.0 : -1.0;
  a += float2(-d.y, d.x) * side * (wide + 1.0);
  // In the thin ring all of them lie on each other, there each gives less.
  float much = 0.9 * lerp(0.30, 1.0, smoothstep(0.0, 0.5, bloom)) / (1.0 + 2.2 * o.soft);
  L l;
  l.at = spot(a); l.colour = o.colour * o.v * much; l.v = side * (wide + 1.0); l.wide = wide;
  return l;
}
float4 strand(L l) : SV_Target { return float4(l.colour * saturate(l.wide + 0.5 - abs(l.v)), 0.0); }

// the particles
struct V {
  float4 at : SV_Position; float2 corner : A; nointerpolation float3 colour : B;
  nointerpolation float wide : C; nointerpolation float glow : D; nointerpolation float whole : E;
};
V dots(uint c : SV_VertexID, uint i : SV_InstanceID) {
  // The first of each thread is the spark in front of its light, the others are dust that glitters.
  int each = dust + 1, m = int(i) % each;
  Thread t = pick(int(i) / each);
  float psi = m == 0 ? TAU * runner(t) : TAU * float(m) / float(dust) + 0.055 * wave + 5.0 * t.h;
  Seen s = look(t, psi);
  float2 a = screen(s.p);
  Lit o = shine(s.p, s.n, s.along, psi, t, a);
  float one = unit / 118.0;
  if (m == 0) { o.v *= smoothstep(0.02, 0.5, o.head); }
  else { o.head = 0.0; o.v *= 0.08 + 1.5 * pow(0.5 + 0.5 * sin(TAU * hash(int(i), 9) + (0.6 + hash(int(i), 10)) * wave), 12.0); }
  float wide = one * (0.9 + 1.0 * saturate(o.v) + 1.5 * o.head + 1.3 * o.soft);
  float much = lerp(0.45, 1.0, smoothstep(0.0, 0.5, bloom)) / (1.0 + 1.8 * o.soft);
  float least = max(wide, 1.3);
  V v;
  v.glow = 0.20 * o.head;
  v.wide = least;
  v.whole = least + 2.0 + (v.glow > 0.004 ? 16.0 * one : 0.0);
  v.colour = o.colour * o.v * much * (wide / least) * (wide / least);
  v.corner = float2(c & 1, c >> 1);
  v.at = spot(a + (v.corner - 0.5) * v.whole);
  if (o.v < 0.004) v.at = float4(-3.0, -3.0, 0.0, 1.0);
  return v;
}
float4 spark(V v) : SV_Target {
  float r = length(v.corner - 0.5) * v.whole, rest = 2.0 * r / v.whole;
  float light = saturate(0.5 * v.wide + 0.5 - r) + v.glow * (1.0 - rest) * (1.0 - rest) * step(rest, 1.0);
  return float4(v.colour * light, 0.0);
}

// the button
struct H { float4 at : SV_Position; float2 p : A; };
H disc(uint i : SV_VertexID) {
  H h;
  h.p = (float2(i & 1, i >> 1) * 2.0 - 1.0) * hub.x * 2.1;
  h.at = spot(centre + h.p);
  return h;
}
float seg(float2 p, float2 a, float2 b) {
  float2 pa = p - a, ba = b - a;
  return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba)));
}
// How far a point is from the lines of a sign, in radii of the button, y up.
float sign_(int kind, float2 q) {
  if (kind == 0) {
    // The button for power: a ring that is open at the top, and a line in the gap.
    float2 c = q - float2(0.0, -0.015);
    float angle = atan2(abs(c.x), c.y), open = 0.60, ring = 0.300;
    float arc = angle > open ? abs(length(c) - ring) : length(c - ring * float2(sign(c.x) * sin(open), cos(open)));
    return min(arc, seg(c, float2(0.0, 0.055), float2(0.0, 0.350)));
  }
  if (kind == 1) return min(seg(q, float2(-0.27, 0.0), float2(0.27, 0.0)), seg(q, float2(0.0, -0.27), float2(0.0, 0.27)));
  if (kind == 2) {
    float d = seg(q, float2(0.0, 0.30), float2(0.0, -0.10));
    d = min(d, min(seg(q, float2(-0.165, 0.065), float2(0.0, -0.10)), seg(q, float2(0.165, 0.065), float2(0.0, -0.10))));
    return min(d, seg(q, float2(-0.24, -0.27), float2(0.24, -0.27)));
  }
  if (kind == 3) return min(seg(q, float2(-0.26, -0.01), float2(-0.08, -0.19)), seg(q, float2(-0.08, -0.19), float2(0.27, 0.18)));
  return min(seg(q, float2(-0.19, -0.19), float2(0.19, 0.19)), seg(q, float2(-0.19, 0.19), float2(0.19, -0.19)));
}
float4 face(H h) : SV_Target {
  float size_ = 1.0 + 0.030 * hub.y - 0.050 * hub.z;
  float R = hub.x * size_ * (0.80 + 0.20 * rest.y), one = hub.x / 47.0, r = length(h.p);
  float2 q = float2(h.p.x, -h.p.y) / R;
  float there = rest.y * fade;
  float t = saturate(0.5 + 0.5 * h.p.y / R);
  float3 violet = lerp(float3(0.486, 0.227, 0.929), float3(1.0, 0.45, 0.24), 0.55 * bad);
  // The light around it, without an edge.
  float far = saturate(1.0 - (r - R) / (0.85 * R));
  float glow = (lerp(0.16, 0.42, hub.w) + 0.10 * hub.y) * far * far * far;
  float3 dark = lerp(lerp(float3(0.102, 0.059, 0.200), float3(0.047, 0.024, 0.094), t), lerp(float3(0.165, 0.090, 0.314), float3(0.086, 0.047, 0.173), t), hub.y);
  float3 full = lerp(lerp(float3(0.514, 0.267, 0.933), float3(0.353, 0.125, 0.706), t), lerp(float3(0.553, 0.314, 0.965), float3(0.400, 0.149, 0.800), t), hub.y);
  float3 c = lerp(dark, full, hub.w);
  // The edge is light at the top.
  float edge = saturate(0.6 * one + 0.5 - abs(r - R + 0.6 * one));
  c = lerp(c, lerp(float3(0.655, 0.545, 0.980), violet, t), edge * lerp(0.80, 0.35, t));
  // The signs turn into each other.
  float m = smoothstep(0.0, 1.0, signs.z), line_ = 0.0265;
  float soft = 1.0 / R;
  float a1 = (1.0 - m) * smoothstep(line_ + 0.5 * soft, line_ - 0.5 * soft, sign_(int(signs.x + 0.5), spin(q, 0.9 * m) * (1.0 + 0.6 * m)));
  float a2 = m * smoothstep(line_ + 0.5 * soft, line_ - 0.5 * soft, sign_(int(signs.y + 0.5), spin(q, -0.9 * (1.0 - m)) * (1.6 - 0.6 * m)));
  c = lerp(c, lerp(float3(0.929, 0.914, 0.996), float3(1.0, 1.0, 1.0), hub.w), saturate(a1 + a2));
  float cover = saturate(R - r + 0.5) * smoothstep(0.0, 0.35, rest.y);
  float3 light = violet * glow * there;
  // Around the button: a light that runs while something is going on, or how far it is.
  float ring = R + 6.0 * one, thin = saturate(1.05 * one + 0.5 - abs(r - ring));
  float turn_ = frac(atan2(q.x, q.y) / TAU + 1.0);
  float run = rest.x * pow(frac(turn_ - rest.z + 1.0), 3.0);
  float done = signs.w < 0.0 ? 0.0 : 0.16 + 0.84 * smoothstep(0.004, -0.004, turn_ - signs.w) * step(0.0005, signs.w);
  light += lerp(float3(0.655, 0.545, 0.980), float3(0.97, 0.94, 1.0), 0.5) * thin * max(run * (signs.w < 0.0 ? 1.0 : 0.25), done) * there;
  return float4(lerp(light, c * lerp(0.35, 1.0, fade), cover), cover);
}
