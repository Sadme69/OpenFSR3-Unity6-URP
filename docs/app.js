(() => {
  'use strict';

  // 21st.dev Spotlight Hover Tracking
  document.querySelectorAll('.spotlight-card').forEach((card) => {
    card.addEventListener('mousemove', (e) => {
      const r = card.getBoundingClientRect();
      card.style.setProperty('--mx', `${e.clientX - r.left}px`);
      card.style.setProperty('--my', `${e.clientY - r.top}px`);
    });
  });

  // Copy Buttons
  document.querySelectorAll('.copy-btn[data-copy]').forEach((btn) => {
    btn.addEventListener('click', () => {
      navigator.clipboard?.writeText(btn.dataset.copy);
      const orig = btn.textContent;
      btn.textContent = 'Copied!';
      setTimeout(() => (btn.textContent = orig), 1400);
    });
  });

  // =========================================================================
  // 1. REAL UNITY 6 IMAGE BEFORE/AFTER COMPARISON SLIDER
  // =========================================================================
  const stage = document.getElementById('compare-stage');
  const leftClip = document.getElementById('left-clip');
  const handle = document.getElementById('split-handle');
  const imgLow = document.getElementById('img-low');
  const imgFsr = document.getElementById('img-fsr');
  const rcasMatrix = document.getElementById('rcas-matrix');
  const zoomBtn = document.getElementById('toggle-zoom');
  const zoomLabel = document.getElementById('zoom-label');

  const cmp = {
    split: 0.5,
    mode: 'Quality',
    ratio: 1.5,
    rcas: 0.8,
    mipBias: true,
    reactive: true,
    zoomed: false,
    dragging: false
  };

  function updateCompareVisuals() {
    const rw = Math.round(1920 / cmp.ratio);
    const rh = Math.round(1080 / cmp.ratio);
    const saved = Math.round((1 - (rw * rh) / (1920 * 1080)) * 100);
    const gain = Math.round((cmp.ratio - 1) * 95);
    const mip = cmp.ratio > 1.01 ? (-Math.log2(cmp.ratio)).toFixed(2) : '0.00';

    // Left (Raw Low-Res Bilinear): blur scales realistically with downscale ratio
    const lowBlur = Math.max(0.6, (cmp.ratio - 0.85) * 2.4);
    imgLow.style.filter = `blur(${lowBlur.toFixed(2)}px) saturate(0.92) contrast(0.95)`;

    // Right (OpenFSR3/4): RCAS sharpening kernel + Mip-Bias micro-detail
    const k = (cmp.rcas * 0.34).toFixed(3);
    const center = (1 + 4 * parseFloat(k)).toFixed(3);
    rcasMatrix.setAttribute('kernelMatrix', `0 -${k} 0 -${k} ${center} -${k} 0 -${k} 0`);

    const fsrBlur = cmp.mipBias ? 0 : Math.max(0, (cmp.ratio - 1) * 0.55);
    const fsrContrast = 1 + cmp.rcas * 0.08 + (cmp.mipBias ? 0.03 : 0);
    const useSvgSharpen = cmp.rcas > 0.05 ? 'url(#rcas-filter) ' : '';
    imgFsr.style.filter = `${useSvgSharpen}blur(${fsrBlur.toFixed(2)}px) contrast(${fsrContrast.toFixed(2)})`;

    document.getElementById('metric-render').textContent = `${rw} × ${rh}`;
    document.getElementById('metric-saved').textContent = `${saved}%`;
    document.getElementById('metric-gain').textContent = gain > 0 ? `+${gain}% FPS` : 'Native AA';
    document.getElementById('rcas-val').textContent = cmp.rcas.toFixed(2);
    document.getElementById('mipbias-val').textContent = mip;

    document.getElementById('left-badge-sub').textContent =
      `${rw}×${rh} Bilinear · Soft Mips · No RCAS`;
    document.getElementById('right-badge-title').textContent =
      `OpenFSR (${cmp.mode} ${cmp.ratio.toFixed(1)}×)`;
    document.getElementById('right-badge-sub').textContent =
      `1920×1080 · RCAS ${cmp.rcas.toFixed(2)} · Mip ${cmp.mipBias ? mip : 'Off'} · Reactive ${cmp.reactive ? 'On' : 'Off'}`;
  }

  function setSplit(e) {
    const rect = stage.getBoundingClientRect();
    const cx = e.touches ? e.touches[0].clientX : e.clientX;
    cmp.split = Math.max(0.04, Math.min(0.96, (cx - rect.left) / rect.width));
    const pct = (cmp.split * 100).toFixed(2);
    handle.style.left = `${pct}%`;
    leftClip.style.clipPath = `inset(0 ${(100 - cmp.split * 100).toFixed(2)}% 0 0)`;
  }

  stage.addEventListener('mousedown', (e) => { cmp.dragging = true; setSplit(e); });
  window.addEventListener('mousemove', (e) => { if (cmp.dragging) setSplit(e); });
  window.addEventListener('mouseup', () => { cmp.dragging = false; });
  stage.addEventListener('touchstart', (e) => { cmp.dragging = true; setSplit(e); }, { passive: true });
  window.addEventListener('touchmove', (e) => { if (cmp.dragging) setSplit(e); }, { passive: true });
  window.addEventListener('touchend', () => { cmp.dragging = false; });

  document.querySelectorAll('#quality-pills .q-pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#quality-pills .q-pill').forEach((b) => {
        b.classList.remove('active', 'bg-zinc-100', 'text-zinc-950', 'font-semibold');
        b.classList.add('text-zinc-400', 'font-medium');
      });
      btn.classList.add('active', 'bg-zinc-100', 'text-zinc-950', 'font-semibold');
      btn.classList.remove('text-zinc-400', 'font-medium');
      cmp.mode = btn.dataset.mode;
      cmp.ratio = parseFloat(btn.dataset.ratio);
      updateCompareVisuals();
    });
  });

  document.getElementById('rcas-slider').addEventListener('input', (e) => {
    cmp.rcas = parseFloat(e.target.value);
    updateCompareVisuals();
  });
  document.getElementById('toggle-mipbias').addEventListener('change', (e) => {
    cmp.mipBias = e.target.checked;
    updateCompareVisuals();
  });
  document.getElementById('toggle-reactive').addEventListener('change', (e) => {
    cmp.reactive = e.target.checked;
    updateCompareVisuals();
  });
  zoomBtn.addEventListener('click', () => {
    cmp.zoomed = !cmp.zoomed;
    imgLow.classList.toggle('zoomed', cmp.zoomed);
    imgFsr.classList.toggle('zoomed', cmp.zoomed);
    zoomLabel.textContent = `2× Detail Zoom: ${cmp.zoomed ? 'On' : 'Off'}`;
  });
  updateCompareVisuals();

  // =========================================================================
  // 2. VISUAL UNITY 6 HOW-TO-USE GUIDE (REAL UNITY EDITOR SCREENSHOTS)
  // =========================================================================
  const guides = {
    urp: [
      {
        title: '1. Install via Unity Package Manager',
        desc: 'Open Window → Package Manager → + → Add package from git URL, paste the repo URL, and place Direct3D 12 (or Vulkan) at the top of Player Settings.',
        rows: [
          ['Menu', 'Window → Package Manager → +'],
          ['Graphics API', 'Direct3D 12 / Vulkan'],
          ['URP Asset MSAA', 'Disabled']
        ]
      },
      {
        title: '2. Add FSR3 Renderer Feature',
        desc: 'Select your URP Renderer Asset (e.g. PC_High_Renderer) → Add Renderer Feature → FSR3 Renderer Feature. Disable Camera TAA.',
        rows: [
          ['Feature', 'FSR3 Renderer Feature'],
          ['Quality Mode', 'Quality (1.5×)'],
          ['Auto Reactive', 'Optional (Particles/Water)']
        ]
      },
      {
        title: '3. Auto-Setup Camera & Run',
        desc: 'Run Tools → AMD FidelityFX FSR 3 → Setup Main Camera. Optionally import Samples~/InGameSettingsUI and enable Frame Generation for DX12 builds.',
        rows: [
          ['Main Camera', '+ FSR3CameraJitter'],
          ['Sharp Textures', '+ FSR3MipBiasController'],
          ['DX12 Build', 'Auto-Deploys dxgi.dll (if FG On)']
        ]
      }
    ],
    builtin: [
      {
        title: '1. Install with Zero SRP Dependencies',
        desc: 'Add via UPM Git URL into any Built-in Render Pipeline Unity 6 project. Only AMD.FidelityFX.FSR3.Runtime compiles — zero URP/HDRP packages needed.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.Runtime'],
          ['SRP Packages', '0 Required'],
          ['Graphics API', 'DX12 / Vulkan / DX11']
        ]
      },
      {
        title: '2. One-Click Main Camera Setup',
        desc: 'Click Tools → AMD FidelityFX FSR 3 → Setup Main Camera. Automatically attaches FSR3BuiltInCamera + FSR3CameraJitter and links all 3 Compute Shaders.',
        rows: [
          ['Component', 'FSR3BuiltInCamera'],
          ['Depth & Motion', 'Auto-Enabled'],
          ['Camera MSAA', 'Auto-Disabled']
        ]
      },
      {
        title: '3. Play & Ship on DX12, Vulkan, or DX11',
        desc: 'Use the unified FSR3.SetQualityMode() API or import Samples~/InGameSettingsUI. Standalone Win64 DX12 builds auto-enable Frame Generation.',
        rows: [
          ['Runtime API', 'FSR3.SetQualityMode(...)'],
          ['Target FPS', '+ FSR3DynamicResolution'],
          ['DX11 Fallback', 'Automatic Compute Shader']
        ]
      }
    ],
    hdrp: [
      {
        title: '1. Install into HDRP 17+ Project',
        desc: 'Install via UPM Git URL. Unity automatically compiles AMD.FidelityFX.FSR3.HDRP when com.unity.render-pipelines.high-definition 17+ is detected.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.HDRP'],
          ['Define', 'OPENFSR3_HDRP (Auto)'],
          ['Graphics API', 'Direct3D 12 / Vulkan']
        ]
      },
      {
        title: '2. Add Global CustomPassVolume',
        desc: 'Create a Global CustomPassVolume (Injection Point = BeforePostProcess) and add FSR3HDRPCustomPass. Handles Tex2DArray slice-0 extraction automatically.',
        rows: [
          ['Injection Point', 'BeforePostProcess'],
          ['Custom Pass', 'FSR3HDRPCustomPass'],
          ['Buffer Format', 'Tex2DArray Slice 0 Auto']
        ]
      },
      {
        title: '3. Attach Jitter & Upgrade to SDK v2.4.0',
        desc: 'Run Tools → AMD FidelityFX FSR 3 → Setup Main Camera, then use Tools → Install AMD FSR SDK v2.4.0 for ML FSR 4.1.1 + FG 4.0.2 in HDRP.',
        rows: [
          ['Main Camera', '+ FSR3CameraJitter'],
          ['SDK v2.4.0', 'ML FSR 4.1.1 + FG 4.0.2'],
          ['Runtime API', 'FSR3.* Unified API']
        ]
      }
    ]
  };

  const guideCards = document.getElementById('guide-cards');
  function renderGuide(pipe) {
    guideCards.innerHTML = guides[pipe].map((g) => `
      <div class="spotlight-card flex flex-col justify-between rounded-xl border border-zinc-800 bg-zinc-900/40 p-6">
        <div>
          <h3 class="text-base font-semibold text-zinc-50">${g.title}</h3>
          <p class="mt-2 text-xs leading-relaxed text-zinc-400">${g.desc}</p>
        </div>
        <div class="mt-5 rounded-lg border border-zinc-800 bg-zinc-950 p-3 font-mono text-[11px]">
          ${g.rows.map(([k, v]) => `
            <div class="flex items-center justify-between gap-3 border-b border-zinc-800/70 py-1.5 last:border-b-0">
              <span class="text-zinc-500">${k}</span>
              <span class="text-zinc-200 text-right">${v}</span>
            </div>
          `).join('')}
        </div>
      </div>
    `).join('');
  }

  document.querySelectorAll('#pipeline-tabs .pipe-tab').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#pipeline-tabs .pipe-tab').forEach((b) => {
        b.className = 'pipe-tab rounded-md px-3 py-1.5 text-xs font-medium text-zinc-400 transition hover:text-zinc-100';
      });
      btn.className = 'pipe-tab active rounded-md bg-zinc-50 px-3 py-1.5 text-xs font-semibold text-zinc-950 transition';
      renderGuide(btn.dataset.pipeline);
    });
  });
  renderGuide('urp');

  // =========================================================================
  // 3. UNIFIED 1-LINE RUNTIME C# API TABS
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
string upscaler = FSR3.ActiveUpscalerVersion; // "4.1.1" or "3.1.5"
string frameGen = FSR3.ActiveFrameGenVersion; // "4.0.2" or "3.1.6"
bool isRedstone = FSR3.IsAmdSdk2Active;
float liveFps   = FSR3.LiveFps;`
  };
  const apiCode = document.getElementById('api-code');
  const copyApiBtn = document.getElementById('copy-api-btn');
  function setApi(k) { apiCode.textContent = apiSnippets[k]; }
  document.querySelectorAll('#api-tabs .api-tab').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#api-tabs .api-tab').forEach((b) => {
        b.classList.remove('active', 'bg-zinc-800', 'text-zinc-50');
        b.classList.add('text-zinc-400');
      });
      btn.classList.add('active', 'bg-zinc-800', 'text-zinc-50');
      btn.classList.remove('text-zinc-400');
      setApi(btn.dataset.api);
    });
  });
  copyApiBtn.addEventListener('click', () => {
    navigator.clipboard?.writeText(apiCode.textContent);
    copyApiBtn.textContent = 'Copied!';
    setTimeout(() => (copyApiBtn.textContent = 'Copy'), 1400);
  });
  setApi('quality');

  // =========================================================================
  // 4. HUD-LESS UI TOGGLE & LIVE SHADCN-STYLE DRS CHART
  // =========================================================================
  const hudlessPill = document.getElementById('hudless-pill');
  document.getElementById('toggle-hudless-preview').addEventListener('change', (e) => {
    if (e.target.checked) {
      hudlessPill.textContent = 'HUDLessColor: ON · Crosshair Locked Crisp';
      hudlessPill.className = 'absolute bottom-3 right-3 rounded-md border border-emerald-500/40 bg-zinc-950/85 px-2.5 py-1 font-mono text-[11px] text-emerald-400 backdrop-blur';
    } else {
      hudlessPill.textContent = 'HUDLessColor: OFF · UI Interpolated by Optical Flow';
      hudlessPill.className = 'absolute bottom-3 right-3 rounded-md border border-amber-500/40 bg-zinc-950/85 px-2.5 py-1 font-mono text-[11px] text-amber-300 backdrop-blur';
    }
  });

  const drsCanvas = document.getElementById('drs-canvas');
  const drsCtx = drsCanvas.getContext('2d');
  let drsEnabled = true;
  let combatTimer = 0;
  let drsRatio = 1.15;
  const fpsHist = Array(80).fill(60);
  const ratioHist = Array(80).fill(1.15);

  document.getElementById('toggle-drs-enabled').addEventListener('change', (e) => (drsEnabled = e.target.checked));
  document.getElementById('btn-combat-spike').addEventListener('click', () => { combatTimer = 3.2; });

  function stepDrs(dt) {
    if (combatTimer > 0) combatTimer = Math.max(0, combatTimer - dt);
    const loadMs = combatTimer > 0 ? 29.0 : 15.2;
    const scale = 1 / Math.pow(drsEnabled ? drsRatio : 1.0, 1.35);
    const frameMs = Math.max(8, loadMs * scale + (Math.random() - 0.5) * 0.5);
    const fps = Math.min(100, 1000 / frameMs);
    if (drsEnabled) {
      if (frameMs > 17.8) drsRatio = Math.min(2.0, drsRatio + dt * 1.15);
      else if (frameMs < 15.3) drsRatio = Math.max(1.0, drsRatio - dt * 0.35);
    } else {
      drsRatio = 1.0;
    }
    fpsHist.push(fps);
    if (fpsHist.length > 80) fpsHist.shift();
    ratioHist.push(drsRatio);
    if (ratioHist.length > 80) ratioHist.shift();
  }

  function renderDrs() {
    const w = drsCanvas.width, h = drsCanvas.height;
    drsCtx.fillStyle = '#09090b';
    drsCtx.fillRect(0, 0, w, h);

    // Subtle zinc grid lines
    drsCtx.strokeStyle = 'rgba(255,255,255,0.05)';
    drsCtx.lineWidth = 1;
    for (let y = 40; y < h - 24; y += 44) {
      drsCtx.beginPath(); drsCtx.moveTo(0, y); drsCtx.lineTo(w, y); drsCtx.stroke();
    }

    // 60 FPS target dashed line
    const targetY = h - (60 / 100) * (h - 52) - 22;
    drsCtx.setLineDash([4, 4]);
    drsCtx.strokeStyle = 'rgba(52, 211, 153, 0.45)';
    drsCtx.beginPath(); drsCtx.moveTo(0, targetY); drsCtx.lineTo(w, targetY); drsCtx.stroke();
    drsCtx.setLineDash([]);

    // FPS line (emerald-400)
    drsCtx.strokeStyle = '#34d399';
    drsCtx.lineWidth = 2;
    drsCtx.beginPath();
    fpsHist.forEach((f, i) => {
      const x = (i / (fpsHist.length - 1)) * w;
      const y = h - (Math.min(100, f) / 100) * (h - 52) - 22;
      if (i === 0) drsCtx.moveTo(x, y); else drsCtx.lineTo(x, y);
    });
    drsCtx.stroke();

    // Upscale ratio line (zinc-100)
    drsCtx.strokeStyle = '#fafafa';
    drsCtx.lineWidth = 1.8;
    drsCtx.beginPath();
    ratioHist.forEach((r, i) => {
      const x = (i / (ratioHist.length - 1)) * w;
      const y = h - ((r - 0.85) / 1.4) * (h - 62) - 18;
      if (i === 0) drsCtx.moveTo(x, y); else drsCtx.lineTo(x, y);
    });
    drsCtx.stroke();

    const curFps = fpsHist[fpsHist.length - 1];
    drsCtx.fillStyle = '#a1a1aa';
    drsCtx.font = '500 11px "JetBrains Mono", monospace';
    drsCtx.fillText(`FPS: ${curFps.toFixed(0)}   ·   Ratio: ${drsRatio.toFixed(2)}x   ·   ${combatTimer > 0 ? 'HEAVY COMBAT LOAD' : 'Normal Load'}`, 8, 18);
    drsCtx.fillStyle = '#34d399';
    drsCtx.fillText('— Live FPS (Target 60)', 8, h - 6);
    drsCtx.fillStyle = '#fafafa';
    drsCtx.fillText('— Custom Upscale Ratio', 180, h - 6);
  }

  let lastTs = performance.now();
  let accum = 0;
  function loop(now) {
    const dt = Math.min(0.05, (now - lastTs) / 1000);
    lastTs = now;
    accum += dt;
    if (accum >= 0.06) { stepDrs(accum); accum = 0; }
    renderDrs();
    requestAnimationFrame(loop);
  }
  requestAnimationFrame(loop);

  // =========================================================================
  // 5. GPU MATRIX VENDOR FILTER
  // =========================================================================
  document.querySelectorAll('#gpu-filters .gpu-pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#gpu-filters .gpu-pill').forEach((b) => {
        b.className = 'gpu-pill rounded-md px-3 py-1 text-xs font-medium text-zinc-400 hover:text-zinc-100';
      });
      btn.className = 'gpu-pill active rounded-md bg-zinc-50 px-3 py-1 text-xs font-semibold text-zinc-950';
      const v = btn.dataset.vendor;
      document.querySelectorAll('#gpu-tbody tr').forEach((tr) => {
        tr.style.display = (v === 'all' || tr.dataset.vendor === v) ? '' : 'none';
      });
    });
  });
})();
