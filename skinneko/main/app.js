(() => {
'use strict';

// =====================================================================
//  SkinNeko — статическая витрина скинов и плащей NekoCraft
//  Ветки GitHub: online (Microsoft), offline (не-Microsoft), main (сайт)
// =====================================================================

const REPO = 'wyou25f/SkinNeko';
const RAW = 'https://raw.githubusercontent.com/' + REPO;
const USERS_KEY = 'skinneko_users_v2';
const SESSION_KEY = 'skinneko_session_v2';
const BRANCH_KEY = 'skinneko_branch';
const TOKEN_KEY = 'skinneko_gh_token';
const NEKO_REPO = 'wyou25f/NekoID';
const NEKO_API = 'https://api.github.com/repos/' + NEKO_REPO;
const NEKO_TOKEN_KEY = 'skinneko_neko_token';
const NEKO_PBKDF2_ITER = 150000;

const state = {
  branch: localStorage.getItem(BRANCH_KEY) === 'offline' ? 'offline' : 'online',
  tab: 'skins',
  catalogs: {},
  user: null,
  filter: ''
};

const $ = (id) => document.getElementById(id);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

function setMsg(el, text, kind) {
  if (!el) return;
  el.textContent = text || '';
  el.className = 'msg' + (kind ? ' ' + kind : '');
}

async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    try {
      const ta = document.createElement('textarea');
      ta.value = text;
      ta.style.position = 'fixed';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      const ok = document.execCommand('copy');
      ta.remove();
      return ok;
    } catch { return false; }
  }
}

function loadImage(src) {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = () => resolve(img);
    img.onerror = () => {
      if (!img.crossOrigin) { reject(new Error('Не удалось загрузить изображение')); return; }
      const fallback = new Image();
      fallback.onload = () => resolve(fallback);
      fallback.onerror = () => reject(new Error('Не удалось загрузить изображение'));
      fallback.src = src;
    };
    img.src = src;
  });
}

// =====================================================================
//  3D-рендер скинов (программный, на 2D canvas: работает везде)
// =====================================================================

function copyFlip(g, src, sx, sy, w, h, dx, dy, s) {
  g.save();
  g.translate((dx + w) * s, dy * s);
  g.scale(-1, 1);
  g.drawImage(src, sx * s, sy * s, w * s, h * s, 0, 0, w * s, h * s);
  g.restore();
}

/** Старый формат 64×32 дополняется до 64×64 зеркальными руками и ногами. */
function normalizeSkinImage(src) {
  if (src.width >= src.height) return src;
  const c = document.createElement('canvas');
  c.width = src.width;
  c.height = src.width;
  const g = c.getContext('2d');
  g.imageSmoothingEnabled = false;
  g.drawImage(src, 0, 0);
  const s = src.width / 64;
  copyFlip(g, c, 0, 16, 16, 16, 16, 48, s);
  copyFlip(g, c, 40, 16, 16, 16, 32, 48, s);
  return c;
}

function makeFace(pts, rect, n, overlay) {
  const k = 1 / 64;
  const [u, v, w, h] = rect;
  return {
    pts,
    uvs: [[u * k, v * k], [(u + w) * k, v * k], [(u + w) * k, (v + h) * k], [u * k, (v + h) * k]],
    n,
    overlay: !!overlay
  };
}

/** Коробка: TL, TR, BR, BL для каждой грани (вид снаружи). */
function makeBox(x0, x1, y0, y1, z0, z1, uv, grow, overlay) {
  const g = grow || 0;
  x0 -= g; x1 += g; y0 -= g; y1 += g; z0 -= g; z1 += g;
  return [
    makeFace([[x0, y1, z1], [x1, y1, z1], [x1, y0, z1], [x0, y0, z1]], uv.front, [0, 0, 1], overlay),
    makeFace([[x1, y1, z0], [x0, y1, z0], [x0, y0, z0], [x1, y0, z0]], uv.back, [0, 0, -1], overlay),
    makeFace([[x0, y1, z0], [x0, y1, z1], [x0, y0, z1], [x0, y0, z0]], uv.right, [-1, 0, 0], overlay),
    makeFace([[x1, y1, z1], [x1, y1, z0], [x1, y0, z0], [x1, y0, z1]], uv.left, [1, 0, 0], overlay),
    makeFace([[x0, y1, z0], [x1, y1, z0], [x1, y1, z1], [x0, y1, z1]], uv.top, [0, 1, 0], overlay),
    makeFace([[x0, y0, z1], [x1, y0, z1], [x1, y0, z0], [x0, y0, z0]], uv.bottom, [0, -1, 0], overlay)
  ];
}

function buildModel(slim) {
  const F = [];

  // Голова (8×8×8) + шляпа
  F.push(...makeBox(-4, 4, 24, 32, -4, 4, {
    top: [8, 0, 8, 8], bottom: [16, 0, 8, 8], right: [0, 8, 8, 8],
    front: [8, 8, 8, 8], left: [16, 8, 8, 8], back: [24, 8, 8, 8]
  }, 0, false));
  F.push(...makeBox(-4, 4, 24, 32, -4, 4, {
    top: [40, 0, 8, 8], bottom: [48, 0, 8, 8], right: [32, 8, 8, 8],
    front: [40, 8, 8, 8], left: [48, 8, 8, 8], back: [56, 8, 8, 8]
  }, 0.5, true));

  // Тело (8×12×4) + куртка
  F.push(...makeBox(-4, 4, 12, 24, -2, 2, {
    top: [20, 16, 8, 4], bottom: [28, 16, 8, 4], right: [16, 20, 4, 12],
    front: [20, 20, 8, 12], left: [28, 20, 4, 12], back: [32, 20, 8, 12]
  }, 0, false));
  F.push(...makeBox(-4, 4, 12, 24, -2, 2, {
    top: [20, 32, 8, 4], bottom: [28, 32, 8, 4], right: [16, 36, 4, 12],
    front: [20, 36, 8, 12], left: [28, 36, 4, 12], back: [32, 36, 8, 12]
  }, 0.25, true));

  // Правая рука (у левого края модели, -X)
  F.push(...makeBox(slim ? -7 : -8, -4, 12, 24, -2, 2, slim ? {
    top: [44, 16, 3, 4], bottom: [47, 16, 3, 4], right: [40, 20, 4, 12],
    front: [44, 20, 3, 12], left: [47, 20, 4, 12], back: [50, 20, 3, 12]
  } : {
    top: [44, 16, 4, 4], bottom: [48, 16, 4, 4], right: [40, 20, 4, 12],
    front: [44, 20, 4, 12], left: [48, 20, 4, 12], back: [52, 20, 4, 12]
  }, 0, false));
  F.push(...makeBox(slim ? -7 : -8, -4, 12, 24, -2, 2, slim ? {
    top: [44, 32, 3, 4], bottom: [47, 32, 3, 4], right: [40, 36, 4, 12],
    front: [44, 36, 3, 12], left: [47, 36, 4, 12], back: [50, 36, 3, 12]
  } : {
    top: [44, 32, 4, 4], bottom: [48, 32, 4, 4], right: [40, 36, 4, 12],
    front: [44, 36, 4, 12], left: [48, 36, 4, 12], back: [52, 36, 4, 12]
  }, 0.25, true));

  // Левая рука (+X)
  F.push(...makeBox(4, slim ? 7 : 8, 12, 24, -2, 2, slim ? {
    top: [36, 48, 3, 4], bottom: [39, 48, 3, 4], right: [32, 52, 4, 12],
    front: [36, 52, 3, 12], left: [39, 52, 4, 12], back: [42, 52, 3, 12]
  } : {
    top: [36, 48, 4, 4], bottom: [40, 48, 4, 4], right: [32, 52, 4, 12],
    front: [36, 52, 4, 12], left: [40, 52, 4, 12], back: [44, 52, 4, 12]
  }, 0, false));
  F.push(...makeBox(4, slim ? 7 : 8, 12, 24, -2, 2, slim ? {
    top: [52, 48, 3, 4], bottom: [55, 48, 3, 4], right: [48, 52, 4, 12],
    front: [52, 52, 3, 12], left: [55, 52, 4, 12], back: [58, 52, 3, 12]
  } : {
    top: [52, 48, 4, 4], bottom: [56, 48, 4, 4], right: [48, 52, 4, 12],
    front: [52, 52, 4, 12], left: [56, 52, 4, 12], back: [60, 52, 4, 12]
  }, 0.25, true));

  // Правая нога (-X) + штанина
  F.push(...makeBox(-4, 0, 0, 12, -2, 2, {
    top: [4, 16, 4, 4], bottom: [8, 16, 4, 4], right: [0, 20, 4, 12],
    front: [4, 20, 4, 12], left: [8, 20, 4, 12], back: [12, 20, 4, 12]
  }, 0, false));
  F.push(...makeBox(-4, 0, 0, 12, -2, 2, {
    top: [4, 32, 4, 4], bottom: [8, 32, 4, 4], right: [0, 36, 4, 12],
    front: [4, 36, 4, 12], left: [8, 36, 4, 12], back: [12, 36, 4, 12]
  }, 0.25, true));

  // Левая нога (+X) + штанина
  F.push(...makeBox(0, 4, 0, 12, -2, 2, {
    top: [20, 48, 4, 4], bottom: [24, 48, 4, 4], right: [16, 52, 4, 12],
    front: [20, 52, 4, 12], left: [24, 52, 4, 12], back: [28, 52, 4, 12]
  }, 0, false));
  F.push(...makeBox(0, 4, 0, 12, -2, 2, {
    top: [4, 48, 4, 4], bottom: [8, 48, 4, 4], right: [0, 52, 4, 12],
    front: [4, 52, 4, 12], left: [8, 52, 4, 12], back: [12, 52, 4, 12]
  }, 0.25, true));

  return F;
}

/**
 * Запасной программный 3D-рендер на 2D canvas (используется, только если WebGL/skinview3d недоступны).
 */
