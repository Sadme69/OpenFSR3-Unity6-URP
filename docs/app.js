(() => {
  'use strict';

  // GlinUI Liquid Glass Hover Tracking + Interactive Gradient Pointer Orb
  document.querySelectorAll('.glin-card').forEach((card) => {
    card.addEventListener('mousemove', (e) => {
      const r = card.getBoundingClientRect();
      card.style.setProperty('--mx', `${e.clientX - r.left}px`);
      card.style.setProperty('--my', `${e.clientY - r.top}px`);
    });
  });

  const pointerOrb = document.getElementById('g-pointer-orb');
  if (pointerOrb) {
    let curX = window.innerWidth * 0.5;
    let curY = window.innerHeight * 0.35;
    let tgX = curX;
    let tgY = curY;
    window.addEventListener('mousemove', (e) => {
      tgX = e.clientX;
      tgY = e.clientY;
    }, { passive: true });
    const animateOrb = () => {
      curX += (tgX - curX) * 0.06;
      curY += (tgY - curY) * 0.06;
      pointerOrb.style.transform = `translate3d(${curX.toFixed(1)}px, ${curY.toFixed(1)}px, 0)`;
      requestAnimationFrame(animateOrb);
    };
    requestAnimationFrame(animateOrb);
  }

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
  // 1. REAL UNITY 6 IMAGE BEFORE/AFTER COMPARISON SLIDER (100% REAL CAPTURES)
  // =========================================================================
  const stage = document.getElementById('compare-stage');
  const leftClip = document.getElementById('left-clip');
  const handle = document.getElementById('split-handle');
  const imgLeft = document.getElementById('img-left');
  const imgRight = document.getElementById('img-right');
  const zoomBtn = document.getElementById('toggle-zoom');
  const zoomLabel = document.getElementById('zoom-label');
  const benchBarsEl = document.getElementById('bench-bars');

  // Exact real-benchmark.json fallback (so file:// preview also has real data)
  let benchData = {
    gpu: 'Radeon RX 5500',
    api: 'Direct3D12',
    unityVersion: '6000.3.18f1',
    scene: 'OasisScene (Unity 6 URP)',
    amdVersion: '3.1.4',
    modes: {
      Native:      { label: 'Native (FSR Off)', file: 'assets/compare-native.png',      ratio: 1.0, fps: 46.8, ms: 21.36, renderW: 1920, renderH: 1080, displayW: 1920, displayH: 1080 },
      Quality:     { label: 'Quality 1.5x',     file: 'assets/compare-quality.png',     ratio: 1.5, fps: 50.1, ms: 19.95, renderW: 1280, renderH: 720,  displayW: 1920, displayH: 1080 },
      Balanced:    { label: 'Balanced 1.7x',    file: 'assets/compare-balanced.png',    ratio: 1.7, fps: 52.2, ms: 19.16, renderW: 1129, renderH: 635,  displayW: 1920, displayH: 1080 },
      Performance: { label: 'Performance 2.0x', file: 'assets/compare-performance.png', ratio: 2.0, fps: 54.4, ms: 18.39, renderW: 960,  renderH: 540,  displayW: 1920, displayH: 1080 },
      UltraPerf:   { label: 'UltraPerf 3.0x',   file: 'assets/compare-ultraperf.png',   ratio: 3.0, fps: 59.3, ms: 16.85, renderW: 640,  renderH: 360,  displayW: 1920, displayH: 1080 }
    }
  };

  const cmp = {
    split: 0.5,
    leftMode: 'Native',
    rightMode: 'Quality',
    zoomed: false,
    dragging: false
  };

  function syncModePills() {
    document.querySelectorAll('#left-pills .l-pill').forEach((b) => {
      const active = b.dataset.mode === cmp.leftMode;
      b.className = active
        ? 'l-pill active rounded-lg bg-white px-2.5 py-1 text-xs font-semibold text-zinc-950 transition'
        : 'l-pill rounded-lg px-2.5 py-1 text-xs font-medium text-zinc-300 transition hover:text-white';
    });
    document.querySelectorAll('#quality-pills .q-pill').forEach((b) => {
      const active = b.dataset.mode === cmp.rightMode;
      b.className = active
        ? 'q-pill active rounded-lg bg-white px-2.5 py-1 text-xs font-semibold text-zinc-950 transition'
        : 'q-pill rounded-lg px-2.5 py-1 text-xs font-medium text-zinc-300 transition hover:text-white';
    });
  }

  function renderBenchBars() {
    if (!benchBarsEl) return;
    const modes = benchData.modes;
    const keys = ['Native', 'Quality', 'Balanced', 'Performance', 'UltraPerf'];
    const maxFps = Math.max(...keys.map((k) => modes[k].fps));
    const nativeFps = modes.Native.fps;

    benchBarsEl.innerHTML = keys.map((k) => {
      const m = modes[k];
      const pct = Math.max(12, Math.round((m.fps / maxFps) * 100));
      const gain = ((m.fps - nativeFps) / nativeFps) * 100;
      const gainText = k === 'Native' ? 'Baseline' : `+${gain.toFixed(1)}%`;
      const isSelected = k === cmp.rightMode;
      return `
        <button data-bench-mode="${k}" class="group flex w-full items-center gap-3 rounded-xl border px-3.5 py-2.5 text-left transition ${
          isSelected ? 'border-white/25 bg-white/10' : 'border-white/[0.08] bg-black/25 hover:border-white/20 hover:bg-white/[0.05]'
        }">
          <div class="w-32 shrink-0 text-xs font-medium ${isSelected ? 'text-white' : 'text-zinc-200'}">${m.label}</div>
          <div class="w-24 shrink-0 font-mono text-[11px] text-zinc-400">${m.renderW}×${m.renderH}</div>
          <div class="relative h-2 flex-1 overflow-hidden rounded-full bg-white/10">
            <div class="h-full rounded-full transition-all duration-300 ${k === 'Native' ? 'bg-white/45' : 'bg-gradient-to-r from-emerald-400 to-cyan-300'}" style="width: ${pct}%"></div>
          </div>
          <div class="w-36 shrink-0 text-right font-mono text-xs">
            <span class="font-semibold ${k === 'Native' ? 'text-zinc-100' : 'text-emerald-300'}">${m.fps.toFixed(1)} FPS</span>
            <span class="ml-1.5 text-[11px] text-zinc-400">(${gainText})</span>
          </div>
        </button>
      `;
    }).join('');

    benchBarsEl.querySelectorAll('button[data-bench-mode]').forEach((btn) => {
      btn.addEventListener('click', () => {
        cmp.rightMode = btn.dataset.benchMode;
        syncModePills();
        updateCompareVisuals();
      });
    });
  }

  function updateCompareVisuals() {
    const L = benchData.modes[cmp.leftMode];
    const R = benchData.modes[cmp.rightMode];
    const nativeFps = benchData.modes.Native.fps;
    if (!L || !R) return;

    // Swap REAL Unity 6 GPU-captured PNGs — ZERO CSS blur or sharpen filters!
    if (imgLeft.getAttribute('src') !== L.file) imgLeft.setAttribute('src', L.file);
    if (imgRight.getAttribute('src') !== R.file) imgRight.setAttribute('src', R.file);
    imgLeft.style.filter = 'none';
    imgRight.style.filter = 'none';

    const saved = Math.round((1 - (R.renderW * R.renderH) / (R.displayW * R.displayH)) * 100);
    const gainPct = ((R.fps - nativeFps) / nativeFps) * 100;

    document.getElementById('left-badge-title').textContent =
      cmp.leftMode === 'Native' ? L.label : `AMD FSR (${L.label})`;
    document.getElementById('left-badge-sub').textContent =
      `${L.renderW}×${L.renderH} → ${L.displayW}×${L.displayH} · ${L.fps.toFixed(1)} FPS · ${L.ms.toFixed(2)} ms`;

    document.getElementById('right-badge-title').textContent =
      cmp.rightMode === 'Native' ? R.label : `AMD FSR (${R.label})`;
    document.getElementById('right-badge-sub').textContent =
      `${R.renderW}×${R.renderH} → ${R.displayW}×${R.displayH} · ${R.fps.toFixed(1)} FPS · ${R.ms.toFixed(2)} ms`;

    document.getElementById('metric-render').textContent = `${R.renderW} × ${R.renderH}`;
    document.getElementById('metric-fps').textContent = `${R.fps.toFixed(1)} FPS`;
    document.getElementById('metric-ms').textContent = `${R.ms.toFixed(2)} ms`;
    document.getElementById('metric-saved').textContent =
      cmp.rightMode === 'Native' ? '0% (Native Baseline)' : `${saved}% (+${gainPct.toFixed(1)}% FPS)`;

    const envEl = document.getElementById('bench-env-text');
    if (envEl) envEl.textContent = `${benchData.gpu} · ${benchData.api} · ${benchData.scene}`;
    const metaEl = document.getElementById('bench-meta');
    if (metaEl) metaEl.textContent = `${benchData.gpu} · ${benchData.api} · Unity ${benchData.unityVersion} · AMD FSR ${benchData.amdVersion}`;

    renderBenchBars();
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

  document.querySelectorAll('#left-pills .l-pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      cmp.leftMode = btn.dataset.mode;
      syncModePills();
      updateCompareVisuals();
    });
  });

  document.querySelectorAll('#quality-pills .q-pill').forEach((btn) => {
    btn.addEventListener('click', () => {
      cmp.rightMode = btn.dataset.mode;
      syncModePills();
      updateCompareVisuals();
    });
  });

  zoomBtn.addEventListener('click', () => {
    cmp.zoomed = !cmp.zoomed;
    imgLeft.classList.toggle('zoomed', cmp.zoomed);
    imgRight.classList.toggle('zoomed', cmp.zoomed);
    zoomLabel.textContent = `2× Pixel Zoom: ${cmp.zoomed ? 'On' : 'Off'}`;
  });

  // Load live real-benchmark.json (with fallback already populated above)
  fetch('assets/real-benchmark.json')
    .then((r) => (r.ok ? r.json() : null))
    .then((json) => {
      if (json && json.modes && json.modes.Native) {
        benchData = json;
        updateCompareVisuals();
      }
    })
    .catch(() => {});

  syncModePills();
  updateCompareVisuals();

  // =========================================================================
  // 2. VISUAL UNITY 6 HOW-TO-USE GUIDE (REAL UNITY 6 EDITOR SCREENSHOTS)
  // =========================================================================
  const lightbox = document.getElementById('img-lightbox');
  const lightboxImg = document.getElementById('lightbox-img');
  const lightboxCap = document.getElementById('lightbox-cap');
  const lightboxClose = document.getElementById('lightbox-close');

  function openLightbox(src, caption) {
    if (!lightbox) return;
    lightboxImg.src = src;
    lightboxCap.textContent = caption || '';
    lightbox.classList.remove('hidden');
    lightbox.classList.add('flex');
  }
  function closeLightbox() {
    if (!lightbox) return;
    lightbox.classList.add('hidden');
    lightbox.classList.remove('flex');
  }
  if (lightboxClose) lightboxClose.addEventListener('click', closeLightbox);
  if (lightbox) lightbox.addEventListener('click', (e) => { if (e.target === lightbox) closeLightbox(); });
  window.addEventListener('keydown', (e) => { if (e.key === 'Escape') closeLightbox(); });

  const guides = {
    urp: [
      {
        title: '1. Install via Unity Package Manager',
        img: 'assets/guide-upm.png',
        imgCaption: 'Unity 6 Package Manager — OpenFSR3/4 v2.0.0 installed (com.openfsr3.unity6.urp)',
        desc: 'Open Window → Package Manager → + → Add package from git URL, paste the repo URL, and place Direct3D 12 (or Vulkan) at the top of Player Settings.',
        rows: [
          ['Menu', 'Window → Package Manager → +'],
          ['Graphics API', 'Direct3D 12 / Vulkan'],
          ['URP Asset MSAA', 'Disabled']
        ]
      },
      {
        title: '2. Add FSR3 Renderer Feature',
        img: 'assets/guide-inspector.png',
        imgCaption: 'Unity 6.3 LTS Inspector — PC_High_Renderer with FSR3 Renderer Feature active on DX12',
        desc: 'Select your URP Renderer Asset (e.g. PC_High_Renderer) → Add Renderer Feature → FSR3 Renderer Feature. Verify "OFFICIAL AMD DX12 SDK — ACTIVE" in the Inspector.',
        rows: [
          ['Feature', 'FSR3 Renderer Feature'],
          ['Quality Mode', 'Quality (1.5×)'],
          ['Auto Reactive', 'Optional (Particles/Water)']
        ]
      },
      {
        title: '3. Configure Main Camera & Disable TAA',
        img: 'assets/guide-camera.png',
        imgCaption: 'Unity 6.3 LTS OasisScene — MainCamera Inspector (disable Camera TAA, attach FSR3CameraJitter)',
        desc: 'Run Tools → AMD FidelityFX FSR 3 → Setup Main Camera to attach FSR3CameraJitter, and set Camera Anti-aliasing to None (FSR 3 provides superior temporal AA).',
        rows: [
          ['Main Camera', '+ FSR3CameraJitter'],
          ['Camera TAA', 'Set to None'],
          ['DX12 Build', 'Auto-Deploys dxgi.dll (if FG On)']
        ]
      }
    ],
    builtin: [
      {
        title: '1. Install with Zero SRP Dependencies',
        img: 'assets/guide-upm.png',
        imgCaption: 'Unity 6 Package Manager — Zero URP/HDRP dependencies required for Built-in',
        desc: 'Add via UPM Git URL into any Built-in Render Pipeline Unity 6 project. Only AMD.FidelityFX.FSR3.Runtime compiles — zero URP/HDRP packages needed.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.Runtime'],
          ['SRP Packages', '0 Required'],
          ['Graphics API', 'DX12 / Vulkan / DX11']
        ]
      },
      {
        title: '2. One-Click Main Camera Setup',
        img: 'assets/guide-camera.png',
        imgCaption: 'Tools → AMD FidelityFX FSR 3 → Setup Main Camera attaches FSR3BuiltInCamera + Jitter',
        desc: 'Click Tools → AMD FidelityFX FSR 3 → Setup Main Camera. Automatically attaches FSR3BuiltInCamera + FSR3CameraJitter and links all 3 Compute Shaders.',
        rows: [
          ['Component', 'FSR3BuiltInCamera'],
          ['Depth & Motion', 'Auto-Enabled'],
          ['Camera MSAA', 'Auto-Disabled']
        ]
      },
      {
        title: '3. Tune Settings & Ship on DX12/Vulkan/DX11',
        img: 'assets/guide-inspector.png',
        imgCaption: 'Identical FSR3Settings Inspector across Built-in, URP, and HDRP',
        desc: 'Adjust Quality Mode, RCAS Sharpness, and Auto Reactive Mask in the Inspector or via FSR3.SetQualityMode(). Standalone Win64 DX12 builds auto-enable Frame Generation.',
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
        img: 'assets/guide-upm.png',
        imgCaption: 'Unity 6 Package Manager — Auto-compiles AMD.FidelityFX.FSR3.HDRP via versionDefines',
        desc: 'Install via UPM Git URL. Unity automatically compiles AMD.FidelityFX.FSR3.HDRP when com.unity.render-pipelines.high-definition 17+ is detected.',
        rows: [
          ['Assembly', 'AMD.FidelityFX.FSR3.HDRP'],
          ['Define', 'OPENFSR3_HDRP (Auto)'],
          ['Graphics API', 'Direct3D 12 / Vulkan']
        ]
      },
      {
        title: '2. Add Global CustomPassVolume',
        img: 'assets/guide-inspector.png',
        imgCaption: 'FSR3HDRPCustomPass exposes the same FSR3Settings Inspector with Tex2DArray auto-handling',
        desc: 'Create a Global CustomPassVolume (Injection Point = BeforePostProcess) and add FSR3HDRPCustomPass. Handles Tex2DArray slice-0 extraction automatically.',
        rows: [
          ['Injection Point', 'BeforePostProcess'],
          ['Custom Pass', 'FSR3HDRPCustomPass'],
          ['Buffer Format', 'Tex2DArray Slice 0 Auto']
        ]
      },
      {
        title: '3. Attach Jitter & Upgrade to SDK v2.4.0',
        img: 'assets/guide-camera.png',
        imgCaption: 'Main Camera Inspector — attach FSR3CameraJitter and disable HDRP TAA',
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
      <div class="glin-card flex flex-col justify-between rounded-2xl">
        <div>
          <div class="relative aspect-video w-full overflow-hidden border-b border-white/10 bg-black/50">
            <img src="${g.img}" alt="${g.imgCaption}" data-lightbox-src="${g.img}" data-lightbox-cap="${g.imgCaption}"
                 class="guide-zoom-img h-full w-full cursor-zoom-in object-cover object-top transition duration-300 hover:scale-[1.02]" />
            <span class="glin-badge pointer-events-none absolute bottom-2 right-2 rounded-lg px-2 py-0.5 font-mono text-[10px] text-zinc-200">Click to zoom</span>
          </div>
          <div class="p-5 pb-0">
            <h3 class="text-base font-semibold text-white">${g.title}</h3>
            <p class="mt-2 text-xs leading-relaxed text-zinc-300/80">${g.desc}</p>
          </div>
        </div>
        <div class="p-5 pt-4">
          <div class="glin-inset rounded-xl p-3 font-mono text-[11px]">
            ${g.rows.map(([k, v]) => `
              <div class="flex items-center justify-between gap-3 border-b border-white/[0.07] py-1.5 last:border-b-0">
                <span class="text-zinc-400">${k}</span>
                <span class="text-zinc-100 text-right">${v}</span>
              </div>
            `).join('')}
          </div>
        </div>
      </div>
    `).join('');

    guideCards.querySelectorAll('.guide-zoom-img').forEach((img) => {
      img.addEventListener('click', () => openLightbox(img.dataset.lightboxSrc, img.dataset.lightboxCap));
    });
  }

  document.querySelectorAll('#pipeline-tabs .pipe-tab').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#pipeline-tabs .pipe-tab').forEach((b) => {
        b.className = 'pipe-tab rounded-lg px-3 py-1.5 text-xs font-medium text-zinc-300 transition hover:text-white';
      });
      btn.className = 'pipe-tab active rounded-lg bg-white px-3 py-1.5 text-xs font-semibold text-zinc-950 transition';
      renderGuide(btn.dataset.pipeline);
    });
  });
  renderGuide('urp');

  // =========================================================================
  // 2B. INTERACTIVE SETTING-BY-SETTING IN-ENGINE WALKTHROUGH
  // =========================================================================
  const settingWalkthrough = [
    {
      id: 'rcas',
      name: 'RCAS Sharpening',
      field: 'enableRCAS · sharpness (0.0–1.0)',
      path: 'FSR3RendererFeature → Settings → FSR 3.1.3 Super Resolution',
      desc: 'AMD Robust Contrast Adaptive Sharpening restores micro-detail on palm leaves, rock crevices, and foliage edges after temporal upscaling without haloing. Toggle the real Unity 6 captures above to compare RCAS Off (0.0) vs RCAS Max (1.0) at Quality 1.5×.',
      def: 'enableRCAS = true, sharpness = 0.80',
      perf: '~0.15 ms GPU cost',
      api: 'FSR3.SetSharpness(0.8f);',
      views: [
        { label: 'RCAS On (1.0)', img: 'assets/setting-rcas-max.png', cap: 'Real Unity 6 Capture · Quality 1.5× · AMD RCAS = 1.0 (Sharp edges & foliage)' },
        { label: 'RCAS Off (0.0)', img: 'assets/setting-rcas-off.png', cap: 'Real Unity 6 Capture · Quality 1.5× · AMD RCAS = Off (Softer reconstruction)' }
      ]
    },
    {
      id: 'reactive',
      name: 'Auto Reactive Mask',
      field: 'enableAutoReactiveMask · reactiveScale',
      path: 'FSR3RendererFeature → Settings → Auto Reactive Mask',
      desc: 'Runs AMD GenerateReactiveMask (opaque vs transparent color delta) to identify water sparkles, glass, foliage alpha, and particles that lack accurate motion vectors — eliminating temporal ghosting trails. Inspect the live heatmap buffer vs final render above.',
      def: 'false (opt-in to skip CopyColor)',
      perf: '+0.3 ms (CopyColor + mask pass)',
      api: 'FSR3.SetAutoReactiveMask(true, 0.5f);',
      views: [
        { label: 'Live Reactive Heatmap', img: 'assets/setting-debug-reactive.png', cap: 'Real Unity 6 Debug Buffer · Auto Reactive Mask glowing on water sparkles & palm edges' },
        { label: 'Final Output (Reactive On)', img: 'assets/setting-reactive-on.png', cap: 'Real Unity 6 Capture · Quality 1.5× with Auto Reactive Mask active' }
      ]
    },
    {
      id: 'quality',
      name: 'Quality Mode & Scale',
      field: 'qualityMode · customUpscaleRatio',
      path: 'FSR3RendererFeature → Settings → FSR 3.1.3 Super Resolution',
      desc: 'Controls the internal render resolution fed into AMD FSR (from 1.0× NativeAA down to 3.0× UltraPerformance) and automatically sets URP renderScale when autoConfigureRenderScale is checked. Compare real Quality 1.5× vs UltraPerf 3.0× captures above.',
      def: 'FSR3QualityMode.Quality (1.5×)',
      perf: '+7% to +27% real FPS (RX 5500)',
      api: 'FSR3.SetQualityMode(FSR3QualityMode.Quality);',
      views: [
        { label: 'Quality 1.5× (50.1 FPS)', img: 'assets/compare-quality.png', cap: 'Real Unity 6 Capture · 1280×720 → 1920×1080 · 50.1 FPS (19.95 ms)' },
        { label: 'UltraPerf 3.0× (59.3 FPS)', img: 'assets/compare-ultraperf.png', cap: 'Real Unity 6 Capture · 640×360 → 1920×1080 · 59.3 FPS (16.85 ms)' }
      ]
    },
    {
      id: 'debug',
      name: 'Diagnostic Debug Views',
      field: 'debugView (ReactiveMask / DilatedDepth)',
      path: 'FSR3RendererFeature → Settings → Advanced',
      desc: 'Built-in visualizers to verify that your scene supplies valid depth, motion vectors, and reactive masks before shipping. Switch between the real Dilated Depth buffer and Reactive Mask captured straight from Unity 6.',
      def: 'FSR3DebugView.None',
      perf: 'Editor / QA diagnostic only',
      api: 'settings.debugView = FSR3DebugView.DilatedDepth;',
      views: [
        { label: 'Dilated Depth Buffer', img: 'assets/setting-debug-depth.png', cap: 'Real Unity 6 Debug Buffer · FSR3DebugView.DilatedDepth (reversed-Z depth dilation)' },
        { label: 'Reactive Mask Buffer', img: 'assets/setting-debug-reactive.png', cap: 'Real Unity 6 Debug Buffer · FSR3DebugView.ReactiveMask' }
      ]
    },
    {
      id: 'backend',
      name: 'Native DX12 / Vulkan & FG',
      field: 'useOfficialAmdNativeDX12 · enableFrameGeneration',
      path: 'FSR3RendererFeature → Settings → Backend & Frame Gen',
      desc: 'Uses AMD signed amd_fidelityfx_dx12.dll (or SDK v2.4.0 Redstone loader) on DX12 and amd_fidelityfx_vk.dll on Vulkan, with automatic Compute Shader fallback on DX11/Metal. Enabling Frame Generation auto-deploys the boot-time dxgi.dll proxy on Win64 DX12 builds.',
      def: 'NativeDX12 = true, FrameGen = false',
      perf: 'Up to 2× FPS with Frame Gen',
      api: 'FSR3.SetFrameGeneration(true);',
      views: [
        { label: 'Unity 6 Inspector View', img: 'assets/guide-inspector.png', cap: 'Unity 6.3 LTS Inspector · OFFICIAL AMD DX12 SDK — FSR 3.1.3 Upscaling ACTIVE' },
        { label: 'In-Engine Output', img: 'assets/compare-quality.png', cap: 'Real Unity 6 Capture · AMD FSR 3.1.4 Native DX12 output' }
      ]
    },
    {
      id: 'camera',
      name: 'Camera Jitter, Mip-Bias & DRS',
      field: 'FSR3CameraJitter · FSR3MipBiasController · FSR3DynamicResolution',
      path: 'Tools → AMD FidelityFX FSR 3 → Setup Main Camera',
      desc: 'Attach FSR3CameraJitter to your Main Camera for Halton sub-pixel jitter (disable Camera TAA so it does not double-jitter). Add FSR3MipBiasController for -log2(ratio) sharp textures and FSR3DynamicResolution to smoothly hold 60 FPS under load.',
      def: '1-click via Tools → AMD FidelityFX FSR 3',
      perf: 'Zero-GC per frame',
      api: 'FSR3.ResetHistory();',
      views: [
        { label: 'Main Camera Inspector', img: 'assets/guide-camera.png', cap: 'Unity 6.3 LTS MainCamera Inspector · Disable TAA and attach FSR3 components' },
        { label: 'Native vs Quality', img: 'assets/compare-native.png', cap: 'Real Unity 6 Capture · OasisScene Native 1920×1080 reference' }
      ]
    }
  ];

  const settingListEl = document.getElementById('setting-list');
  const settingTitleEl = document.getElementById('setting-title');
  const settingPathEl = document.getElementById('setting-path');
  const settingSubtabsEl = document.getElementById('setting-subtabs');
  const settingImgEl = document.getElementById('setting-img');
  const settingCapEl = document.getElementById('setting-caption');
  const settingDescEl = document.getElementById('setting-desc');
  const settingDefEl = document.getElementById('setting-default');
  const settingPerfEl = document.getElementById('setting-perf');
  const settingApiEl = document.getElementById('setting-api');

  let activeSettingIdx = 0;
  let activeSubViewIdx = 0;

  function renderSettingWalkthrough() {
    if (!settingListEl) return;
    const s = settingWalkthrough[activeSettingIdx];
    const v = s.views[activeSubViewIdx] || s.views[0];

    settingListEl.innerHTML = settingWalkthrough.map((item, idx) => `
      <button data-sidx="${idx}" class="flex w-full flex-col items-start px-4 py-3.5 text-left transition ${
        idx === activeSettingIdx ? 'bg-white/10' : 'hover:bg-white/[0.04]'
      }">
        <div class="flex w-full items-center justify-between gap-2">
          <span class="text-xs font-semibold ${idx === activeSettingIdx ? 'text-white' : 'text-zinc-200'}">${item.name}</span>
          ${idx === activeSettingIdx ? '<span class="h-1.5 w-1.5 rounded-full bg-emerald-300"></span>' : ''}
        </div>
        <span class="mt-1 truncate font-mono text-[11px] text-zinc-400 max-w-full">${item.field}</span>
      </button>
    `).join('');

    settingListEl.querySelectorAll('button[data-sidx]').forEach((btn) => {
      btn.addEventListener('click', () => {
        activeSettingIdx = parseInt(btn.dataset.sidx, 10);
        activeSubViewIdx = 0;
        renderSettingWalkthrough();
      });
    });

    settingTitleEl.textContent = s.name;
    settingPathEl.textContent = s.path;
    settingImgEl.src = v.img;
    settingImgEl.alt = v.cap;
    settingCapEl.textContent = v.cap;
    settingDescEl.textContent = s.desc;
    settingDefEl.textContent = s.def;
    settingPerfEl.textContent = s.perf;
    settingApiEl.textContent = s.api;

    settingSubtabsEl.innerHTML = s.views.map((vw, vidx) => `
      <button data-vidx="${vidx}" class="rounded-lg px-2.5 py-1 font-medium transition ${
        vidx === activeSubViewIdx ? 'bg-white text-zinc-950 font-semibold' : 'text-zinc-300 hover:text-white'
      }">${vw.label}</button>
    `).join('');

    settingSubtabsEl.querySelectorAll('button[data-vidx]').forEach((btn) => {
      btn.addEventListener('click', () => {
        activeSubViewIdx = parseInt(btn.dataset.vidx, 10);
        renderSettingWalkthrough();
      });
    });
  }

  if (settingImgEl) {
    settingImgEl.addEventListener('click', () => openLightbox(settingImgEl.src, settingCapEl.textContent));
  }
  renderSettingWalkthrough();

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
        b.className = 'api-tab rounded-lg px-2.5 py-1 font-medium text-zinc-300 hover:text-white';
      });
      btn.className = 'api-tab active rounded-lg bg-white/95 px-2.5 py-1 font-semibold text-zinc-950';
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
      hudlessPill.className = 'glin-badge absolute bottom-3 right-3 rounded-xl px-3 py-1 font-mono text-[11px] text-emerald-300';
    } else {
      hudlessPill.textContent = 'HUDLessColor: OFF · UI Interpolated by Optical Flow';
      hudlessPill.className = 'glin-badge absolute bottom-3 right-3 rounded-xl px-3 py-1 font-mono text-[11px] text-amber-300';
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
    drsCtx.clearRect(0, 0, w, h);

    // Subtle glass grid lines
    drsCtx.strokeStyle = 'rgba(255,255,255,0.06)';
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
        b.className = 'gpu-pill rounded-lg px-3 py-1 text-xs font-medium text-zinc-300 hover:text-white';
      });
      btn.className = 'gpu-pill active rounded-lg bg-white px-3 py-1 text-xs font-semibold text-zinc-950';
      const v = btn.dataset.vendor;
      document.querySelectorAll('#gpu-tbody tr').forEach((tr) => {
        tr.style.display = (v === 'all' || tr.dataset.vendor === v) ? '' : 'none';
      });
    });
  });
})();
