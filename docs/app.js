(() => {
  'use strict';

  // =========================================================================
  // 1. COPY BUTTONS
  // =========================================================================
  document.querySelectorAll('.copy-btn[data-copy]').forEach((btn) => {
    btn.addEventListener('click', () => {
      navigator.clipboard?.writeText(btn.dataset.copy);
      const orig = btn.textContent;
      btn.textContent = 'Copied!';
      setTimeout(() => (btn.textContent = orig), 1400);
    });
  });

  // =========================================================================
  // 2. INTERACTIVE SPLIT-SCREEN UPSCALING / RCAS / MIP-BIAS / REACTIVE CANVAS
  // =========================================================================
  const stage = document.getElementById('compare-stage');
  const canvas = document.getElementById('compare-canvas');
  const ctx = canvas.getContext('2d');
  const handle = document.getElementById('split-handle');

  const offLow = document.createElement('canvas');
  const offLowCtx = offLow.getContext('2d');
  const offHigh = document.createElement('canvas');
  offHigh.width = canvas.width;
  offHigh.height = canvas.height;
  const offHighCtx = offHigh.getContext('2d');

  const state = {
    split: 0.5,
    mode: 'Quality',
    ratio: 1.5,
    rcas: 0.8,
    mipBias: true,
    reactive: true,
    time: 0,
    dragging: false
  };

  const particles = Array.from({ length: 22 }, (_, i) => ({
    x: (i * 57) % 1120,
    y: 120 + ((i * 73) % 280),
    vx: 120 + (i % 5) * 45,
    size: 3 + (i % 4) * 1.4,
    hue: i % 2 === 0 ? '#fb923c' : '#38bdf8'
  }));

  function drawScene(c, w, h, opts) {
    const scaleX = w / 1120;
    const scaleY = h / 540;
    c.save();
    c.scale(scaleX, scaleY);

    // Sky gradient
    const sky = c.createLinearGradient(0, 0, 0, 320);
    sky.addColorStop(0, '#090d1a');
    sky.addColorStop(0.55, '#1b1630');
    sky.addColorStop(1, '#3b1d2e');
    c.fillStyle = sky;
    c.fillRect(0, 0, 1120, 320);

    // Volumetric sun / moon glow
    const sunGrad = c.createRadialGradient(560, 220, 10, 560, 220, 230);
    sunGrad.addColorStop(0, '#fef08a');
    sunGrad.addColorStop(0.25, 'rgba(249,115,22,0.75)');
    sunGrad.addColorStop(0.65, 'rgba(239,68,68,0.18)');
    sunGrad.addColorStop(1, 'rgba(0,0,0,0)');
    c.fillStyle = sunGrad;
    c.fillRect(280, 0, 560, 340);

    // Distant city towers + crisp window grids
    const towers = [
      [40, 145, 95, 175], [150, 110, 110, 210], [275, 160, 80, 160],
      [740, 120, 120, 200], [875, 95, 105, 225], [995, 150, 95, 170]
    ];
    towers.forEach(([x, y, tw, th], idx) => {
      c.fillStyle = idx % 2 === 0 ? '#111625' : '#151b2d';
      c.fillRect(x, y, tw, th);
      c.strokeStyle = opts.crisp ? 'rgba(255,255,255,0.22)' : 'rgba(255,255,255,0.08)';
      c.lineWidth = opts.crisp ? 1.2 : 2;
      c.strokeRect(x, y, tw, th);

      // Fine lit windows (shows upscaling + RCAS edge recovery clearly!)
      const step = 11;
      for (let wy = y + 10; wy < y + th - 10; wy += step) {
        for (let wx = x + 8; wx < x + tw - 8; wx += step) {
          if (((wx * 7 + wy * 13 + idx) % 5) !== 0) {
            c.fillStyle = ((wx + wy) % 3 === 0) ? 'rgba(251,146,60,0.85)' : 'rgba(147,197,253,0.75)';
            c.fillRect(wx, wy, opts.crisp ? 5 : 4, opts.crisp ? 4 : 3);
          }
        }
      }
    });

    // Thin overhead cables & wire fence (classic temporal anti-aliasing stress test)
    c.strokeStyle = opts.crisp ? 'rgba(226,232,240,0.68)' : 'rgba(226,232,240,0.32)';
    c.lineWidth = opts.crisp ? 1.1 : 1.8;
    for (let i = 0; i < 4; i++) {
      c.beginPath();
      c.moveTo(0, 65 + i * 18);
      c.quadraticCurveTo(560, 125 + i * 24, 1120, 55 + i * 16);
      c.stroke();
    }

    // Perspective textured road / floor (demonstrates Auto Texture Mip-Bias!)
    const ground = c.createLinearGradient(0, 320, 0, 540);
    ground.addColorStop(0, '#121521');
    ground.addColorStop(1, '#090b12');
    c.fillStyle = ground;
    c.fillRect(0, 320, 1120, 220);

    const mipSharpness = opts.mipBias ? (0.45 + opts.rcas * 0.45) : 0.16;
    c.strokeStyle = `rgba(249, 115, 22, ${mipSharpness})`;
    c.lineWidth = opts.mipBias ? 1.15 : 2.6;
    for (let i = -14; i <= 14; i++) {
      c.beginPath();
      c.moveTo(560 + i * 24, 320);
      c.lineTo(560 + i * 135, 540);
      c.stroke();
    }
    for (let row = 0; row < 14; row++) {
      const t = Math.pow(row / 13, 1.85);
      const y = 322 + t * 218;
      c.strokeStyle = `rgba(255, 255, 255, ${mipSharpness * (0.25 + t * 0.55)})`;
      c.beginPath();
      c.moveTo(0, y);
      c.lineTo(1120, y);
      c.stroke();
    }

    // Crisp neon sign with fine text (tests RCAS + Mip-Bias readability)
    c.fillStyle = 'rgba(12, 16, 28, 0.9)';
    c.fillRect(425, 240, 270, 56);
    c.strokeStyle = '#ef4444';
    c.lineWidth = 2;
    c.strokeRect(425, 240, 270, 56);
    c.fillStyle = '#fff';
    c.font = '700 18px "JetBrains Mono", monospace';
    c.textAlign = 'center';
    c.fillText('FIDELITYFX FSR 4.1.1', 560, 266);
    c.fillStyle = '#fdba74';
    c.font = '500 11px "JetBrains Mono", monospace';
    c.fillText('UNITY 6 · DX12 · VULKAN · RCAS', 560, 284);

    // Moving emissive particles (tests Auto Reactive Mask ghosting removal!)
    particles.forEach((p) => {
      const px = (p.x + state.time * p.vx) % 1140 - 10;
      const py = p.y + Math.sin(state.time * 3 + p.x) * 14;
      if (!opts.reactive) {
        // Simulated temporal ghosting smears when reactive mask is OFF
        for (let g = 1; g <= 5; g++) {
          c.globalAlpha = 0.24 / g;
          c.fillStyle = p.hue;
          c.beginPath();
          c.arc(px - g * 11, py, p.size * 1.15, 0, Math.PI * 2);
          c.fill();
        }
        c.globalAlpha = 1;
      }
      c.fillStyle = p.hue;
      c.beginPath();
      c.arc(px, py, p.size, 0, Math.PI * 2);
      c.fill();
    });

    // Subtle RCAS micro-contrast boost overlay on crisp side
    if (opts.crisp && opts.rcas > 0.05) {
      c.globalCompositeOperation = 'overlay';
      c.fillStyle = `rgba(255, 255, 255, ${opts.rcas * 0.09})`;
      c.fillRect(0, 0, 1120, 540);
      c.globalCompositeOperation = 'source-over';
    }

    c.restore();
  }

  function updateMetrics() {
    const rw = Math.round(1920 / state.ratio);
    const rh = Math.round(1080 / state.ratio);
    const saved = Math.round((1 - (rw * rh) / (1920 * 1080)) * 100);
    const gain = Math.round((state.ratio - 1) * 95);
    const mip = state.ratio > 1.01 ? (-Math.log2(state.ratio)).toFixed(2) : '0.00';

    document.getElementById('metric-render').textContent = `${rw} × ${rh}`;
    document.getElementById('metric-saved').textContent = `${saved}%`;
    document.getElementById('metric-gain').textContent = gain > 0 ? `+${gain}% FPS` : 'Native AA';
    document.getElementById('rcas-val').textContent = state.rcas.toFixed(2);
    document.getElementById('mipbias-val').textContent = mip;

    document.getElementById('left-badge-sub').textContent =
      `${rw}×${rh} Bilinear · Soft Mips · Particle Ghosting`;
    document.getElementById('right-badge-title').textContent =
      `OpenFSR (${state.mode} ${state.ratio.toFixed(1)}×)`;
    document.getElementById('right-badge-sub').textContent =
      `1920×1080 · RCAS ${state.rcas.toFixed(2)} · Mip ${state.mipBias ? mip : 'Off'} · Reactive ${state.reactive ? 'On' : 'Off'}`;
  }

  function renderCompare() {
    const w = canvas.width;
    const h = canvas.height;
    // Left side: simulate lower internal resolution upscaled softly
    const pixelFactor = Math.max(1.2, state.ratio * 1.45);
    const lw = Math.max(120, Math.round(w / pixelFactor));
    const lh = Math.max(60, Math.round(h / pixelFactor));
    if (offLow.width !== lw || offLow.height !== lh) {
      offLow.width = lw;
      offLow.height = lh;
    }

    drawScene(offLowCtx, lw, lh, { crisp: false, rcas: 0, mipBias: false, reactive: false });
    drawScene(offHighCtx, w, h, {
      crisp: true,
      rcas: state.rcas,
      mipBias: state.mipBias,
      reactive: state.reactive
    });

    const splitX = Math.round(w * state.split);
    ctx.clearRect(0, 0, w, h);

    // Draw Left (Low-Res Bilinear)
    ctx.save();
    ctx.beginPath();
    ctx.rect(0, 0, splitX, h);
    ctx.clip();
    ctx.imageSmoothingEnabled = true;
    ctx.drawImage(offLow, 0, 0, lw, lh, 0, 0, w, h);
    ctx.restore();

    // Draw Right (FSR Reconstructed)
    ctx.save();
    ctx.beginPath();
    ctx.rect(splitX, 0, w - splitX, h);
    ctx.clip();
    ctx.drawImage(offHigh, 0, 0);
    ctx.restore();
  }

  function setSplitFromEvent(e) {
    const rect = stage.getBoundingClientRect();
    const clientX = e.touches ? e.touches[0].clientX : e.clientX;
    state.split = Math.max(0.05, Math.min(0.95, (clientX - rect.left) / rect.width));
    handle.style.left = `${state.split * 100}%`;
  }
  stage.addEventListener('mousedown', (e) => { state.dragging = true; setSplitFromEvent(e); });
  window.addEventListener('mousemove', (e) => { if (state.dragging) setSplitFromEvent(e); });
  window.addEventListener('mouseup', () => { state.dragging = false; });
  stage.addEventListener('touchstart', (e) => { state.dragging = true; setSplitFromEvent(e); }, { passive: true });
  window.addEventListener('touchmove', (e) => { if (state.dragging) setSplitFromEvent(e); }, { passive: true });
  window.addEventListener('touchend', () => { state.dragging = false; });

  document.querySelectorAll('#quality-pills .pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#quality-pills .pill').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      state.mode = btn.dataset.mode;
      state.ratio = parseFloat(btn.dataset.ratio);
      updateMetrics();
    });
  });
  document.getElementById('rcas-slider').addEventListener('input', (e) => {
    state.rcas = parseFloat(e.target.value);
    updateMetrics();
  });
  document.getElementById('toggle-mipbias').addEventListener('change', (e) => {
    state.mipBias = e.target.checked;
    updateMetrics();
  });
  document.getElementById('toggle-reactive').addEventListener('change', (e) => {
    state.reactive = e.target.checked;
    updateMetrics();
  });
  updateMetrics();

  // =========================================================================
  // 3. FRAME GENERATION + HUD-LESS UI LIVE DEMO CANVAS
  // =========================================================================
  const fgCanvas = document.getElementById('fg-canvas');
  const fgCtx = fgCanvas.getContext('2d');
  let fgEnabled = true;
  let hudlessEnabled = true;
  document.getElementById('toggle-fg-active').addEventListener('change', (e) => (fgEnabled = e.target.checked));
  document.getElementById('toggle-hudless').addEventListener('change', (e) => (hudlessEnabled = e.target.checked));

  function renderFrameGen(t) {
    const w = fgCanvas.width, h = fgCanvas.height;
    fgCtx.fillStyle = '#070910';
    fgCtx.fillRect(0, 0, w, h);

    // Top half: 60 FPS Native (stepped motion); Bottom half: 120 FPS FG (smooth motion)
    const lanes = [
      { y: 0, lh: h / 2, label: '60 FPS Native (Real Frames Only)', fps: 60, smooth: false, color: '#60a5fa' },
      { y: h / 2, lh: h / 2, label: fgEnabled ? '120 FPS AMD Frame Gen (Real + Generated)' : '60 FPS (Frame Gen Disabled)', fps: fgEnabled ? 120 : 60, smooth: fgEnabled, color: '#fb923c' }
    ];

    lanes.forEach((lane, idx) => {
      fgCtx.save();
      fgCtx.beginPath();
      fgCtx.rect(0, lane.y, w, lane.lh);
      fgCtx.clip();

      // Quantize motion on 60 FPS lane to visibly illustrate frame stepping vs 2x interpolation
      const animT = lane.smooth ? t : Math.floor(t * 16) / 16;
      const offset = (animT * 190) % 70;
      fgCtx.strokeStyle = 'rgba(255,255,255,0.08)';
      for (let x = -70; x < w + 70; x += 70) {
        fgCtx.beginPath();
        fgCtx.moveTo(x - offset, lane.y);
        fgCtx.lineTo(x - offset, lane.y + lane.lh);
        fgCtx.stroke();
      }

      // Moving orb
      const orbX = 40 + ((animT * 210) % (w - 80));
      const orbY = lane.y + lane.lh * 0.56;
      const grad = fgCtx.createRadialGradient(orbX, orbY, 2, orbX, orbY, 22);
      grad.addColorStop(0, '#fff');
      grad.addColorStop(0.4, lane.color);
      grad.addColorStop(1, 'rgba(0,0,0,0)');
      fgCtx.fillStyle = grad;
      fgCtx.beginPath();
      fgCtx.arc(orbX, orbY, 22, 0, Math.PI * 2);
      fgCtx.fill();

      // Center Screen-Space Crosshair (demonstrates HUD-less UI Composition!)
      const wobble = (idx === 1 && fgEnabled && !hudlessEnabled) ? Math.sin(t * 48) * 3.8 : 0;
      const cx = w / 2 + wobble;
      const cy = lane.y + lane.lh * 0.56;
      fgCtx.strokeStyle = (idx === 1 && fgEnabled && !hudlessEnabled) ? 'rgba(250,204,21,0.75)' : '#22c55e';
      fgCtx.lineWidth = 1.6;
      fgCtx.beginPath();
      fgCtx.moveTo(cx - 10, cy); fgCtx.lineTo(cx + 10, cy);
      fgCtx.moveTo(cx, cy - 10); fgCtx.lineTo(cx, cy + 10);
      fgCtx.stroke();
      fgCtx.beginPath();
      fgCtx.arc(cx, cy, 5, 0, Math.PI * 2);
      fgCtx.stroke();

      // Label
      fgCtx.fillStyle = '#e2e8f0';
      fgCtx.font = '600 11px "JetBrains Mono", monospace';
      fgCtx.fillText(lane.label, 12, lane.y + 20);

      fgCtx.restore();
    });

    fgCtx.strokeStyle = 'rgba(255,255,255,0.16)';
    fgCtx.beginPath();
    fgCtx.moveTo(0, h / 2);
    fgCtx.lineTo(w, h / 2);
    fgCtx.stroke();
  }

  // =========================================================================
  // 4. AUTO TARGET-FPS DRS LIVE GRAPH SIMULATOR
  // =========================================================================
  const drsCanvas = document.getElementById('drs-canvas');
  const drsCtx = drsCanvas.getContext('2d');
  let drsEnabled = true;
  let combatSpikeTimer = 0;
  let drsRatio = 1.15;
  const fpsHistory = Array(90).fill(60);
  const ratioHistory = Array(90).fill(1.15);

  document.getElementById('toggle-drs-enabled').addEventListener('change', (e) => (drsEnabled = e.target.checked));
  document.getElementById('btn-combat-spike').addEventListener('click', () => { combatSpikeTimer = 3.2; });

  function stepDrs(dt) {
    if (combatSpikeTimer > 0) combatSpikeTimer = Math.max(0, combatSpikeTimer - dt);
    const baseLoadMs = combatSpikeTimer > 0 ? 29.5 : 15.2;
    const gpuWorkScale = 1 / Math.pow(drsEnabled ? drsRatio : 1.0, 1.35);
    const frameMs = Math.max(8, baseLoadMs * gpuWorkScale + (Math.random() - 0.5) * 0.6);
    const fps = Math.min(120, 1000 / frameMs);

    if (drsEnabled) {
      if (frameMs > 17.8) drsRatio = Math.min(2.0, drsRatio + dt * 1.1);
      else if (frameMs < 15.3) drsRatio = Math.max(1.0, drsRatio - dt * 0.35);
    } else {
      drsRatio = 1.0;
    }

    fpsHistory.push(fps);
    if (fpsHistory.length > 90) fpsHistory.shift();
    ratioHistory.push(drsRatio);
    if (ratioHistory.length > 90) ratioHistory.shift();
  }

  function renderDrs() {
    const w = drsCanvas.width, h = drsCanvas.height;
    drsCtx.fillStyle = '#070910';
    drsCtx.fillRect(0, 0, w, h);

    // 60 FPS target dashed line
    const targetY = h - (60 / 100) * (h - 46) - 18;
    drsCtx.setLineDash([5, 5]);
    drsCtx.strokeStyle = 'rgba(34,197,94,0.5)';
    drsCtx.beginPath();
    drsCtx.moveTo(0, targetY);
    drsCtx.lineTo(w, targetY);
    drsCtx.stroke();
    drsCtx.setLineDash([]);

    // Draw FPS line
    drsCtx.strokeStyle = '#22c55e';
    drsCtx.lineWidth = 2.2;
    drsCtx.beginPath();
    fpsHistory.forEach((f, i) => {
      const x = (i / (fpsHistory.length - 1)) * w;
      const y = h - (Math.min(100, f) / 100) * (h - 46) - 18;
      if (i === 0) drsCtx.moveTo(x, y); else drsCtx.lineTo(x, y);
    });
    drsCtx.stroke();

    // Draw Upscale Ratio line (1.0x - 2.0x)
    drsCtx.strokeStyle = '#fb923c';
    drsCtx.lineWidth = 2;
    drsCtx.beginPath();
    ratioHistory.forEach((r, i) => {
      const x = (i / (ratioHistory.length - 1)) * w;
      const y = h - ((r - 0.8) / 1.5) * (h - 60) - 14;
      if (i === 0) drsCtx.moveTo(x, y); else drsCtx.lineTo(x, y);
    });
    drsCtx.stroke();

    // Readout overlay
    const curFps = fpsHistory[fpsHistory.length - 1];
    drsCtx.fillStyle = '#e2e8f0';
    drsCtx.font = '600 11px "JetBrains Mono", monospace';
    drsCtx.fillText(`FPS: ${curFps.toFixed(0)}   |   Upscale Ratio: ${drsRatio.toFixed(2)}x   ${combatSpikeTimer > 0 ? '[HEAVY COMBAT LOAD]' : '[Normal Load]'}`, 12, 22);
    drsCtx.fillStyle = '#86efac';
    drsCtx.fillText('— Live FPS (Target 60)', 12, h - 8);
    drsCtx.fillStyle = '#fdba74';
    drsCtx.fillText('— Custom Upscale Ratio', 190, h - 8);
  }

  // Main animation loop
  let lastTs = performance.now();
  let drsAccum = 0;
  function tick(now) {
    const dt = Math.min(0.05, (now - lastTs) / 1000);
    lastTs = now;
    state.time += dt;
    drsAccum += dt;
    if (drsAccum >= 0.06) {
      stepDrs(drsAccum);
      drsAccum = 0;
    }
    renderCompare();
    renderFrameGen(state.time);
    renderDrs();
    requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);

  // =========================================================================
  // 5. VISUAL HOW-TO-USE PIPELINE GUIDE
  // =========================================================================
  const guideData = {
    urp: [
      {
        num: '01',
        title: 'Install via Package Manager',
        desc: 'Open Window → Package Manager → + → Add package from git URL, paste the repo URL, and set Direct3D 12 (or Vulkan) at the top of Player Settings.',
        rows: [
          ['Package', 'com.openfsr3.unity6.urp', 'ui-hl'],
          ['Graphics API', 'Direct3D 12 / Vulkan', 'ui-tag'],
          ['URP Asset MSAA', 'Disabled', 'ui-tag']
        ]
      },
      {
        num: '02',
        title: 'Add FSR3 Renderer Feature',
        desc: 'Select your URP Renderer Asset (e.g. PC_Renderer) → Add Renderer Feature → FSR3 Renderer Feature. Disable Camera TAA.',
        rows: [
          ['Renderer Feature', 'FSR3 Renderer Feature', 'ui-hl'],
          ['Quality Mode', 'Quality (1.5×)', 'ui-tag'],
          ['Auto Reactive Mask', 'Optional (Particles)', '']
        ]
      },
      {
        num: '03',
        title: 'One-Click Camera Setup',
        desc: 'Click Tools → AMD FidelityFX FSR 3 → Setup Main Camera (Auto-Detect Pipeline). For Frame Gen, check Enable Frame Generation and build Win64 DX12.',
        rows: [
          ['Main Camera', '+ FSR3CameraJitter', 'ui-hl'],
          ['Optional Sharpness', '+ FSR3MipBiasController', 'ui-tag'],
          ['Build Proxy', 'Auto-Deployed (if FG On)', 'ui-tag']
        ]
      }
    ],
    builtin: [
      {
        num: '01',
        title: 'Install — Zero URP Required',
        desc: 'OpenFSR3 has zero hard SRP dependencies. Install via UPM Git URL or ZIP directly into any Built-in Render Pipeline Unity 6 project.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.Runtime', 'ui-hl'],
          ['SRP References', '0 (Pure Built-in)', 'ui-tag'],
          ['Graphics API', 'DX12 / Vulkan / DX11', 'ui-tag']
        ]
      },
      {
        num: '02',
        title: 'One-Click Main Camera Setup',
        desc: 'Click Tools → AMD FidelityFX FSR 3 → Setup Main Camera. It automatically adds FSR3BuiltInCamera + FSR3CameraJitter and assigns all 3 Compute Shaders.',
        rows: [
          ['Camera Component', 'FSR3BuiltInCamera', 'ui-hl'],
          ['Depth & Motion', 'Auto Enabled', 'ui-tag'],
          ['MSAA', 'Auto Disabled', 'ui-tag']
        ]
      },
      {
        num: '03',
        title: 'Tune Quality & Build',
        desc: 'Pick Quality/Balanced/Performance on FSR3BuiltInCamera, or control it at runtime via FSR3.SetQualityMode(...). Frame Gen activates automatically in Win64 DX12 builds.',
        rows: [
          ['Runtime API', 'FSR3.SetQualityMode()', 'ui-hl'],
          ['Dynamic Scaling', 'FSR3DynamicResolution', 'ui-tag'],
          ['DX11 Fallback', 'Automatic Compute', 'ui-tag']
        ]
      }
    ],
    hdrp: [
      {
        num: '01',
        title: 'Install into HDRP 17+ Project',
        desc: 'Unity automatically compiles AMD.FidelityFX.FSR3.HDRP via versionDefines when com.unity.render-pipelines.high-definition 17+ is present.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.HDRP', 'ui-hl'],
          ['Define Constraint', 'OPENFSR3_HDRP', 'ui-tag'],
          ['Graphics API', 'Direct3D 12 / Vulkan', 'ui-tag']
        ]
      },
      {
        num: '02',
        title: 'Add Global CustomPassVolume',
        desc: 'Create a Custom Pass Volume (Is Global = true, Injection Point = BeforePostProcess) and add FSR3HDRPCustomPass.',
        rows: [
          ['Injection Point', 'BeforePostProcess', 'ui-hl'],
          ['Custom Pass', 'FSR3HDRPCustomPass', 'ui-hl'],
          ['Tex2DArray Slice 0', 'Format-Matched Auto', 'ui-tag']
        ]
      },
      {
        num: '03',
        title: 'Attach Jitter & Enjoy FSR 4 / FG',
        desc: 'Run Tools → AMD FidelityFX FSR 3 → Setup Main Camera to attach FSR3CameraJitter. Upgrade to SDK v2.4.0 via Tools menu for ML FSR 4 + FG 4.0.2.',
        rows: [
          ['Main Camera', '+ FSR3CameraJitter', 'ui-hl'],
          ['SDK v2.4.0', 'ML FSR 4.1.1 + FG 4.0.2', 'ui-tag'],
          ['Runtime API', 'FSR3.* Unified API', 'ui-tag']
        ]
      }
    ]
  };

  const guideContainer = document.getElementById('guide-steps');
  function renderGuide(pipe) {
    guideContainer.innerHTML = guideData[pipe].map((s) => `
      <div class="step-card">
        <div class="step-num">${s.num}</div>
        <h3>${s.title}</h3>
        <p>${s.desc}</p>
        <div class="unity-ui-mock">
          ${s.rows.map(([k, v, cls]) => `<div class="ui-row"><span>${k}</span><span class="${cls}">${v}</span></div>`).join('')}
        </div>
      </div>
    `).join('');
  }
  document.querySelectorAll('#pipeline-tabs .tab-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#pipeline-tabs .tab-btn').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      renderGuide(btn.dataset.pipeline);
    });
  });
  renderGuide('urp');

  // =========================================================================
  // 6. INTERACTIVE 1-LINE RUNTIME API TABS
  // =========================================================================
  const apiSnippets = {
    quality: `using AMD.FidelityFX.FSR3;

// Switch quality preset at runtime (Built-in, URP, or HDRP)
FSR3.SetQualityMode(FSR3QualityMode.Balanced);

// Tune AMD RCAS sharpening (0.0 = soft, 1.0 = sharpest)
FSR3.SetSharpness(0.8f);
FSR3.SetRCAS(true);`,
    fg: `using AMD.FidelityFX.FSR3;

// Toggle AMD Frame Generation (Windows DX12 Standalone)
FSR3.SetFrameGeneration(true);

// Keep Screen-Space Overlay HUD & crosshairs crisp
FSR3.SetHudlessUiComposition(true);`,
    reactive: `using AMD.FidelityFX.FSR3;

// Eliminate ghosting on particles, water & glass (DX12, Vulkan & DX11)
FSR3.SetAutoReactiveMask(true, scale: 0.5f);

// Call on camera teleports or scene cuts
FSR3.ResetHistory();`,
    telemetry: `using AMD.FidelityFX.FSR3;

// Query exact live AMD provider version (zero-GC cached)
string upscaler = FSR3.ActiveUpscalerVersion; // e.g. "4.1.1" or "3.1.5"
string frameGen = FSR3.ActiveFrameGenVersion; // e.g. "4.0.2" or "3.1.6"
bool isRedstone = FSR3.IsAmdSdk2Active;
float liveFps   = FSR3.LiveFps;`
  };
  const apiCodeEl = document.getElementById('api-code');
  const copyApiBtn = document.getElementById('copy-api-btn');
  function setApiTab(key) {
    apiCodeEl.textContent = apiSnippets[key];
  }
  document.querySelectorAll('#api-tabs .code-tab').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#api-tabs .code-tab').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      setApiTab(btn.dataset.api);
    });
  });
  copyApiBtn.addEventListener('click', () => {
    navigator.clipboard?.writeText(apiCodeEl.textContent);
    copyApiBtn.textContent = 'Copied!';
    setTimeout(() => (copyApiBtn.textContent = 'Copy'), 1400);
  });
  setApiTab('quality');

  // =========================================================================
  // 7. MINIATURE SAMPLES HUD INTERACTION
  // =========================================================================
  let hudMode = 'Quality';
  let hudFg = true;
  const hudFpsMap = { Quality: 63, Balanced: 72, Performance: 84 };
  function updateMiniHud() {
    const base = hudFpsMap[hudMode];
    const fps = hudFg ? base * 2 : base;
    document.getElementById('hud-fps').textContent = `${fps.toFixed(1)} FPS (${(1000 / fps).toFixed(2)} ms)`;
    const fgEl = document.getElementById('hud-fg');
    fgEl.textContent = hudFg ? 'ACTIVE (4.0.2)' : 'Inactive';
    fgEl.className = hudFg ? 'green-txt' : '';
  }
  document.querySelectorAll('#mini-hud-modes button').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#mini-hud-modes button').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      hudMode = btn.dataset.q;
      updateMiniHud();
    });
  });
  document.getElementById('mini-hud-fg').addEventListener('change', (e) => {
    hudFg = e.target.checked;
    updateMiniHud();
  });

  // =========================================================================
  // 8. GPU COMPATIBILITY VENDOR FILTER
  // =========================================================================
  document.querySelectorAll('#gpu-filters .pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#gpu-filters .pill').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      const v = btn.dataset.vendor;
      document.querySelectorAll('#gpu-tbody tr').forEach((tr) => {
        tr.style.display = (v === 'all' || tr.dataset.vendor === v) ? '' : 'none';
      });
    });
  });
})();