function mountSoftSkinView(canvas, opts = {}) {
  const ctx = canvas.getContext('2d');
  const homeYaw = opts.yaw ?? -0.48;
  const homePitch = opts.pitch ?? 0.1;
  let img = null;
  let faces = [];
  let yaw = homeYaw;
  let pitch = homePitch;
  let dragging = false;
  let lastX = 0, lastY = 0;
  let auto = !!opts.auto;
  let raf = 0, lastT = 0, dead = false;

  canvas.width = 520;
  canvas.height = 520;

  function resize() {
    const rect = canvas.getBoundingClientRect();
    if (!rect.width || !rect.height) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const cw = Math.max(120, Math.round(rect.width * dpr));
    const ch = Math.max(120, Math.round(rect.height * dpr));
    if (canvas.width !== cw || canvas.height !== ch) {
      canvas.width = cw;
      canvas.height = ch;
      render();
    }
  }

  function drawTri(p0, p1, p2, uv0, uv1, uv2, shade, overlay) {
    const tw = img.width, th = img.height;
    const t0 = [uv0[0] * tw, uv0[1] * th];
    const t1 = [uv1[0] * tw, uv1[1] * th];
    const t2 = [uv2[0] * tw, uv2[1] * th];
    const det = (t1[0] - t0[0]) * (t2[1] - t0[1]) - (t2[0] - t0[0]) * (t1[1] - t0[1]);
    if (Math.abs(det) < 1e-7) return;

    ctx.save();
    ctx.beginPath();
    ctx.moveTo(p0[0], p0[1]);
    ctx.lineTo(p1[0], p1[1]);
    ctx.lineTo(p2[0], p2[1]);
    ctx.closePath();
    ctx.clip();

    const a = ((p1[0] - p0[0]) * (t2[1] - t0[1]) - (p2[0] - p0[0]) * (t1[1] - t0[1])) / det;
    const b = ((p2[0] - p0[0]) * (t1[0] - t0[0]) - (p1[0] - p0[0]) * (t2[0] - t0[0])) / det;
    const c = p0[0] - a * t0[0] - b * t0[1];
    const d = ((p1[1] - p0[1]) * (t2[1] - t0[1]) - (p2[1] - p0[1]) * (t1[1] - t0[1])) / det;
    const e = ((p2[1] - p0[1]) * (t1[0] - t0[0]) - (p1[1] - p0[1]) * (t2[0] - t0[0])) / det;
    const f = p0[1] - d * t0[0] - e * t0[1];

    ctx.save();
    ctx.imageSmoothingEnabled = false;
    ctx.setTransform(a, d, b, e, c, f);
    ctx.drawImage(img, 0, 0);
    ctx.restore();

    if (!overlay && shade < 0.995) {
      ctx.fillStyle = 'rgba(22, 30, 44, ' + (1 - shade).toFixed(3) + ')';
      ctx.fill();
    }
    ctx.restore();
  }

  function render() {
    const W = canvas.width, H = canvas.height;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, W, H);
    if (!img) return;

    const cy = Math.cos(yaw), sy = Math.sin(yaw);
    const cp = Math.cos(pitch), sp = Math.sin(pitch);
    const f = H * 2.25, D = 90;
    const cx = W / 2, cyy = H * 0.5;

    // мягкая тень под моделью
    ctx.save();
    ctx.fillStyle = 'rgba(27, 39, 53, 0.10)';
    ctx.beginPath();
    ctx.ellipse(cx, cyy + H * 0.405, W * 0.2, H * 0.035, 0, 0, Math.PI * 2);
    ctx.fill();
    ctx.restore();

    const list = [];
    for (const fc of faces) {
      const p3 = fc.pts.map(([x, y, z]) => {
        const X = x, Y = y - 16, Z = z;
        const x1 = X * cy + Z * sy, z1 = -X * sy + Z * cy;
        const y2 = Y * cp - z1 * sp, z2 = Y * sp + z1 * cp;
        return [x1, y2, z2];
      });
      const n = fc.n;
      const nx1 = n[0] * cy + n[2] * sy, nz1 = -n[0] * sy + n[2] * cy;
      const ny2 = n[1] * cp - nz1 * sp, nz2 = n[1] * sp + nz1 * cp;

      let ax = 0, ay = 0, az = 0;
      for (const p of p3) { ax += p[0]; ay += p[1]; az += p[2]; }
      ax /= 4; ay /= 4; az /= 4;

      // отсечение нелицевых граней
      if (nx1 * (-ax) + ny2 * (-ay) + nz2 * (D - az) <= 0.001) continue;

      const proj = p3.map(([x, y, z]) => {
        const k = f / (D - z);
        return [cx + x * k, cyy - y * k];
      });
      const lit = Math.max(0, nx1 * (-0.32) + ny2 * 0.58 + nz2 * 0.75);
      const shade = fc.overlay ? 1 : 0.74 + 0.26 * lit;
      list.push({ fc, proj, depth: az, shade });
    }

    list.sort((p, q) => p.depth - q.depth);
    for (const item of list) {
      const { fc, proj, shade } = item;
      drawTri(proj[0], proj[1], proj[2], fc.uvs[0], fc.uvs[1], fc.uvs[2], shade, fc.overlay);
      drawTri(proj[0], proj[2], proj[3], fc.uvs[0], fc.uvs[2], fc.uvs[3], shade, fc.overlay);
    }
  }

  function loop(t) {
    raf = 0;
    if (dead || !canvas.isConnected) return;
    if (auto && !dragging && img) {
      if (!lastT) lastT = t;
      const dt = Math.min(50, t - lastT);
      lastT = t;
      yaw += dt * 0.0005;
      render();
    } else {
      lastT = 0;
    }
    raf = requestAnimationFrame(loop);
  }
  function ensureLoop() {
    if (!raf && !dead) raf = requestAnimationFrame(loop);
  }

  canvas.addEventListener('pointerdown', (e) => {
    if (!img) return;
    dragging = true;
    lastX = e.clientX;
    lastY = e.clientY;
    try { canvas.setPointerCapture(e.pointerId); } catch { /* ignored */ }
    e.preventDefault();
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const dx = e.clientX - lastX, dy = e.clientY - lastY;
    lastX = e.clientX; lastY = e.clientY;
    yaw += dx * 0.012;
    pitch = Math.max(-0.55, Math.min(0.75, pitch + dy * 0.008));
    render();
  });
  const endDrag = (e) => {
    dragging = false;
    try { canvas.releasePointerCapture(e.pointerId); } catch { /* ignored */ }
  };
  canvas.addEventListener('pointerup', endDrag);
  canvas.addEventListener('pointercancel', endDrag);
  canvas.addEventListener('dblclick', () => {
    yaw = homeYaw; pitch = homePitch; render();
  });

  const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(resize) : null;
  if (ro) ro.observe(canvas);
  else window.addEventListener('resize', resize);

  function setImage(image, slim) {
    if (dead) return;
    img = normalizeSkinImage(image);
    faces = buildModel(!!slim);
    render();
    ensureLoop();
  }
  function setAuto(value) {
    auto = !!value;
    if (auto) ensureLoop();
  }
  function clearView() {
    img = null;
    faces = [];
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, canvas.width, canvas.height);
  }
  function destroy() {
    dead = true;
    if (raf) cancelAnimationFrame(raf);
    raf = 0;
    if (ro) ro.disconnect();
    else window.removeEventListener('resize', resize);
  }

  ensureLoop();
  return { setImage, setAuto, clearView, destroy, render };
}

// =====================================================================
//  3D-просмотрщик скинов на skinview3d (WebGL: перспектива, FXAA, анимация)
//  Публичный API тот же: mountSkinView(canvas, { auto, yaw, zoom, bg })
// =====================================================================

const SKIN_BG = '#edf2f4';
let skinWebGLProbe = null;

function skinWebGLReady() {
  if (skinWebGLProbe !== null) return skinWebGLProbe;
  try {
    skinWebGLProbe = !!(window.skinview3d && typeof window.skinview3d.SkinViewer === 'function' &&
      document.createElement('canvas').getContext('webgl'));
  } catch { skinWebGLProbe = false; }
  return skinWebGLProbe;
}

function mountWebGLSkinView(canvas, opts = {}) {
  const sv = window.skinview3d;
  const viewer = new sv.SkinViewer({
    canvas,
    width: 300,
    height: 340,
    zoom: opts.zoom ?? 0.84,
    fov: 45,
    background: opts.bg || SKIN_BG,
    preserveDrawingBuffer: true,
    renderPaused: true
  });
  const initialYaw = opts.yaw ?? -0.55;
  viewer.autoRotateSpeed = 0.55;
  viewer.playerWrapper.rotation.y = initialYaw;
  if (viewer.controls) {
    viewer.controls.enableZoom = false;
    viewer.controls.enablePan = false;
  }

  const st = { auto: !!opts.auto, hover: false, drag: false, dead: false };
  let kickLeft = 0, kickRaf = 0;

  function active() { return st.auto || st.hover || st.drag; }
  function cancelKick() {
    if (kickRaf) cancelAnimationFrame(kickRaf);
    kickRaf = 0; kickLeft = 0;
  }
  function syncLoop() {
    if (st.dead) return;
    if (active()) {
      cancelKick();
      viewer.autoRotate = true;
      viewer.autoRotateSpeed = st.auto ? 0.55 : 0.8;
      if (viewer.renderPaused) viewer.renderPaused = false;
    } else {
      viewer.autoRotate = false;
      if (!viewer.renderPaused) viewer.renderPaused = true;
    }
  }
  function kick(frames) {
    if (st.dead) return;
    try { viewer.animation = new sv.IdleAnimation(); } catch { /* ignored */ }
    if (active()) { viewer.autoRotate = true; if (viewer.renderPaused) viewer.renderPaused = false; return; }
    viewer.autoRotate = false;
    if (viewer.renderPaused) viewer.renderPaused = false;
    kickLeft = Math.max(kickLeft, frames || 2);
    if (!kickRaf) {
      const step = () => {
        kickRaf = 0;
        if (st.dead) return;
        if (active()) { kickLeft = 0; return; }
        kickLeft--;
        if (kickLeft <= 0) {
          viewer.autoRotate = false;
          viewer.renderPaused = true;
          return;
        }
        kickRaf = requestAnimationFrame(step);
      };
      kickRaf = requestAnimationFrame(step);
    }
  }

  function resize() {
    if (st.dead) return;
    const r = canvas.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) return;
    const pr = Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(120, Math.round(r.width));
    const h = Math.max(120, Math.round(r.height));
    if (viewer.width !== w || viewer.height !== h || viewer.pixelRatio !== pr) {
      viewer.pixelRatio = pr;
      viewer.width = w;
      viewer.height = h;
      // skinview3d выставляет inline-размеры в px — возвращаем растяжение по CSS
      canvas.style.width = '100%';
      canvas.style.height = '100%';
      if (active()) syncLoop(); else kick(2);
    }
  }

  const onEnter = () => { st.hover = true; syncLoop(); };
  const onLeave = () => { st.hover = false; syncLoop(); };
  const onStart = () => { st.drag = true; syncLoop(); };
  const onEnd = () => { st.drag = false; syncLoop(); };
  if (opts.hover !== false) canvas.addEventListener('pointerenter', onEnter);
  if (opts.hover !== false) canvas.addEventListener('pointerleave', onLeave);
  try {
    viewer.controls.addEventListener('start', onStart);
    viewer.controls.addEventListener('end', onEnd);
  } catch { /* ignored */ }

  const onDbl = () => {
    try {
      viewer.resetCameraPose();
      viewer.playerWrapper.rotation.y = initialYaw;
      kick(2);
    } catch { /* ignored */ }
  };
  canvas.addEventListener('dblclick', onDbl);

  function setImage(image, slim) {
    if (st.dead || !image) return Promise.resolve();
    try {
      viewer.resetCape();
      const p = viewer.loadSkin(image, { model: slim ? 'slim' : 'default' });
      if (p && typeof p.then === 'function') {
        return p.then(() => { kick(3); }).catch(() => { kick(2); });
      }
      kick(3);
    } catch { kick(2); }
    return Promise.resolve();
  }
  function setCape(image) {
    if (st.dead || !image) return Promise.resolve();
    try {
      const p = viewer.loadCape(image, { backEquipment: 'cape' });
      if (p && typeof p.then === 'function') {
        return p.then(() => { kick(3); }).catch(() => { kick(2); });
      }
      kick(3);
    } catch { kick(2); }
    return Promise.resolve();
  }
  function resetCape() {
    if (st.dead) return;
    try { viewer.resetCape(); kick(2); } catch { /* ignored */ }
  }
  function setYaw(y) {
    if (st.dead) return;
    try { viewer.playerWrapper.rotation.y = y; kick(2); } catch { /* ignored */ }
  }
  function setAuto(value) {
    st.auto = !!value;
    syncLoop();
  }
  function clearView() {
    try { viewer.resetSkin(); } catch { /* ignored */ }
    kick(2);
  }
  function render() { kick(2); }
  function destroy() {
    if (st.dead) return;
    st.dead = true;
    cancelKick();
    canvas.removeEventListener('pointerenter', onEnter);
    canvas.removeEventListener('pointerleave', onLeave);
    canvas.removeEventListener('dblclick', onDbl);
    try {
      viewer.controls.removeEventListener('start', onStart);
      viewer.controls.removeEventListener('end', onEnd);
    } catch { /* ignored */ }
    if (ro) ro.disconnect();
    try { viewer.dispose(); } catch { /* ignored */ }
  }

  const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(resize) : null;
  if (ro) ro.observe(canvas);
  else window.addEventListener('resize', resize);

  resize();
  if (st.auto) syncLoop(); else kick(2);

  return { setImage, setCape, resetCape, setYaw, setAuto, clearView, destroy, render };
}

function mountSkinView(canvas, opts = {}) {
  if (skinWebGLReady()) {
    try { return mountWebGLSkinView(canvas, opts); }
    catch (err) {
      try { console.warn('SkinNeko WebGL 3D недоступен, включаю запасной рендер:', err); } catch { /* ignored */ }
      skinWebGLProbe = false;
    }
  }
  return mountSoftSkinView(canvas, opts);
}

// Общий WebGL-рендер для статичных превью в каталоге (один контекст на все карточки)
const skinThumbs = { viewer: null, queue: Promise.resolve() };

// Манекен для 3D-показа плащей (классическая раскладка 64×64, спокойные тона)
let mannequinPromise = null;
function getMannequinImage() {
  if (mannequinPromise) return mannequinPromise;
  mannequinPromise = new Promise((resolve) => {
    const c = document.createElement('canvas');
    c.width = 64; c.height = 64;
    const g = c.getContext('2d');
    const rect = (x, y, w, h, color) => { g.fillStyle = color; g.fillRect(x, y, w, h); };
    rect(0, 0, 32, 16, '#eef3f7');   // голова
    rect(16, 16, 24, 16, '#d5e0ea'); // корпус
    rect(40, 16, 16, 16, '#d5e0ea'); // правая рука
    rect(32, 48, 16, 16, '#d5e0ea'); // левая рука
    rect(0, 16, 16, 16, '#bccad9');  // правая нога
    rect(16, 48, 16, 16, '#bccad9'); // левая нога
    // лёгкие тени, чтобы манекен не был плоским пятном
    g.fillStyle = 'rgba(92, 112, 134, .16)';
    g.fillRect(0, 15, 32, 1);
    g.fillRect(0, 31, 16, 1);
    g.fillRect(40, 31, 16, 1);
    g.fillRect(16, 63, 16, 1);
    g.fillRect(32, 63, 16, 1);
    const img = new Image();
    img.onload = () => resolve(img);
    img.onerror = () => resolve(img);
    img.src = c.toDataURL('image/png');
  });
  return mannequinPromise;
}

function renderThumbOnViewer(canvas, yaw, setup) {
  if (!skinWebGLReady()) return Promise.resolve();
  const sv = window.skinview3d;
  skinThumbs.queue = skinThumbs.queue.then(async () => {
    if (!canvas.isConnected) return;
    if (!skinThumbs.viewer) {
      const c = document.createElement('canvas');
      const v = new sv.SkinViewer({
        canvas: c,
        width: 320,
        height: 360,
        zoom: 0.84,
        fov: 45,
        background: SKIN_BG,
        preserveDrawingBuffer: true,
        renderPaused: true
      });
      if (v.controls) v.controls.enabled = false;
      v.autoRotate = false;
      skinThumbs.viewer = v;
    }
    const v = skinThumbs.viewer;
    const r = canvas.getBoundingClientRect();
    const cssW = Math.max(140, Math.round(r.width || 300));
    const cssH = Math.max(140, Math.round(r.height || 360));
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    v.pixelRatio = dpr;
    v.width = cssW;
    v.height = cssH;
    v.playerWrapper.rotation.set(0, yaw, 0);
    v.playerObject.position.set(0, 0, 0);
    v.playerObject.rotation.set(0, 0, 0);
    try { v.animation = new sv.IdleAnimation(); } catch { /* ignored */ }
    v.renderPaused = false;
    await setup(v, sv);
    await new Promise((res) => requestAnimationFrame(() => requestAnimationFrame(res)));
    v.renderPaused = true;
    if (!canvas.isConnected) return;
    const bw = v.canvas.width, bh = v.canvas.height;
    if (!bw || !bh) return;
    canvas.width = bw;
    canvas.height = bh;
    const g = canvas.getContext('2d');
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.clearRect(0, 0, bw, bh);
    g.imageSmoothingEnabled = true;
    g.drawImage(v.canvas, 0, 0);
  }).catch(() => {});
  return skinThumbs.queue;
}

function renderSkinThumb(canvas, image, slim, opts = {}) {
  if (!skinWebGLReady() || !image) return Promise.resolve();
  return renderThumbOnViewer(canvas, opts.yaw ?? -0.55, async (v, sv) => {
    try { v.resetCape(); } catch { /* ignored */ }
    await v.loadSkin(image, { model: slim ? 'slim' : 'default' });
  });
}

// Плащ показываем на манекене со спины — так видно, как он выглядит в игре
const CAPE_BACK_YAW = Math.PI - 0.42;
function renderCapeThumb(canvas, capeImage, opts = {}) {
  if (!skinWebGLReady() || !capeImage) return Promise.resolve();
  return renderThumbOnViewer(canvas, opts.yaw ?? CAPE_BACK_YAW, async (v) => {
    const mannequin = await getMannequinImage();
    await v.loadSkin(mannequin, { model: 'default' });
    await v.loadCape(capeImage, { backEquipment: 'cape' });
  });
}

// Один общий «живой» 3D-просмотрщик для карточек при наведении (без утечки WebGL-контекстов)
const skinHover = { view: null, canvas: null, host: null, token: 0 };

function startCardHover(preview, url, slim, isCape) {
  if (!skinWebGLReady()) return;
  if (!skinHover.view) {
    const c = document.createElement('canvas');
    c.className = 'live-view';
    skinHover.canvas = c;
    skinHover.view = mountSkinView(c, { yaw: isCape ? CAPE_BACK_YAW : -0.55, auto: false, hover: false, bg: SKIN_BG, zoom: 0.84 });
  }
  if (skinHover.host && skinHover.host !== preview) stopCardHover(skinHover.host);
  skinHover.host = preview;
  preview.appendChild(skinHover.canvas);
  skinHover.view.setAuto(true);
  const view = skinHover.view;
  if (view.setYaw) view.setYaw(isCape ? CAPE_BACK_YAW : -0.55);
  const token = ++skinHover.token;
  loadImage(url).then(async (img) => {
    if (token !== skinHover.token || skinHover.view !== view) return;
    if (isCape) {
      const mannequin = await getMannequinImage();
      if (token !== skinHover.token) return;
      if (view.resetCape) view.resetCape();
      await view.setImage(mannequin, false);
      if (token !== skinHover.token) return;
      if (view.setCape) view.setCape(img);
    } else {
      if (view.resetCape) view.resetCape();
      view.setImage(img, slim);
    }
  }).catch(() => {});
}

function stopCardHover(preview) {
  if (skinHover.host !== preview) return;
  skinHover.token++;
  if (skinHover.canvas && skinHover.canvas.parentNode === preview) preview.removeChild(skinHover.canvas);
  skinHover.host = null;
  if (skinHover.view) skinHover.view.setAuto(false);
}

// =====================================================================
//  NekoID: аккаунты витрины (localStorage + приватный репозиторий wyou25f/NekoID)
// =====================================================================

let nekoMemoryToken = '';
const hooks = { queuePublish: null, onUserChanged: null };
let cabFlash = '';

function loadUsers() {
  try { return JSON.parse(localStorage.getItem(USERS_KEY) || '{}') || {}; } catch { return {}; }
}
function saveUsers(users) { localStorage.setItem(USERS_KEY, JSON.stringify(users)); }
function saveUserRecord(id, record) { const users = loadUsers(); users[id] = record; saveUsers(users); }

function getSyncToken() { return (nekoMemoryToken || localStorage.getItem(NEKO_TOKEN_KEY) || '').trim(); }
function setSyncToken(token, remember) {
  token = String(token || '').trim();
  if (token && remember) {
    localStorage.setItem(NEKO_TOKEN_KEY, token);
    nekoMemoryToken = '';
  } else {
    localStorage.removeItem(NEKO_TOKEN_KEY);
    nekoMemoryToken = token;
  }
}

async function hashPassword(salt, password) {
  const data = new TextEncoder().encode(salt + ':' + password);
  if (window.crypto && crypto.subtle) {
    const buf = await crypto.subtle.digest('SHA-256', data);
    return Array.from(new Uint8Array(buf)).map((b) => b.toString(16).padStart(2, '0')).join('');
  }
  let h = 5381;
  for (const b of data) h = ((h << 5) + h + b) >>> 0;
  return 'djb2-' + h.toString(16);
}
async function pbkdf2Hash(salt, password, iterations) {
  if (!(window.crypto && crypto.subtle && crypto.subtle.importKey && crypto.subtle.deriveBits)) return null;
  try {
    const enc = new TextEncoder();
    const key = await crypto.subtle.importKey('raw', enc.encode(password), 'PBKDF2', false, ['deriveBits']);
    const bits = await crypto.subtle.deriveBits(
      { name: 'PBKDF2', salt: enc.encode(salt), iterations, hash: 'SHA-256' }, key, 256);
    return Array.from(new Uint8Array(bits)).map((b) => b.toString(16).padStart(2, '0')).join('');
  } catch { return null; }
}
async function makePasswordRecord(password) {
  const salt = randomSalt();
  const hash = await pbkdf2Hash(salt, password, NEKO_PBKDF2_ITER);
  if (hash) return { alg: 'PBKDF2-SHA256', iterations: NEKO_PBKDF2_ITER, salt, hash };
  const fallback = await hashPassword(salt, password);
  return { alg: 'SHA-256', salt, hash: fallback };
}
async function verifyPassword(rec, password) {
  if (!rec) return false;
  if (rec.alg === 'PBKDF2-SHA256' && rec.iterations) {
    const h = await pbkdf2Hash(rec.salt, password, rec.iterations);
    return !!h && h === rec.hash;
  }
  const legacy = await hashPassword(rec.salt, password);
  return legacy === rec.hash;
}
function randomSalt() {
  const arr = new Uint8Array(16);
  if (window.crypto && crypto.getRandomValues) crypto.getRandomValues(arr);
  else for (let i = 0; i < arr.length; i++) arr[i] = Math.floor(Math.random() * 256);
  return Array.from(arr).map((b) => b.toString(16).padStart(2, '0')).join('');
}

function nekoRemoteError(status, what) {
  if (status === 401) return 'GitHub не принял токен (401) при ' + what + ' NekoID. Проверьте, что токен скопирован полностью и не истёк.';
  if (status === 403) return 'Нет доступа к приватному репозиторию wyou25f/NekoID (403) при ' + what + '. Нужен fine-grained PAT с правом Contents: Read and write на wyou25f/NekoID.';
  if (status === 404) return 'Приватный репозиторий wyou25f/NekoID не найден (404) при ' + what + '. Проверьте, что токену выдан доступ к этому репозиторию.';
  if (status === 409) return 'Конфликт версий accounts.json (409) при ' + what + ' — повторите ещё раз.';
  if (status === 422) return 'GitHub отклонил запрос (422) при ' + what + ' NekoID.';
  return 'GitHub ответил ошибкой ' + status + ' при ' + what + ' NekoID.';
}

async function nekoRemoteFetch(token) {
  let res;
  try {
    res = await fetch(NEKO_API + '/contents/accounts.json?t=' + Date.now(), {
      headers: { Accept: 'application/vnd.github+json', Authorization: 'Bearer ' + token, 'X-GitHub-Api-Version': '2022-11-28' },
      cache: 'no-store'
    });
  } catch { throw new Error('Нет связи с GitHub API. Проверьте интернет и повторите.'); }
  if (res.status === 404) return { sha: null, store: { schema: 1, accounts: {} } };
  if (!res.ok) throw new Error(nekoRemoteError(res.status, 'чтении'));
  const json = await res.json();
  let store;
  try { store = JSON.parse(fromB64Utf8(json.content)) || {}; } catch { throw new Error('accounts.json в приватном репозитории повреждён.'); }
  if (!store.accounts || typeof store.accounts !== 'object') store.accounts = {};
  return { sha: json.sha, store };
}

function publicNekoRecord(rec) {
  const out = {
    id: rec.id, nick: rec.nick || '', mode: rec.mode === 'offline' ? 'offline' : 'online',
    alg: rec.alg || 'SHA-256', salt: rec.salt, hash: rec.hash,
    createdAt: rec.createdAt || new Date().toISOString(), updatedAt: new Date().toISOString()
  };
  if (rec.iterations) out.iterations = rec.iterations;
  return out;
}

async function nekoRemoteSave(token, store, sha, message) {
  store.schema = 1;
  store.updatedUtc = new Date().toISOString();
  const body = { message, content: toB64Utf8(JSON.stringify(store, null, 2) + '\n'), branch: 'main' };
  if (sha) body.sha = sha;
  let res;
  try {
    res = await fetch(NEKO_API + '/contents/accounts.json', {
      method: 'PUT',
      headers: {
        Accept: 'application/vnd.github+json', Authorization: 'Bearer ' + token,
        'X-GitHub-Api-Version': '2022-11-28', 'Content-Type': 'application/json'
      },
      body: JSON.stringify(body)
    });
  } catch { throw new Error('Нет связи с GitHub API. Проверьте интернет и повторите.'); }
  if (!res.ok) throw new Error(nekoRemoteError(res.status, 'сохранении'));
  return res.json();
}

function mergeRemoteProfile(id, remote) {
  const users = loadUsers();
  const old = users[id] || { cabinet: { skins: [], capes: [] } };
  const rec = {
    ...old,
    id,
    nick: remote.nick || '',
    mode: remote.mode === 'offline' ? 'offline' : 'online',
    alg: remote.alg, salt: remote.salt, hash: remote.hash,
    createdAt: remote.createdAt || old.createdAt || new Date().toISOString(),
    updatedAt: remote.updatedAt || new Date().toISOString()
  };
  if (remote.iterations) rec.iterations = remote.iterations;
  saveUserRecord(id, rec);
  return rec;
}
function currentUser() {
  const id = localStorage.getItem(SESSION_KEY);
  if (!id) return null;
  const rec = loadUsers()[id];
  return rec ? { id, ...rec } : null;
}
function branchForMode(mode) { return mode === 'offline' ? 'offline' : 'online'; }
function modeLabel(mode) { return mode === 'offline' ? 'Офлайн · не-Microsoft' : 'Онлайн · Microsoft'; }
function isValidNekoId(id) { return /^[A-Za-z0-9_]{3,16}$/.test(id); }
function isValidNick(nick) { return /^[A-Za-z0-9_]{3,16}$/.test(nick); }
function cslUrlFor(user) {
  const nick = String(user && user.nick || '').trim();
  if (!nick) return '';
  return RAW + '/' + branchForMode(user.mode) + '/csl/' + encodeURIComponent(nick) + '.json';
}

function flushUser() {
  state.user = currentUser();
  if (state.user) {
    state.branch = branchForMode(state.user.mode);
    localStorage.setItem(BRANCH_KEY, state.branch);
  }
  if (hooks.onUserChanged) hooks.onUserChanged();
  renderAuthZone();
  renderCabinet();
}

function renderAuthZone() {
  const zone = $('authZone');
  const u = state.user;
  if (u) {
    zone.innerHTML =
      '<span class="pill"><span class="dot' + (u.mode === 'offline' ? ' off' : '') + '"></span>NekoID: <b>' + esc(u.id) + '</b></span>' +
      '<a class="btn ghost sm" href="#neko">Кабинет</a>' +
      '<button type="button" class="btn ghost sm" id="zoneLogout">Выйти</button>';
    $('zoneLogout').onclick = () => {
      localStorage.removeItem(SESSION_KEY);
      flushUser();
    };
  } else {
    zone.innerHTML =
      '<button type="button" class="btn ghost sm" id="zoneLogin">Войти</button>' +
      '<button type="button" class="btn primary sm" id="zoneRegister">Регистрация</button>';
    $('zoneLogin').onclick = () => openAuth('login');
    $('zoneRegister').onclick = () => openAuth('register');
  }
}

function openAuth(mode) {
  const register = mode === 'register';
  $('authTitle').textContent = register ? 'Регистрация NekoID' : 'Вход по NekoID';
  $('authSubtitle').textContent = register
    ? 'NekoID — профиль витрины SkinNeko. Хранится локально в браузере или в приватном репозитории wyou25f/NekoID (если указать токен).'
    : 'Введите NekoID и пароль. С токеном приватного репозитория аккаунт найдётся с любого устройства.';
  const tokenField = $('nekoToken');
  if (tokenField) {
    tokenField.value = '';
    tokenField.placeholder = getSyncToken() ? 'токен сохранён — введите новый, чтобы заменить' : 'github_pat_…';
    $('nekoRememberToken').checked = !!localStorage.getItem(NEKO_TOKEN_KEY);
  }
  $('loginPanel').classList.toggle('hidden', register);
  $('registerPanel').classList.toggle('hidden', !register);
  $('tabLogin').classList.toggle('on', !register);
  $('tabRegister').classList.toggle('on', register);
  setMsg($('loginMsg'), '');
  setMsg($('regMsg'), '');
  const dlg = $('authDialog');
  if (typeof dlg.showModal === 'function') {
    if (!dlg.open) dlg.showModal();
  } else {
    dlg.setAttribute('open', '');
  }
  setTimeout(() => { (register ? $('regId') : $('loginId')).focus(); }, 30);
}

function closeAuth() {
  const dlg = $('authDialog');
  if (typeof dlg.close === 'function') { if (dlg.open) dlg.close(); }
  else dlg.removeAttribute('open');
}

function initAuthDialog() {
  $('authClose').onclick = closeAuth;
  $('tabLogin').onclick = () => openAuth('login');
  $('tabRegister').onclick = () => openAuth('register');
  $('toRegister').onclick = (e) => { e.preventDefault(); openAuth('register'); };
  $('toLogin').onclick = (e) => { e.preventDefault(); openAuth('login'); };
  $('authDialog').addEventListener('click', (e) => {
    if (e.target === $('authDialog')) closeAuth();
  });

  $('loginPanel').addEventListener('submit', async (e) => {
    e.preventDefault();
    const msg = $('loginMsg');
    const id = $('loginId').value.trim();
    const pass = $('loginPass').value;
    if (!id) { setMsg(msg, 'Введите NekoID.', 'err'); return; }
    if (!pass) { setMsg(msg, 'Введите пароль.', 'err'); return; }
    const tokenField = $('nekoToken');
    const token = tokenField ? (tokenField.value.trim() || getSyncToken()) : '';
    if (tokenField && tokenField.value.trim()) setSyncToken(token, $('nekoRememberToken').checked);
    const btn = $('loginBtn');
    btn.disabled = true;
    try {
      let rec = null;
      if (token) {
        setMsg(msg, 'Проверяем NekoID в приватном репозитории wyou25f/NekoID…', '');
        const remote = await nekoRemoteFetch(token);
        if (remote.store.accounts[id]) rec = remote.store.accounts[id];
      }
      if (!rec) rec = loadUsers()[id] || null;
      if (!rec) {
        setMsg(msg, token
          ? 'NekoID не найден ни в приватном репозитории, ни в этом браузере. Зарегистрируйтесь.'
          : 'NekoID не найден в этом браузере. Зарегистрируйтесь или укажите токен приватного репозитория.', 'err');
        return;
      }
      if (!(await verifyPassword(rec, pass))) { setMsg(msg, 'Неверный пароль.', 'err'); return; }
      if (rec.alg) mergeRemoteProfile(id, rec);
      localStorage.setItem(SESSION_KEY, id);
      $('loginPass').value = '';
      cabFlash = token ? 'Вход выполнен, профиль синхронизирован с приватным репозиторием wyou25f/NekoID.' : '';
      closeAuth();
      flushUser();
    } catch (err) {
      setMsg(msg, (err && err.message) || 'Не удалось войти.', 'err');
    } finally {
      btn.disabled = false;
    }
  });

  $('registerPanel').addEventListener('submit', async (e) => {
    e.preventDefault();
    const msg = $('regMsg');
    const id = $('regId').value.trim();
    const pass = $('regPass').value;
    const pass2 = $('regPass2').value;
    const mode = $('regMode').value === 'online' ? 'online' : 'offline';
    const nick = $('regNick').value.trim();
    if (!isValidNekoId(id)) { setMsg(msg, 'NekoID: 3–16 символов — латиница, цифры и подчёркивание.', 'err'); return; }
    if (pass.length < 6) { setMsg(msg, 'Пароль должен быть не короче 6 символов.', 'err'); return; }
    if (pass !== pass2) { setMsg(msg, 'Пароли не совпадают.', 'err'); return; }
    if (nick && !isValidNick(nick)) { setMsg(msg, 'Ник Minecraft: 3–16 символов — латиница, цифры и подчёркивание.', 'err'); return; }
    const tokenField = $('nekoToken');
    const token = tokenField ? (tokenField.value.trim() || getSyncToken()) : '';
    if (tokenField && tokenField.value.trim()) setSyncToken(token, $('nekoRememberToken').checked);
    const btn = $('regBtn');
    btn.disabled = true;
    try {
      let remote = null;
      if (token) {
        setMsg(msg, 'Проверяем, свободен ли NekoID в приватном репозитории…', '');
        remote = await nekoRemoteFetch(token);
        if (remote.store.accounts[id]) {
          setMsg(msg, 'Этот NekoID уже занят в приватном репозитории — выберите другой или войдите.', 'err');
          return;
        }
      }
      const users = loadUsers();
      if (users[id]) { setMsg(msg, 'Этот NekoID уже занят в этом браузере.', 'err'); return; }
      setMsg(msg, 'Считаем PBKDF2-хэш пароля…', '');
      const pwd = await makePasswordRecord(pass);
      const now = new Date().toISOString();
      const rec = { id, nick, mode, ...pwd, createdAt: now, updatedAt: now, cabinet: { skins: [], capes: [] } };
      if (token) {
        setMsg(msg, 'Сохраняем NekoID в приватный репозиторий wyou25f/NekoID…', '');
        remote.store.accounts[id] = publicNekoRecord(rec);
        await nekoRemoteSave(token, remote.store, remote.sha, 'NekoID: регистрация ' + id);
      }
      users[id] = rec;
      saveUsers(users);
      localStorage.setItem(SESSION_KEY, id);
      $('regId').value = '';
      $('regPass').value = '';
      $('regPass2').value = '';
      $('regNick').value = '';
      cabFlash = token
        ? 'NekoID создан и сохранён в приватном репозитории wyou25f/NekoID (пароль — только PBKDF2-хэш).'
        : 'NekoID создан локально в этом браузере. Чтобы хранить его в приватном репозитории, укажите токен в кабинете.';
      closeAuth();
      state.branch = branchForMode(mode);
      localStorage.setItem(BRANCH_KEY, state.branch);
      flushUser();
    } catch (err) {
      setMsg(msg, (err && err.message) || 'Не удалось создать NekoID.', 'err');
    } finally {
      btn.disabled = false;
    }
  });
}

function renderCabinet() {
  const host = $('cabinetArea');
  const u = state.user;
  const actions = $('nekoHeadActions');
  actions.innerHTML = '';
  if (!u) {
    host.innerHTML =
      '<div class="neko-grid">' +
        '<div class="card way">' +
          '<div class="ic">N</div>' +
          '<h3>Вход по NekoID</h3>' +
          '<p>Уже есть NekoID? Войдите по логину и паролю — кабинет с вашими скинами и плащами откроется сразу.</p>' +
          '<button type="button" class="btn primary" id="nekoLoginBtn">Войти по NekoID</button>' +
        '</div>' +
        '<div class="card way">' +
          '<div class="ic">+</div>' +
          '<h3>Регистрация</h3>' +
          '<p>Создайте NekoID за минуту: логин, пароль, режим «Онлайн/Microsoft» или «Офлайн/не-Microsoft» и ник Minecraft.</p>' +
          '<button type="button" class="btn soft" id="nekoRegisterBtn">Создать NekoID</button>' +
        '</div>' +
        '<div class="card way">' +
          '<div class="ic">3</div>' +
          '<h3>Зачем это всё</h3>' +
          '<p>NekoID хранит ваши работы в кабинете и подписывает публикации в каталоге. В лаунчере NekoCraft тот же NekoID умеет входить тремя способами: пароль, GitHub и Microsoft.</p>' +
          '<button type="button" class="btn ghost" id="nekoLookupBtn">Найти скин по нику</button>' +
        '</div>' +
      '</div>' +
      '<div class="note" style="margin-top:16px">NekoID на сайте — профиль витрины: логин, пароль (только PBKDF2-хэш с солью) и файлы кабинета хранятся в этом браузере. Если указать GitHub-токен в окне входа, аккаунт сохранится в <b>приватном репозитории</b> <a href="https://github.com/wyou25f/NekoID" target="_blank" rel="noopener">wyou25f/NekoID</a> — оттуда NekoID можно найти с любого устройства. Публикация скинов в ветки <code>online</code>/<code>offline</code> идёт через GitHub API с вашим токеном.</div>';
    $('nekoLoginBtn').onclick = () => openAuth('login');
    $('nekoRegisterBtn').onclick = () => openAuth('register');
    $('nekoLookupBtn').onclick = () => { const el = $('lookup'); if (el) el.scrollIntoView({ behavior: 'smooth' }); };
    return;
  }

  const skins = (u.cabinet && u.cabinet.skins) || [];
  const capes = (u.cabinet && u.cabinet.capes) || [];
  const csl = cslUrlFor(u);
  const syncOn = !!getSyncToken();
  actions.innerHTML = '<button type="button" class="btn ghost sm" id="cabHeadLogout">Выйти из NekoID</button>';

  host.innerHTML =
    '<div class="card panel">' +
      '<div class="cab-head">' +
        '<div class="cab-user">' +
          '<div class="avatar">' + esc((u.id || '?')[0].toUpperCase()) + '</div>' +
          '<div>' +
            '<div class="who">' + esc(u.id) + '</div>' +
            '<div class="sub">' + esc(modeLabel(u.mode)) + ' · ветка <code>' + branchForMode(u.mode) + '</code> · ник: ' + esc(u.nick || 'не указан') + '</div>' +
          '</div>' +
        '</div>' +
        '<div class="side" style="display:flex;gap:8px;flex-wrap:wrap">' +
          '<button type="button" class="btn soft sm" id="cabAddSkinJump">Загрузить скин</button>' +
          '<button type="button" class="btn ghost sm" id="cabAddCapeJump">Загрузить плащ</button>' +
        '</div>' +
      '</div>' +
      '<div class="note" style="margin-top:14px">' +
        (syncOn
          ? 'NekoID синхронизирован с приватным репозиторием <a href="https://github.com/wyou25f/NekoID" target="_blank" rel="noopener">wyou25f/NekoID</a>: логин, режим, ник и PBKDF2-хэш пароля хранятся там, файлы кабинета — в этом браузере. '
          : 'NekoID хранится локально в этом браузере. Чтобы хранить профиль в приватном репозитории <code>wyou25f/NekoID</code> (пароли — только PBKDF2-хэши), укажите GitHub-токен в блоке «Синхронизация NekoID» ниже. ') +
        'Чтобы скин появился в общем каталоге и его увидели другие игроки, нажмите «Опубликовать» у работы в кабинете — она уйдёт в ветку <code>' + branchForMode(u.mode) + '</code> через GitHub API.' +
      '</div>' +
    '</div>' +

    '<div class="card cab-section" id="cabSyncSection">' +
      '<h3>Синхронизация NekoID <span class="cnt">' + (syncOn ? NEKO_REPO : 'локально') + '</span></h3>' +
      '<p>Приватный репозиторий <a href="https://github.com/wyou25f/NekoID" target="_blank" rel="noopener">wyou25f/NekoID</a>: в <code>accounts.json</code> лежат логин, режим, ник и PBKDF2-хэш пароля (SHA-256, 150 000 итераций, случайная соль) — без открытого пароля. Нужен fine-grained PAT с правом Contents: Read and write на этот репозиторий.</p>' +
      '<div class="toolbar" style="margin-bottom:0">' +
        '<input type="password" id="cabNekoToken" placeholder="' + (syncOn ? 'токен сохранён — введите новый, чтобы заменить' : 'github_pat_…') + '" autocomplete="off" spellcheck="false" style="max-width:340px">' +
        '<label class="check"><input type="checkbox" id="cabNekoRemember"' + (localStorage.getItem(NEKO_TOKEN_KEY) ? ' checked' : '') + '> запомнить</label>' +
        '<button type="button" class="btn soft sm" id="cabNekoSaveToken">Сохранить токен и выгрузить</button>' +
        '<button type="button" class="btn ghost sm" id="cabNekoPush">Выгрузить в репозиторий</button>' +
      '</div>' +
      '<div class="msg" id="cabSyncMsg"></div>' +
    '</div>' +

    '<div class="card cab-section">' +
      '<h3>Ник в Minecraft <span class="cnt">CustomSkinLoader</span></h3>' +
      '<p>Под этим ником обновляется профиль <code>csl/&lt;ник&gt;.json</code>, когда вы публикуете скин или плащ.</p>' +
      '<div class="toolbar" style="margin-bottom:0">' +
        '<input type="text" id="cabNick" maxlength="16" placeholder="Steve" spellcheck="false" value="' + esc(u.nick || '') + '" style="max-width:260px">' +
        '<button type="button" class="btn soft sm" id="cabSaveNick">Сохранить ник</button>' +
        '<button type="button" class="btn ghost sm" id="cabCopyCsl"' + (csl ? '' : ' disabled') + '>Копировать ссылку csl</button>' +
      '</div>' +
      '<div class="small muted" id="cabCslText" style="margin-top:9px;word-break:break-all">' + (csl ? '<code>' + esc(csl) + '</code>' : 'Укажите ник, чтобы получить ссылку на профиль CustomSkinLoader.') + '</div>' +
      '<div class="msg ok" id="cabMsg"></div>' +
    '</div>' +

    '<div class="card cab-section" id="cabSkinsSection">' +
      '<h3>Мои скины <span class="cnt">' + skins.length + '</span></h3>' +
      '<p>PNG 64×64 (classic / slim) или HD-квадрат. Файл сохранится в кабинете для 3D-предпросмотра и публикации.</p>' +
      '<div class="toolbar" style="margin-bottom:0">' +
        '<input type="file" id="cabSkinFile" accept="image/png" style="max-width:220px">' +
        '<input type="text" id="cabSkinName" maxlength="40" placeholder="Название скина" style="max-width:200px">' +
        '<select id="cabSkinModel" style="max-width:150px"><option value="classic">classic</option><option value="slim">slim</option></select>' +
        '<button type="button" class="btn primary sm" id="cabAddSkinBtn">Добавить скин</button>' +
      '</div>' +
      '<div class="work-grid" id="cabSkinList"></div>' +
    '</div>' +

    '<div class="card cab-section" id="cabCapesSection">' +
      '<h3>Мои плащи <span class="cnt">' + capes.length + '</span></h3>' +
      '<p>PNG 64×32, 22×17 или HD. Плащ из кабинета можно скачать и надеть в лаунчере или опубликовать в каталог.</p>' +
      '<div class="toolbar" style="margin-bottom:0">' +
        '<input type="file" id="cabCapeFile" accept="image/png" style="max-width:220px">' +
        '<input type="text" id="cabCapeName" maxlength="40" placeholder="Название плаща" style="max-width:200px">' +
        '<button type="button" class="btn primary sm" id="cabAddCapeBtn">Добавить плащ</button>' +
      '</div>' +
      '<div class="work-grid" id="cabCapeList"></div>' +
    '</div>';

  $('cabHeadLogout').onclick = () => { localStorage.removeItem(SESSION_KEY); flushUser(); };
  $('cabAddSkinJump').onclick = () => { const el = $('cabSkinsSection'); if (el) el.scrollIntoView({ behavior: 'smooth', block: 'center' }); };
  $('cabAddCapeJump').onclick = () => { const el = $('cabCapesSection'); if (el) el.scrollIntoView({ behavior: 'smooth', block: 'center' }); };

  const saveNick = async () => {
    const nick = $('cabNick').value.trim();
    if (nick && !isValidNick(nick)) { setMsg($('cabMsg'), 'Ник: 3–16 символов — латиница, цифры и подчёркивание.', 'err'); return; }
    const users = loadUsers();
    const rec = users[u.id];
    if (!rec) return;
    rec.nick = nick;
    saveUserRecord(u.id, rec);
    state.user = currentUser();
    cabFlash = 'Ник сохранён' + (syncOn ? ' локально, обновляем приватный репозиторий…' : '.');
    renderCabinet();
    renderAuthZone();
    if (syncOn) await pushCurrentToRemote();
  };
  $('cabSaveNick').onclick = saveNick;
  $('cabNekoSaveToken').onclick = async () => {
    const raw = $('cabNekoToken').value.trim();
    if (!raw) { setMsg($('cabSyncMsg'), 'Вставьте GitHub-токен приватного репозитория wyou25f/NekoID.', 'err'); return; }
    setSyncToken(raw, $('cabNekoRemember').checked);
    $('cabNekoToken').value = '';
    await pushCurrentToRemote();
  };
  $('cabNekoPush').onclick = () => pushCurrentToRemote();
  $('cabNick').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); saveNick(); } });
  $('cabCopyCsl').onclick = async () => {
    const cslNow = cslUrlFor(state.user);
    if (!cslNow) return;
    const ok = await copyText(cslNow);
    setMsg($('cabMsg'), ok ? 'Ссылка профиля CustomSkinLoader скопирована.' : 'Не удалось скопировать — скопируйте вручную.', ok ? 'ok' : 'err');
  };

  $('cabAddSkinBtn').onclick = () => addWork('skins', 'cabSkinFile', 'cabSkinName', 'cabSkinModel');
  $('cabAddCapeBtn').onclick = () => addWork('capes', 'cabCapeFile', 'cabCapeName', null);

  renderWorkList('skins', skins, $('cabSkinList'));
  renderWorkList('capes', capes, $('cabCapeList'));

  if (cabFlash) {
    setMsg($('cabMsg'), cabFlash, 'ok');
    cabFlash = '';
  }
}

async function pushCurrentToRemote() {
  const msg = $('cabSyncMsg');
  const u = state.user;
  if (!u) return;
  const token = getSyncToken();
  if (!token) { setMsg(msg, 'Нет токена приватного репозитория — вставьте его в поле выше.', 'err'); return; }
  try {
    setMsg(msg, 'Читаем ' + NEKO_REPO + '/accounts.json…', '');
    const remote = await nekoRemoteFetch(token);
    const local = loadUsers()[u.id];
    if (!local) throw new Error('Локальная запись NekoID не найдена.');
    const existing = remote.store.accounts[u.id];
    if (existing && (existing.hash !== local.hash || existing.salt !== local.salt)) {
      throw new Error('В приватном репозитории уже есть NekoID «' + u.id + '» с другим паролем. Войдите под ним или укажите другой логин.');
    }
    setMsg(msg, 'Сохраняем NekoID в приватный репозиторий…', '');
    remote.store.accounts[u.id] = publicNekoRecord({ ...local, id: u.id });
    await nekoRemoteSave(token, remote.store, remote.sha, (existing ? 'NekoID: обновление ' : 'NekoID: регистрация ') + u.id);
    cabFlash = existing ? 'Профиль NekoID обновлён в приватном репозитории wyou25f/NekoID.' : 'NekoID сохранён в приватном репозитории wyou25f/NekoID.';
    flushUser();
  } catch (err) {
    setMsg(msg, (err && err.message) || 'Не удалось синхронизировать NekoID.', 'err');
  }
}

function renderWorkList(kind, items, host) {
  host.innerHTML = '';
  if (!items.length) {
    host.innerHTML = '<div class="small muted" style="padding:8px 2px">Пока пусто — загрузите PNG выше.</div>';
    return;
  }
  items.forEach((item) => {
    const el = document.createElement('div');
    el.className = 'work';
    const isCape = kind === 'capes';
    const showCanvas = !isCape || skinWebGLReady();
    const src = item.dataUrl || item.url || '';
    el.innerHTML =
      '<div class="thumb">' + (showCanvas ? '<canvas></canvas>' : '<img alt="">') + '</div>' +
      '<div class="wname"><span>' + esc(item.name || (isCape ? 'Плащ' : 'Скин')) + '</span></div>' +
      '<div class="wsub">' + (isCape ? 'плащ' : esc(item.model || 'classic')) + '</div>' +
      '<div class="wbtns">' +
        '<a class="btn ghost sm" download="' + esc(item.name || kind) + '.png" href="' + esc(src) + '">Скачать</a>' +
        '<button type="button" class="btn soft sm" data-act="pub">Опубликовать</button>' +
        '<button type="button" class="btn ghost sm" data-act="del" title="Удалить" style="flex:0 0 auto;padding:6px 9px">✕</button>' +
      '</div>';
    const thumb = el.querySelector('.thumb');
    if (isCape && !skinWebGLReady()) {
      const im = thumb.querySelector('img');
      im.src = src;
    } else if (isCape) {
      const canvas = thumb.querySelector('canvas');
      loadImage(src).then((img) => { if (canvas.isConnected) renderCapeThumb(canvas, img); }).catch(() => {});
    } else {
      const canvas = thumb.querySelector('canvas');
      const isSlim = String(item.model).toLowerCase() === 'slim';
      loadImage(src).then((img) => {
        if (skinWebGLReady()) renderSkinThumb(canvas, img, isSlim, { yaw: -0.5 });
        else mountSoftSkinView(canvas, { yaw: -0.48 }).setImage(img, isSlim);
      }).catch(() => {});
    }
    el.querySelector('[data-act="pub"]').onclick = () => {
      if (hooks.queuePublish) hooks.queuePublish(kind, item);
    };
    el.querySelector('[data-act="del"]').onclick = () => {
      if (!confirm('Удалить «' + (item.name || kind) + '» из кабинета?')) return;
      const users = loadUsers();
      const rec = users[state.user.id];
      if (!rec) return;
      rec.cabinet = rec.cabinet || { skins: [], capes: [] };
      rec.cabinet[kind] = (rec.cabinet[kind] || []).filter((w) => w.id !== item.id);
      saveUserRecord(state.user.id, rec);
      cabFlash = 'Удалено из кабинета.';
      flushUser();
    };
    host.appendChild(el);
  });
}

function readFileAsDataUrl(file) {
  return new Promise((resolve, reject) => {
    const fr = new FileReader();
    fr.onload = () => resolve(String(fr.result));
    fr.onerror = () => reject(new Error('Не удалось прочитать файл.'));
    fr.readAsDataURL(file);
  });
}

async function addWork(kind, fileId, nameId, modelId) {
  const file = $(fileId).files && $(fileId).files[0];
  if (!file) { setMsg($('cabMsg'), 'Выберите PNG-файл.', 'err'); return; }
  if (file.size > 512 * 1024) { setMsg($('cabMsg'), 'Файл слишком большой (максимум 512 КБ).', 'err'); return; }
  try {
    const dataUrl = await readFileAsDataUrl(file);
    const img = await loadImage(dataUrl);
    if (kind === 'skins') {
      const ok = (img.width === 64 && (img.height === 64 || img.height === 32)) ||
        (img.width >= 64 && img.width % 64 === 0 && img.height === img.width);
      if (!ok) { setMsg($('cabMsg'), 'Скин должен быть PNG 64×64 (classic/slim) или HD-квадрат (128×128…).', 'err'); return; }
    } else {
      const ok = (img.width === 64 && (img.height === 32 || img.height === 17)) ||
        (img.width === 22 && img.height === 17) ||
        (img.width >= 64 && img.width % 64 === 0 && img.height >= 32 && img.height % 32 === 0);
      if (!ok) { setMsg($('cabMsg'), 'Плащ должен быть PNG 64×32, 22×17 или HD (кратный 64×32).', 'err'); return; }
    }
    const u = state.user;
    if (!u) return;
    const users = loadUsers();
    const rec = users[u.id];
    if (!rec) return;
    rec.cabinet = rec.cabinet || { skins: [], capes: [] };
    rec.cabinet[kind] = rec.cabinet[kind] || [];
    const name = ($(nameId).value || '').trim() || (kind === 'skins' ? 'Мой скин' : 'Мой плащ');
    rec.cabinet[kind].unshift({
      id: 'w-' + Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 6),
      name,
      model: modelId ? $(modelId).value : '',
      dataUrl,
      createdAt: new Date().toISOString()
    });
    try {
      saveUserRecord(u.id, rec);
    } catch {
      setMsg($('cabMsg'), 'Хранилище браузера переполнено — удалите старые работы и попробуйте снова.', 'err');
      return;
    }
    cabFlash = kind === 'skins' ? 'Скин добавлен в кабинет.' : 'Плащ добавлен в кабинет.';
    flushUser();
  } catch (err) {
    setMsg($('cabMsg'), err.message || 'Не удалось добавить файл.', 'err');
  }
}

// =====================================================================
//  Каталог веток online / offline
// =====================================================================

let catalogSeq = 0;
let heroView = null;
let heroBranch = null;
let lookupView = null;
let lookupData = null;

function branchBase(branch) { return RAW + '/' + branch; }

async function loadCatalog(branch, force) {
  if (!force && state.catalogs[branch]) return state.catalogs[branch];
  const res = await fetch(branchBase(branch) + '/catalog.json?t=' + Date.now(), { cache: 'no-store' });
  if (!res.ok) {
    if (res.status === 404) return { schema: 1, name: 'SkinNeko', skins: [], capes: [], missing: true };
    throw new Error('HTTP ' + res.status);
  }
  const data = await res.json();
  state.catalogs[branch] = data;
  return data;
}

function itemMatches(item, query) {
  if (!query) return true;
  const hay = [item.name, item.author, item.model, ...(item.tags || [])].join(' ').toLowerCase();
  return query.split(/\s+/).every((part) => hay.includes(part));
}

function updateBranchUi() {
  document.querySelectorAll('#modeSeg button').forEach((b) => b.classList.toggle('on', b.dataset.branch === state.branch));
  document.querySelectorAll('#kindTabs .tab').forEach((b) => b.classList.toggle('on', b.dataset.tab === state.tab));
  const note = $('catalogNote');
  if (note) {
    note.textContent = state.branch === 'online'
      ? 'Ветка online — скины и плащи для аккаунтов Microsoft (online-mode серверы). Скин из этой ветки получают игроки с online-mode=true.'
      : 'Ветка offline — скины и плащи для офлайн-аккаунтов (не-Microsoft, offline-mode серверы).';
  }
}

function setBranch(branch, silent) {
  state.branch = branch === 'offline' ? 'offline' : 'online';
  localStorage.setItem(BRANCH_KEY, state.branch);
  updateBranchUi();
  if (!silent) renderCatalog();
}

function copyButton(btn, text) {
  btn.addEventListener('click', async () => {
    const ok = await copyText(text);
    const prev = btn.textContent;
    btn.textContent = ok ? 'Скопировано' : 'Не вышло';
    setTimeout(() => { if (btn.isConnected) btn.textContent = prev; }, 1400);
  });
}

function makeItemCard(item, kind, branch) {
  const el = document.createElement('article');
  el.className = 'item';
  const isCape = kind === 'capes';
  const model = String(item.model || 'classic').toLowerCase() === 'slim' ? 'slim' : 'classic';
  const url = branchBase(branch) + '/' + String(item.file || '').replace(/^\/+/, '');
  const tags = (item.tags || []).map((t) => '<span class="tag">' + esc(t) + '</span>').join('');
  el.innerHTML =
    '<div class="preview">' +
      '<span class="badge' + (branch === 'offline' ? ' offline' : '') + '">' + branch + '</span>' +
      (isCape && !skinWebGLReady() ? '<img class="cape" alt="">' : '<canvas></canvas>') +
    '</div>' +
    '<div class="meta">' +
      '<div class="name">' + esc(item.name || item.id || 'Без названия') + '</div>' +
      '<div class="by">' + esc(item.author || 'неизвестный автор') + (isCape ? '' : ' · ' + model) + '</div>' +
      '<div class="tags">' + (isCape ? '' : '<span class="tag model">' + model + '</span>') + tags + '</div>' +
      '<div class="actions">' +
        '<a class="btn primary sm" href="' + esc(url) + '" target="_blank" rel="noopener">Скачать PNG</a>' +
        '<button type="button" class="btn ghost sm" data-copy>Ссылка</button>' +
      '</div>' +
    '</div>';

  const preview = el.querySelector('.preview');
  if (isCape) {
    if (skinWebGLReady()) {
      const canvas = preview.querySelector('canvas');
      loadImage(url).then((img) => {
        if (canvas.isConnected) renderCapeThumb(canvas, img);
      }).catch(() => {});
      preview.addEventListener('pointerenter', () => startCardHover(preview, url, false, true));
      preview.addEventListener('pointerleave', () => stopCardHover(preview));
    } else {
      const im = preview.querySelector('img.cape');
      im.src = url;
      im.alt = item.name || 'Плащ';
    }
  } else {
    const canvas = preview.querySelector('canvas');
    const isSlim = model === 'slim';
    if (skinWebGLReady()) {
      loadImage(url).then((img) => {
        if (canvas.isConnected) renderSkinThumb(canvas, img, isSlim, { yaw: -0.55 });
      }).catch(() => {});
      preview.addEventListener('pointerenter', () => startCardHover(preview, url, isSlim, false));
      preview.addEventListener('pointerleave', () => stopCardHover(preview));
    } else {
      const view = mountScriptFallbackView(canvas);
      loadImage(url).then((img) => view.setImage(img, isSlim)).catch(() => {});
      canvas.addEventListener('pointerenter', () => view.setAuto(true));
      canvas.addEventListener('pointerleave', () => view.setAuto(false));
    }
  }
  copyButton(el.querySelector('[data-copy]'), url);
  return el;
}

function mountScriptFallbackView(canvas) {
  const view = mountSoftSkinView(canvas, { yaw: -0.55, pitch: 0.08 });
  canvas.addEventListener('pointerenter', () => view.setAuto(true));
  canvas.addEventListener('pointerleave', () => view.setAuto(false));
  return view;
}

async function renderCatalog() {
  const host = $('catalogContent');
  const seq = ++catalogSeq;
  updateBranchUi();
  const kind = state.tab;
  const branch = state.branch;
  host.innerHTML = '<div class="state">Загружаем каталог ветки ' + branch + '…</div>';

  let data;
  try {
    data = await loadCatalog(branch, true);
  } catch (err) {
    if (seq !== catalogSeq) return;
    host.innerHTML = '<div class="state">Не удалось загрузить каталог: ' + esc(err.message || 'ошибка сети') + '</div>';
    $('catalogCount').textContent = 'нет данных';
    return;
  }
  if (seq !== catalogSeq) return;

  const all = (kind === 'capes' ? data.capes : data.skins) || [];
  const query = state.filter.trim().toLowerCase();
  const items = all.filter((it) => itemMatches(it, query));
  $('catalogCount').textContent = items.length + ' из ' + all.length + (kind === 'capes' ? ' плащей' : ' скинов');

  host.innerHTML = '';
  if (!items.length) {
    const empty = document.createElement('div');
    empty.className = 'state';
    empty.textContent = all.length
      ? 'Ничего не найдено по запросу «' + state.filter.trim() + '».'
      : data.missing
        ? 'Ветка ' + branch + ' пока не создана.'
        : (kind === 'capes' ? 'Плащей пока нет — добавьте свой первым!' : 'Скинов пока нет — добавьте свой первым!');
    host.appendChild(empty);
    return;
  }
  items.forEach((item) => host.appendChild(makeItemCard(item, kind, branch)));

  // обновляем статистику в hero
  if (branch === 'online') updateStatsFromBranch(data);
}

function updateStatsFromBranch(data) {
  const online = state.catalogs.online || data;
  const offline = state.catalogs.offline || { skins: [], capes: [] };
  const skins = ((online.skins || []).length) + ((offline.skins || []).length);
  const capes = ((online.capes || []).length) + ((offline.capes || []).length);
  $('statSkins').textContent = String(skins);
  $('statCapes').textContent = String(capes);
}

async function refreshStats() {
  try {
    const [online, offline] = await Promise.all([loadCatalog('online'), loadCatalog('offline')]);
    const skins = ((online.skins || []).length) + ((offline.skins || []).length);
    const capes = ((online.capes || []).length) + ((offline.capes || []).length);
    $('statSkins').textContent = String(skins);
    $('statCapes').textContent = String(capes);
  } catch { /* статистика не критична */ }
}

async function updateHero(branch) {
  if (!heroView) return;
  try {
    const data = await loadCatalog(branch);
    const skin = (data.skins || [])[0];
    if (!skin) {
      $('heroTitle').textContent = 'SkinNeko';
      $('heroCaption').textContent = 'в ветке ' + branch + ' пока нет скинов — добавьте свой';
      return;
    }
    const img = await loadImage(branchBase(branch) + '/' + String(skin.file || '').replace(/^\/+/, ''));
    const model = String(skin.model || 'classic').toLowerCase() === 'slim' ? 'slim' : 'classic';
    heroView.setImage(img, model === 'slim');
    heroBranch = branch;
    $('heroBadge').textContent = 'ветка ' + branch;
    $('heroBadge').className = 'badge' + (branch === 'offline' ? ' offline' : '');
    $('heroTitle').textContent = skin.name || 'Скин';
    $('heroCaption').textContent = (skin.author || 'неизвестный автор') + ' · ' + model + ' · из каталога';
  } catch (err) {
    $('heroCaption').textContent = 'не удалось загрузить каталог';
  }
}

// =====================================================================
//  Поиск по нику (профиль Mojang, как NameMC)
// =====================================================================

function parseLookupInput(raw) {
  let s = String(raw || '').trim();
  if (!s) return null;
  // ссылка на профиль NameMC: https://namemc.com/profile/<ник|uuid>[/...]
  const m = s.match(/namemc\.com\/profile\/([^/?#\s]+)/i);
  if (m) { try { s = decodeURIComponent(m[1]); } catch { s = m[1]; } }
  // прямая ссылка на текстуру — берём хэш нельзя, пропускаем
  const hex = s.replace(/-/g, '');
  if (/^[0-9a-fA-F]{32}$/.test(hex)) return { kind: 'uuid', uuid: hex.toLowerCase() };
  if (/^[A-Za-z0-9_]{1,16}$/.test(s)) return { kind: 'nick', nick: s };
  return null;
}

function texturesFromProperties(properties) {
  const prop = (properties || []).find((p) => p && p.name === 'textures');
  let textures = {};
  if (prop && prop.value) {
    try { textures = JSON.parse(atob(String(prop.value).replace(/-/g, '+').replace(/_/g, '/'))) || {}; } catch { textures = {}; }
  }
  const tex = textures.textures || {};
  const skin = tex.SKIN && tex.SKIN.url ? {
    url: String(tex.SKIN.url).replace(/^http:\/\//, 'https://'),
    model: tex.SKIN.metadata && String(tex.SKIN.metadata.model).toLowerCase() === 'slim' ? 'slim' : 'classic'
  } : null;
  const cape = tex.CAPE && tex.CAPE.url ? { url: String(tex.CAPE.url).replace(/^http:\/\//, 'https://') } : null;
  return { skin, cape };
}

async function lookupProfile(input) {
  const parsed = parseLookupInput(input);
  if (!parsed) throw new Error('Введите ник Minecraft (1–16 символов), UUID или ссылку вида https://namemc.com/profile/Notch.');
  const query = parsed.kind === 'uuid' ? parsed.uuid : parsed.nick;
  const notFound = parsed.kind === 'uuid'
    ? 'Игрок с таким UUID не найден. Проверьте UUID (32 hex-символа).'
    : 'Игрок с ником «' + parsed.nick + '» не найден. Возможно, ник сменился или указан с опечаткой.';

  // playerdb.co отдаёт официальный профиль Mojang (skin_texture, cape, UUID, properties) с CORS:
  // api.mojang.com / sessionserver.mojang.com браузер напрямую не пускает из-за CORS.
  let res;
  try {
    res = await fetch('https://playerdb.co/api/player/minecraft/' + encodeURIComponent(query), { cache: 'no-store' });
  } catch {
    throw new Error('Нет связи с сервисом профилей игроков. Проверьте интернет и повторите.');
  }
  const json = await res.json().catch(() => null);
  if (res.status === 400 || res.status === 404 || (json && json.code === 'minecraft.invalid_username')) throw new Error(notFound);
  if (res.status === 429) throw new Error('Слишком много запросов к сервису профилей — подождите немного и повторите.');
  if (!res.ok || !json || !json.success || !json.data || !json.data.player) {
    throw new Error('Сервис профилей ответил ошибкой ' + res.status + '. Повторите чуть позже.');
  }
  const player = json.data.player;
  const name = player.username || (player.meta && player.meta.name) || (parsed.kind === 'nick' ? parsed.nick : 'Игрок');
  let uuid = String(player.id || player.uuid || (parsed.kind === 'uuid' ? parsed.uuid : '')).replace(/-/g, '').toLowerCase();
  let textures = texturesFromProperties(player.properties);
  if (!textures.skin && player.skin_texture) textures.skin = { url: String(player.skin_texture).replace(/^http:\/\//, 'https://'), model: 'classic' };
  if (!textures.cape && player.cape_texture) textures.cape = { url: String(player.cape_texture).replace(/^http:\/\//, 'https://') };
  return { name, uuid, skin: textures.skin, cape: textures.cape };
}

async function downloadRemote(url, filename, msgEl) {
  try {
    const res = await fetch(url, { mode: 'cors', cache: 'force-cache' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const blob = await res.blob();
    const obj = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = obj;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(obj), 5000);
    setMsg(msgEl, 'Файл сохранён: ' + filename, 'ok');
  } catch (err) {
    setMsg(msgEl, 'Не удалось скачать напрямую (' + (err.message || 'сеть') + '). Открываю файл в новой вкладке — сохраните его через ПКМ → «Сохранить изображение».', 'err');
    window.open(url, '_blank', 'noopener');
  }
}

function renderLookupResult() {
  const host = $('lookupResult');
  if (lookupView) { lookupView.destroy(); lookupView = null; }
  const data = lookupData;
  if (!data) { host.innerHTML = ''; return; }

  host.innerHTML =
    '<div class="card lookup-card">' +
      '<div class="stage"><canvas id="lookupCanvas" aria-label="3D-модель игрока"></canvas></div>' +
      '<div>' +
        '<div class="eyebrow">Профиль игрока · как на NameMC</div>' +
        '<h3>' + esc(data.name) + '</h3>' +
        '<div class="kv">' +
          '<div class="box"><div class="k">UUID</div><div class="v"><code>' + esc(data.uuid) + '</code></div></div>' +
          '<div class="box"><div class="k">Скин</div><div class="v">' + (data.skin ? esc(data.skin.model) + ' · ' + (data.skin.url.indexOf('textures.minecraft.net') >= 0 ? 'официальный' : 'загружен') : 'не найден') + '</div></div>' +
          '<div class="box"><div class="k">Плащ</div><div class="v">' + (data.cape ? 'есть' : 'нет') + '</div></div>' +
        '</div>' +
        '<div class="btn-row">' +
          (data.skin ? '<button type="button" class="btn primary sm" id="lkDlSkin">Скачать скин PNG</button>' : '') +
          (data.cape ? '<button type="button" class="btn ghost sm" id="lkDlCape">Скачать плащ PNG</button>' : '') +
          (data.skin ? '<button type="button" class="btn soft sm" id="lkSaveSkin">Сохранить скин в кабинет</button>' : '') +
          (data.cape ? '<button type="button" class="btn soft sm" id="lkSaveCape">Сохранить плащ в кабинет</button>' : '') +
          '<a class="btn ghost sm" href="https://namemc.com/profile/' + encodeURIComponent(data.uuid) + '" target="_blank" rel="noopener">Открыть на NameMC</a>' +
        '</div>' +
        '<div class="msg" id="lkMsg"></div>' +
        '<div class="small muted" style="margin-top:6px">Это те же данные, что показывает NameMC: скин, плащ, модель и UUID из официального профиля Mojang. Скачивание идёт напрямую с CDN Mojang («Скачать» сохраняет PNG в загрузки). Сам NameMC закрыт от сторонних запросов (Cloudflare), поэтому его страница открывается отдельной вкладкой.</div>' +
      '</div>' +
    '</div>';

  const canvas = $('lookupCanvas');
  if (canvas) {
    if (data.skin) {
      lookupView = mountSkinView(canvas, { yaw: -0.45, pitch: 0.08, auto: true });
      loadImage(data.skin.url)
        .then((img) => lookupView.setImage(img, data.skin.model === 'slim'))
        .catch(() => { setMsg($('lkMsg'), 'Не удалось загрузить текстуру скина.', 'err'); });
    } else {
      const ctx = canvas.getContext('2d');
      ctx.clearRect(0, 0, canvas.width, canvas.height);
    }
  }
  const msg = $('lkMsg');
  if ($('lkDlSkin')) $('lkDlSkin').onclick = () => downloadRemote(data.skin.url, data.name + '-skin.png', msg);
  if ($('lkDlCape')) $('lkDlCape').onclick = () => downloadRemote(data.cape.url, data.name + '-cape.png', msg);
  if ($('lkSaveSkin')) $('lkSaveSkin').onclick = () => saveLookupToCabinet('skins');
  if ($('lkSaveCape')) $('lkSaveCape').onclick = () => saveLookupToCabinet('capes');
}

async function urlToDataUrl(url) {
  const res = await fetch(url, { mode: 'cors' });
  if (!res.ok) throw new Error('download failed');
  const blob = await res.blob();
  return new Promise((resolve, reject) => {
    const fr = new FileReader();
    fr.onload = () => resolve(String(fr.result));
    fr.onerror = () => reject(new Error('read failed'));
    fr.readAsDataURL(blob);
  });
}

async function saveLookupToCabinet(kind) {
  const data = lookupData;
  if (!data) return;
  const msg = $('lkMsg');
  if (!state.user) {
    setMsg(msg, 'Сначала войдите или зарегистрируйте NekoID — работа сохранится в кабинет.', 'err');
    openAuth('login');
    return;
  }
  const src = kind === 'skins' ? data.skin : data.cape;
  if (!src) return;
  try {
    let dataUrl;
    try { dataUrl = await urlToDataUrl(src.url); }
    catch { dataUrl = src.url; }
    const users = loadUsers();
    const rec = users[state.user.id];
    if (!rec) return;
    rec.cabinet = rec.cabinet || { skins: [], capes: [] };
    rec.cabinet[kind] = rec.cabinet[kind] || [];
    const exists = rec.cabinet[kind].some((w) => (w.dataUrl || w.url) === dataUrl);
    if (exists) { setMsg(msg, 'Эта работа уже есть в кабинете.', 'ok'); return; }
    rec.cabinet[kind].unshift({
      id: 'lk-' + Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 6),
      name: kind === 'skins' ? data.name : (data.name + ' · плащ'),
      model: kind === 'skins' ? data.skin.model : '',
      dataUrl,
      createdAt: new Date().toISOString()
    });
    saveUserRecord(state.user.id, rec);
    cabFlash = kind === 'skins' ? 'Скин сохранён в кабинет.' : 'Плащ сохранён в кабинет.';
    flushUser();
    setMsg(msg, 'Сохранено в кабинет — откройте раздел NekoID, чтобы опубликовать.', 'ok');
  } catch (err) {
    setMsg(msg, 'Не удалось сохранить: ' + (err.message || 'ошибка'), 'err');
  }
}

// =====================================================================
//  Публикация в GitHub (Contents API, fine-grained PAT)
// =====================================================================

const GH_API = 'https://api.github.com/repos/' + REPO;
let pubView = null;
let pubPending = null;
let pubFileData = null;

function toB64Utf8(str) {
  const bytes = new TextEncoder().encode(str);
  let bin = '';
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    bin += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
  }
  return btoa(bin);
}

function fromB64Utf8(b64) {
  const bin = atob(String(b64).replace(/\s+/g, ''));
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return new TextDecoder().decode(bytes);
}

async function ghFetch(path, token, opts = {}) {
  const headers = {
    Accept: 'application/vnd.github+json',
    Authorization: 'Bearer ' + token,
    'X-GitHub-Api-Version': '2022-11-28'
  };
  if (opts.body !== undefined) headers['Content-Type'] = 'application/json';
  let res;
  try {
    res = await fetch(GH_API + path, {
      method: opts.method || 'GET',
      headers,
      body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined
    });
  } catch {
    throw new Error('Нет связи с GitHub API. Проверьте интернет и повторите.');
  }
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = null; }
  return { ok: res.ok, status: res.status, data };
}

function ghError(r, what) {
  if (r.status === 401) return 'GitHub не принял токен (401). Проверьте, что токен скопирован полностью и не истёк.';
  if (r.status === 403) return 'GitHub запретил доступ (403) при ' + what + '. Нужен fine-grained PAT с правом Contents: Read and write на репозиторий wyou25f/SkinNeko (или исчерпан лимит запросов).';
  if (r.status === 404) return 'GitHub не нашёл данные при ' + what + ' (404): нет доступа к репозиторию/ветке или неверное имя.';
  if (r.status === 409) return 'Конфликт версий при ' + what + ' (409). Повторите публикацию.';
  if (r.status === 422) return 'GitHub отклонил запрос при ' + what + ' (422).';
  return 'GitHub ответил ошибкой ' + r.status + ' при ' + what + '.';
}

async function publishToGitHub(opts, log) {
  const { kind, branch, pngB64, name, author, model, tags, nick, token } = opts;
  const dir = kind === 'capes' ? 'capes' : 'skins';
  const base = RAW + '/' + branch;

  log('Читаем catalog.json ветки ' + branch + '…');
  const catGet = await ghFetch('/contents/catalog.json?ref=' + encodeURIComponent(branch), token);
  if (!catGet.ok) throw new Error(ghError(catGet, 'чтении каталога'));
  let catalog;
  try { catalog = JSON.parse(fromB64Utf8(catGet.data.content)); }
  catch { throw new Error('catalog.json в ветке повреждён — не удалось разобрать JSON.'); }
  if (!catalog || typeof catalog !== 'object') throw new Error('catalog.json в ветке имеет неожиданный формат.');
  catalog[dir] = Array.isArray(catalog[dir]) ? catalog[dir] : [];

  const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 24) || dir;
  const id = slug + '-' + Date.now().toString(36);
  const file = dir + '/' + id + '.png';
  const url = base + '/' + file;

  log('Загружаем PNG в ' + file + '…');
  const up = await ghFetch('/contents/' + file, token, {
    method: 'PUT',
    body: { message: 'SkinNeko: add ' + name + ' (' + file + ')', content: pngB64, branch }
  });
  if (!up.ok) throw new Error(ghError(up, 'загрузке PNG'));

  const entry = { id, name, author, file, tags, downloads: 0 };
  if (dir === 'skins') entry.model = model === 'slim' ? 'slim' : 'classic';
  catalog[dir].unshift(entry);

  log('Обновляем catalog.json…');
  const catPut = await ghFetch('/contents/catalog.json', token, {
    method: 'PUT',
    body: {
      message: 'SkinNeko: update catalog (' + name + ')',
      content: toB64Utf8(JSON.stringify(catalog, null, 2) + '\n'),
      sha: catGet.data.sha,
      branch
    }
  });
  if (!catPut.ok) throw new Error(ghError(catPut, 'обновлении каталога'));

  if (nick) {
    log('Обновляем профиль csl/' + nick + '.json…');
    const cslPath = 'csl/' + nick + '.json';
    let existing = null;
    const getCsl = await ghFetch('/contents/' + cslPath + '?ref=' + encodeURIComponent(branch), token);
    if (getCsl.ok && getCsl.data && getCsl.data.content) {
      try { existing = JSON.parse(fromB64Utf8(getCsl.data.content)); } catch { existing = null; }
    }
    const profile = existing && typeof existing === 'object' ? existing : { username: nick, textures: {} };
    profile.username = nick;
    profile.textures = profile.textures || {};
    if (dir === 'skins') profile.textures.SKIN = { url, metadata: { model: model === 'slim' ? 'slim' : 'default' } };
    else profile.textures.CAPE = { url };
    const body = {
      message: 'SkinNeko: update player ' + nick,
      content: toB64Utf8(JSON.stringify(profile, null, 2) + '\n'),
      branch
    };
    if (getCsl.ok && getCsl.data && getCsl.data.sha) body.sha = getCsl.data.sha;
    const putCsl = await ghFetch('/contents/' + cslPath, token, { method: 'PUT', body });
    if (!putCsl.ok) throw new Error(ghError(putCsl, 'обновлении профиля игрока'));
  }

  return { url, file, branch };
}

function validatePngDims(img, kind) {
  if (kind === 'skins') {
    const ok = (img.width === 64 && (img.height === 64 || img.height === 32)) ||
      (img.width >= 64 && img.width % 64 === 0 && img.height === img.width);
    return ok ? null : 'Скин должен быть PNG 64×64 (classic/slim) или HD-квадрат (128×128, 256×256…).';
  }
  const ok = (img.width === 64 && (img.height === 32 || img.height === 17)) ||
    (img.width === 22 && img.height === 17) ||
    (img.width >= 64 && img.width % 64 === 0 && img.height >= 32 && img.height % 32 === 0);
  return ok ? null : 'Плащ должен быть PNG 64×32, 22×17 или HD (кратный 64×32).';
}

function drawCapeOnCanvas(canvas, img) {
  const ctx = canvas.getContext('2d');
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.imageSmoothingEnabled = false;
  const pad = canvas.width * 0.16;
  const k = Math.min((canvas.width - pad * 2) / img.width, (canvas.height - pad * 2) / img.height);
  const w = img.width * k, h = img.height * k;
  ctx.drawImage(img, (canvas.width - w) / 2, (canvas.height - h) / 2, w, h);
}

function renderPending() {
  const host = $('pubPendingHost');
  if (!pubPending) { host.innerHTML = ''; return; }
  host.innerHTML =
    '<div class="pending-box"><span>Выбрано из кабинета NekoID: <b>' + esc(pubPending.name || 'работа') + '</b></span>' +
    '<button type="button" class="btn ghost sm" id="pubPendingClear">Убрать</button></div>';
  $('pubPendingClear').onclick = () => {
    pubPending = null;
    renderPending();
    refreshPubPreview();
  };
}

function currentPubSource() {
  return pubPending || pubFileData;
}

async function refreshPubPreview() {
  const src = currentPubSource();
  const nameEl = $('pubPreviewName');
  const noteEl = $('pubPreviewNote');
  const badge = $('pubBadge');
  const kind = $('pubType').value === 'capes' ? 'capes' : 'skins';
  const branch = $('pubBranch').value === 'offline' ? 'offline' : 'online';
  badge.textContent = 'ветка ' + branch + ' · ' + (kind === 'capes' ? 'плащ' : 'скин');
  badge.className = 'badge' + (kind === 'capes' ? ' offline' : '');
  setMsg($('pubStatus'), '', '');

  if (!src || !src.dataUrl) {
    pubView.clearView();
    pubView.setAuto(false);
    nameEl.textContent = 'Файл ещё не выбран';
    noteEl.textContent = 'Выберите PNG — здесь появится 3D-модель. Потяните мышкой, чтобы повернуть.';
    return;
  }
  try {
    const img = await loadImage(src.dataUrl);
    if (kind === 'capes') {
      pubView.setAuto(false);
      if (skinWebGLReady() && pubView.setCape) {
        const mannequin = await getMannequinImage();
        if (pubView.setYaw) pubView.setYaw(CAPE_BACK_YAW);
        await pubView.setImage(mannequin, false);
        await pubView.setCape(img);
      } else {
        pubView.clearView();
        drawCapeOnCanvas($('pubPreview'), img);
      }
    } else {
      if (pubView.resetCape) pubView.resetCape();
      if (pubView.setYaw) pubView.setYaw(-0.45);
      pubView.setAuto(true);
      pubView.setImage(img, $('pubModel').value === 'slim');
    }
    nameEl.textContent = ($('pubName').value.trim() || src.name || 'Без названия');
    noteEl.textContent = kind === 'capes'
      ? 'Плащ ' + img.width + '×' + img.height + ' · ' + branch
      : 'Скин ' + img.width + '×' + img.height + ' · ' + ($('pubModel').value === 'slim' ? 'slim' : 'classic') + ' · ' + branch;
  } catch {
    nameEl.textContent = 'Не удалось показать превью';
    noteEl.textContent = 'Файл не читается как изображение.';
  }
}

async function applyPickedFile(file) {
  const status = $('pubStatus');
  const kind = $('pubType').value === 'capes' ? 'capes' : 'skins';
  if (!file) { pubFileData = null; refreshPubPreview(); return; }
  if (file.size > 1024 * 1024) { setMsg(status, 'Файл больше 1 МБ — уменьшите PNG.', 'err'); $('pubFile').value = ''; return; }
  try {
    const dataUrl = await readFileAsDataUrl(file);
    const img = await loadImage(dataUrl);
    const problem = validatePngDims(img, kind);
    if (problem) {
      setMsg(status, problem, 'err');
      pubFileData = null;
      $('pubFile').value = '';
      refreshPubPreview();
      return;
    }
    pubFileData = { kind, dataUrl, name: file.name };
    pubPending = null;
    renderPending();
    if (!$('pubName').value.trim()) $('pubName').value = file.name.replace(/\.png$/i, '').slice(0, 40);
    await refreshPubPreview();
  } catch (err) {
    setMsg(status, 'Не удалось прочитать PNG: ' + (err.message || 'ошибка'), 'err');
    pubFileData = null;
    $('pubFile').value = '';
    refreshPubPreview();
  }
}

async function onPubTypeOrModelChanged() {
  const kind = $('pubType').value === 'capes' ? 'capes' : 'skins';
  $('pubModelWrap').classList.toggle('hidden', kind === 'capes');
  const src = currentPubSource();
  if (src && src.dataUrl) {
    try {
      const img = await loadImage(src.dataUrl);
      const problem = validatePngDims(img, kind);
      if (problem) {
        pubFileData = null;
        pubPending = null;
        $('pubFile').value = '';
        renderPending();
        setMsg($('pubStatus'), 'Файл не подходит: ' + problem, 'err');
      }
    } catch { /* превью сообщит об ошибке */ }
  }
  refreshPubPreview();
}

function queuePublishFromCabinet(kind, item) {
  const realKind = kind === 'capes' ? 'capes' : 'skins';
  $('pubType').value = realKind;
  $('pubBranch').value = state.branch;
  $('pubModelWrap').classList.toggle('hidden', realKind === 'capes');
  $('pubName').value = item.name || (realKind === 'capes' ? 'Мой плащ' : 'Мой скин');
  $('pubModel').value = String(item.model || '').toLowerCase() === 'slim' ? 'slim' : 'classic';
  $('pubFile').value = '';
  pubFileData = null;
  pubPending = { kind: realKind, dataUrl: item.dataUrl || item.url, name: item.name || '' };
  renderPending();
  const target = $('add');
  if (target) target.scrollIntoView({ behavior: 'smooth', block: 'start' });
  refreshPubPreview().then(() => {
    setMsg($('pubStatus'), 'Работа выбрана из кабинета. Проверьте ветку, при желании укажите ник и нажмите «Опубликовать».', 'ok');
  });
}

async function onPublishClick() {
  const status = $('pubStatus');
  let token = '';
  try {
    const kind = $('pubType').value === 'capes' ? 'capes' : 'skins';
    const branch = $('pubBranch').value === 'offline' ? 'offline' : 'online';
    token = ($('pubToken').value || localStorage.getItem(TOKEN_KEY) || '').trim();
    if (!token) {
      setMsg(status, 'Нужен GitHub-токен: создайте fine-grained PAT для wyou25f/SkinNeko с правом Contents: Read and write и вставьте в поле выше.', 'err');
      $('pubToken').focus();
      return;
    }
    if ($('pubRemember').checked) localStorage.setItem(TOKEN_KEY, token);
    else localStorage.removeItem(TOKEN_KEY);

    const source = currentPubSource();
    if (!source || !source.dataUrl) { setMsg(status, 'Сначала выберите PNG-файл.', 'err'); return; }
    if (!source.dataUrl.startsWith('data:image/png;base64,')) {
      setMsg(status, 'Текстура должна быть PNG-файлом (data URL). Скачайте PNG по ссылке и выберите файл.', 'err');
      return;
    }
    const img = await loadImage(source.dataUrl);
    const problem = validatePngDims(img, kind);
    if (problem) { setMsg(status, problem, 'err'); return; }

    const pngB64 = source.dataUrl.split(',')[1];
    const name = ($('pubName').value.trim() || String(source.name || '').replace(/\.png$/i, '') || (kind === 'capes' ? 'Мой плащ' : 'Мой скин')).slice(0, 40);
    const model = kind === 'skins' ? ($('pubModel').value === 'slim' ? 'slim' : 'classic') : 'classic';
    const tags = $('pubTags').value.split(',').map((s) => s.trim()).filter(Boolean).slice(0, 6).map((s) => s.slice(0, 24));
    const nick = $('pubNick').value.trim();
    if (nick && !isValidNick(nick)) {
      setMsg(status, 'Ник для CustomSkinLoader: 3–16 символов — латиница, цифры и подчёркивание.', 'err');
      return;
    }
    const author = state.user ? state.user.id : 'NekoCraft';

    $('pubSubmit').disabled = true;
    setMsg(status, 'Публикуем…', '');
    const log = (text) => setMsg(status, text, '');
    const result = await publishToGitHub({ kind, branch, pngB64, name, author, model, tags, nick, token }, log);
    delete state.catalogs[branch];
    status.className = 'msg ok';
    status.innerHTML = 'Готово! <a href="' + esc(result.url) + '" target="_blank" rel="noopener">Открыть PNG</a> в ветке <code>' + esc(branch) + '</code>.' +
      (nick ? ' Профиль <code>csl/' + esc(nick) + '.json</code> обновлён.' : '') +
      ' Каталог на сайте обновится в течение минуты.';
    if (branch === state.branch) renderCatalog();
    refreshStats();
    if (branch === heroBranch) updateHero(branch);
  } catch (err) {
    let text = err && err.message ? err.message : 'Не удалось опубликовать.';
    if (/Failed to fetch|NetworkError/i.test(text)) text = 'Нет связи с GitHub API. Проверьте интернет и повторите.';
    setMsg(status, text, 'err');
  } finally {
    $('pubSubmit').disabled = false;
  }
}

function initPublish() {
  const saved = localStorage.getItem(TOKEN_KEY);
  if (saved) {
    $('pubToken').value = saved;
    $('pubRemember').checked = true;
  }
  $('pubType').addEventListener('change', onPubTypeOrModelChanged);
  $('pubModel').addEventListener('change', onPubTypeOrModelChanged);
  $('pubBranch').addEventListener('change', refreshPubPreview);
  $('pubName').addEventListener('input', () => {
    const src = currentPubSource();
    if (src) $('pubPreviewName').textContent = $('pubName').value.trim() || src.name || 'Без названия';
  });
  $('pubFile').addEventListener('change', (e) => {
    const file = e.target.files && e.target.files[0];
    applyPickedFile(file);
  });
  $('pubSubmit').addEventListener('click', onPublishClick);
  refreshPubPreview();
}

// =====================================================================
//  Инициализация
// =====================================================================

function init() {
  initAuthDialog();
  state.user = currentUser();
  if (state.user) state.branch = branchForMode(state.user.mode);

  heroView = mountSkinView($('heroCanvas'), { auto: true, yaw: -0.45, pitch: 0.08 });
  pubView = mountSkinView($('pubPreview'), { yaw: -0.45, pitch: 0.08, auto: false });

  hooks.queuePublish = queuePublishFromCabinet;
  hooks.onUserChanged = () => {
    setBranch(state.branch, true);
    $('pubBranch').value = state.branch;
    renderCatalog();
    updateHero(state.branch);
  };

  document.querySelectorAll('#modeSeg button').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (state.branch === btn.dataset.branch) return;
      setBranch(btn.dataset.branch);
    });
  });
  document.querySelectorAll('#kindTabs .tab').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.tab = btn.dataset.tab === 'capes' ? 'capes' : 'skins';
      renderCatalog();
    });
  });

  let searchTimer = 0;
  $('catalogSearch').addEventListener('input', (e) => {
    state.filter = e.target.value || '';
    clearTimeout(searchTimer);
    searchTimer = setTimeout(renderCatalog, 180);
  });

  $('lookupForm').addEventListener('submit', async (e) => {
    e.preventDefault();
    const raw = $('lookupNick').value.trim();
    const status = $('lookupStatus');
    if (!raw) { setMsg(status, 'Введите ник игрока, UUID или ссылку на профиль NameMC.', 'err'); return; }
    if (!parseLookupInput(raw)) {
      setMsg(status, 'Не похоже ни на ник (1–16 символов: латиница, цифры, подчёркивание), ни на UUID, ни на ссылку namemc.com/profile/….', 'err');
      return;
    }
    $('lookupBtn').disabled = true;
    setMsg(status, 'Ищем профиль в Mojang API (как NameMC)…', '');
    try {
      lookupData = await lookupProfile(raw);
      renderLookupResult();
      setMsg(status, lookupData.skin
        ? 'Профиль найден: ' + lookupData.name + '. Модель можно повернуть мышкой, PNG — кнопками «Скачать».'
        : 'Профиль найден, но скин у игрока не установлен.', lookupData.skin ? 'ok' : '');
    } catch (err) {
      lookupData = null;
      renderLookupResult();
      setMsg(status, (err && err.message) || 'Не удалось найти игрока. Проверьте интернет.', 'err');
    } finally {
      $('lookupBtn').disabled = false;
    }
  });

  initPublish();

  document.querySelectorAll('[data-copy]').forEach((btn) => copyButton(btn, btn.dataset.copy));

  renderAuthZone();
  renderCabinet();
  updateBranchUi();
  $('pubBranch').value = state.branch;
  renderCatalog();
  refreshStats();
  updateHero(state.branch);
}

if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
else init();

})();
