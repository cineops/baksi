(function () {
  "use strict";

  const state = {
    activeTab: "simple",
    simpleData: null,
    deepDcpPath: "",
    deepOvPath: "",
    deepKdmPath: "",
    deepRunning: false,
    deepData: null,
    deepFilter: "all",
    selectedIssueIdx: 0,
    reportFormat: "PDF",
    titleManuallyEdited: false
  };

  function send(action, extra) {
    const msg = Object.assign({ action }, extra || {});
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(msg);
    }
  }

  function esc(str) {
    const d = document.createElement("div");
    d.textContent = str == null ? "" : String(str);
    return d.innerHTML;
  }

  function showToast(text) {
    const box = document.getElementById("toastBox");
    box.textContent = text;
    box.classList.remove("hidden");
    clearTimeout(showToast._t);
    showToast._t = setTimeout(() => box.classList.add("hidden"), 3200);
  }

  // ---------------- NAVIGATION & WINDOW CONTROLS ----------------
  function switchTab(tab) {
    state.activeTab = tab;
    document.querySelectorAll(".workspace").forEach(w => w.classList.remove("active"));
    const target = document.getElementById("tab-" + tab);
    if (target) target.classList.add("active");

    document.querySelectorAll(".nav-pill, .nav-help").forEach(b => {
      b.classList.toggle("active", b.dataset.tab === tab);
    });

    if (tab === "report") {
      requestReportPreview();
    }
  }

  document.querySelectorAll("[data-tab]").forEach(btn => {
    btn.addEventListener("click", () => switchTab(btn.dataset.tab));
  });
  document.querySelectorAll("[data-goto]").forEach(btn => {
    btn.addEventListener("click", () => switchTab(btn.dataset.goto));
  });

  document.getElementById("titlebarDrag").addEventListener("mousedown", e => {
    if (e.target.closest("#winControls")) return;
    if (e.button === 0) send("win_drag");
  });
  document.getElementById("titlebarDrag").addEventListener("dblclick", e => {
    if (!e.target.closest("#winControls")) send("win_maximize");
  });
  document.getElementById("btnMin").addEventListener("click", () => send("win_minimize"));
  document.getElementById("btnMax").addEventListener("click", () => send("win_maximize"));
  document.getElementById("btnClose").addEventListener("click", () => send("win_close"));

  // External links
  document.addEventListener("click", e => {
    const link = e.target.closest(".ext-link");
    if (link) {
      e.preventDefault();
      send("open_url", { url: link.dataset.url || "https://www.cineops.com.tr" });
    }
  });

  // ---------------- DRAG & DROP (WebView2 AdditionalObjects) ----------------
  function wireDropzone(el, mode) {
    el.addEventListener("dragover", e => {
      e.preventDefault();
      el.classList.add("drag-over");
    });
    el.addEventListener("dragleave", () => el.classList.remove("drag-over"));
    el.addEventListener("drop", e => {
      e.preventDefault();
      el.classList.remove("drag-over");
      const files = e.dataTransfer && e.dataTransfer.files ? Array.from(e.dataTransfer.files) : [];
      if (!files.length) return;
      if (window.chrome && window.chrome.webview && window.chrome.webview.postMessageWithAdditionalObjects) {
        window.chrome.webview.postMessageWithAdditionalObjects({ action: "drop_files", mode }, files);
      }
    });
  }
  wireDropzone(document.getElementById("simpleDropzone"), "simple");
  wireDropzone(document.getElementById("deepDropzone"), "deep");

  // ---------------- TAB 1: BASİT İNCELEME ----------------
  document.getElementById("btnSimplePickFiles").addEventListener("click", () => send("simple_pick_files"));
  document.getElementById("btnSimplePickFolder").addEventListener("click", () => send("simple_pick_folder"));
  document.getElementById("btnSimpleClear").addEventListener("click", () => {
    state.titleManuallyEdited = false;
    send("simple_clear");
  });

  function renderSimple(data) {
    state.simpleData = data;
    document.getElementById("simpleFileSummary").textContent = data.totalSummaryText || "0 dosya";
    document.getElementById("simpleFooterStatus").textContent = data.bottomStatusText || "";

    const listEl = document.getElementById("simpleFileList");
    if (!data.files || data.files.length === 0) {
      listEl.innerHTML = `<div class="empty-hint">Henüz dosya eklenmedi. Üstteki alana CPL, KDM veya .PEM sürükleyebilirsiniz.</div>`;
    } else {
      listEl.innerHTML = data.files.map(f => {
        const cls = f.kind === "CPL" ? "pill-cpl" : (f.kind === "KDM" ? "pill-kdm" : (f.kind === "PEM" ? "pill-pem" : "pill-muted"));
        return `
          <div class="file-row">
            <div class="file-badge ${cls}">${esc(f.kind)}</div>
            <div class="file-info">
              <div class="file-name selectable" title="${esc(f.fileName)}">${esc(f.fileName)}</div>
              <div class="file-meta selectable">${esc(f.metaSummary)}</div>
            </div>
            <span class="file-status">${esc(f.statusText)}</span>
            <button class="file-remove" data-remove="${esc(f.filePath)}" title="Kaldır">×</button>
          </div>`;
      }).join("");

      listEl.querySelectorAll("[data-remove]").forEach(btn => {
        btn.addEventListener("click", () => send("simple_remove_file", { path: btn.dataset.remove }));
      });
    }

    const rightEl = document.getElementById("simpleResultsPane");
    const hasAny = (data.cpls && data.cpls.length) || (data.kdms && data.kdms.length) || (data.pems && data.pems.length);
    if (!hasAny) {
      rightEl.innerHTML = `
        <div class="empty-results-card">
          <div class="empty-results-title">Anlık Analiz ve 3’lü Uyumluluk Sonucu</div>
          <div class="empty-results-sub">
            Sol tarafa bir <strong>CPL</strong>, <strong>KDM</strong> veya <strong>.PEM</strong> sertifikası eklediğiniz anda teknik ayrıntılar,
            <code>dnQualifier</code> parmak izleri ve <strong>CPL ↔ KDM ↔ PEM</strong> uyumluluk sonucu burada gösterilir.
          </div>
        </div>`;
      return;
    }

    let html = "";

    // 1. 3-Way Compatibility Banner
    if (data.compatibility && data.compatibility.visible) {
      const c = data.compatibility;
      const lvlCls = c.level === "error" ? "error" : (c.level === "warn" ? "warn" : "");
      const icon = c.level === "error" ? "✗   " : (c.level === "warn" ? "⚠   " : "✓   ");
      html += `<div class="compat-banner ${lvlCls}">
        <div class="compat-headline selectable">${icon}${esc(c.headline)}</div>
        <div class="compat-pills">
          ${c.cplKdmPillText ? `<div class="compat-pill ${c.cplKdmState === "error" ? "error" : (c.cplKdmState === "warn" ? "warn" : "")} selectable">${esc(c.cplKdmPillText)}</div>` : ""}
          ${c.kdmPemPillText ? `<div class="compat-pill ${c.kdmPemState === "error" ? "error" : (c.kdmPemState === "warn" ? "warn" : "")} selectable">${esc(c.kdmPemPillText)}</div>` : ""}
        </div>
      </div>`;
    }

    // 2. CPL Cards
    (data.cpls || []).forEach(cpl => {
      const encCls = cpl.encrypted ? "pill-amber" : "pill-green";
      const encTxt = cpl.encrypted ? "Şifreli · KDM Gerekli" : "Şifresiz · Açık";
      html += `
        <div class="detail-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-cpl">CPL</span>
              <span class="detail-title">CPL Ayrıntıları</span>
            </div>
            <span class="pill ${encCls}">${encTxt}</span>
          </div>
          <div class="cpl-main-title selectable">${esc(cpl.contentTitle)}</div>
          <div class="kv-grid3">
            <div><div class="kv-lbl">STANDART / KARE</div><div class="kv-val selectable">${esc(cpl.standard)} · ${esc(cpl.frameRateText)}</div></div>
            <div><div class="kv-lbl">GÖRÜNTÜ / SES</div><div class="kv-val selectable">${esc(cpl.resolutionText)} · ${esc(cpl.soundText)}</div></div>
            <div><div class="kv-lbl">SÜRE</div><div class="kv-val selectable">${esc(cpl.durationText)}</div></div>
          </div>
          <div class="mono-line selectable">CPL UUID:  ${esc(cpl.cplId)}</div>
        </div>`;
    });

    // 3. KDM Card (Single or Multi-KDM Scrollable Window!)
    if (data.kdms && data.kdms.length === 1) {
      const k = data.kdms[0];
      const vCls = k.validityState === "active" ? "pill-green" : (k.validityState === "expired" ? "pill-red" : "pill-amber");
      html += `
        <div class="detail-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-kdm">KDM</span>
              <span class="detail-title">KDM Ayrıntıları</span>
            </div>
            <span class="pill ${vCls}">${esc(k.validityBadgeText)}</span>
          </div>
          <div class="kv-grid2">
            <div><div class="kv-lbl">HEDEF SUNUCU (KDM)</div><div class="kv-val selectable">${esc(k.mediablock.manufacturer)} · ${esc(k.mediablock.modelLabel)} (${esc(k.mediablock.serialDisplay)})</div></div>
            <div><div class="kv-lbl">BAŞLANGIÇ – BİTİŞ TARİHİ</div><div class="kv-val selectable">${esc(k.windowCompactText)}</div></div>
          </div>
          <div class="mono-line selectable">Hedef CPL UUID:  ${esc(k.targetCplId)} ${k.cplMatchState === "matched" ? " ✓" : (k.cplMatchState === "mismatch" ? " ✗" : "")}</div>
          <div class="mono-line selectable">Hedef Cihaz dnQualifier:  ${esc(k.mediablock.deviceDnQualifier)} ${k.pemMatchState === "matched" ? " ✓" : (k.pemMatchState === "mismatch" ? " ✗" : "")}</div>
        </div>`;
    } else if (data.kdms && data.kdms.length > 1) {
      const validCnt = data.kdms.filter(x => x.validityState === "active").length;
      html += `
        <div class="detail-card kdm-scroll-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-kdm">KDM</span>
              <span class="detail-title">KDM Ayrıntıları</span>
              <span class="pill pill-muted">${data.kdms.length} KDM · Kaydırılabilir</span>
            </div>
            <span class="pill ${validCnt === data.kdms.length ? "pill-green" : "pill-amber"}">${validCnt} / ${data.kdms.length} Geçerli</span>
          </div>
          <div class="kdm-list-viewport">
            ${data.kdms.map((k, idx) => {
              let tagTxt = k.validityBadgeText;
              let tagCls = k.validityState === "active" ? "pill-green" : "pill-red";
              let rowCls = "";
              if (k.cplMatchState === "matched" && k.pemMatchState === "matched") {
                tagTxt = "✓ CPL + PEM Eşleşti";
                tagCls = "pill-green";
                rowCls = "matched-pem";
              } else if (k.cplMatchState === "matched") {
                tagTxt = "✓ CPL Eşleşti";
                tagCls = "pill-blue";
              } else if (k.cplMatchState === "mismatch" || k.cplMatchState === "missing_keys") {
                tagTxt = "✗ CPL Uyumsuz";
                tagCls = "pill-red";
                rowCls = "mismatched";
              }
              return `
                <div class="kdm-row-card ${rowCls}">
                  <div class="kdm-row-top">
                    <span class="kv-val selectable">${String(idx + 1).padStart(2, "0")}&nbsp;&nbsp;${esc(k.mediablock.manufacturer)} · ${esc(k.mediablock.modelLabel)} (${esc(k.mediablock.serialDisplay)})</span>
                    <span class="pill ${tagCls}">${esc(tagTxt)}</span>
                  </div>
                  <div class="kdm-row-bot">
                    <span class="selectable">${esc(k.windowCompactText)}</span>
                    <span class="selectable">dnQ: ${esc(k.mediablock.deviceDnQualifier)}</span>
                  </div>
                </div>`;
            }).join("")}
          </div>
        </div>`;
    }

    // 4. PEM Certificate Cards
    (data.pems || []).forEach(pem => {
      const pCls = pem.validityState === "valid" ? "pill-blue" : "pill-red";
      html += `
        <div class="detail-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-pem">PEM</span>
              <span class="detail-title">PEM Sertifika Ayrıntıları</span>
            </div>
            <span class="pill ${pCls}">${esc(pem.validityBadgeText)}</span>
          </div>
          <div class="kv-grid3">
            <div><div class="kv-lbl">MARKA</div><div class="kv-val selectable">${esc(pem.mediablock.manufacturer)}</div></div>
            <div><div class="kv-lbl">MODEL</div><div class="kv-val selectable">${esc(pem.mediablock.modelLabel)}</div></div>
            <div><div class="kv-lbl">MEDIABLOCK (SERİ NO)</div><div class="kv-val selectable">${esc(pem.mediablock.serialDisplay)}</div></div>
          </div>
          <div class="hr-line" style="margin: 8px 0 6px 0;"></div>
          <div class="mono-line selectable"><strong>Cihaz dnQualifier:</strong>&nbsp;&nbsp;${esc(pem.mediablock.deviceDnQualifier)}</div>
          <div class="mono-line selectable"><strong>Üretici dnQualifier:</strong>&nbsp;&nbsp;${esc(pem.mediablock.issuerDnQualifier)}</div>
        </div>`;
    });

    rightEl.innerHTML = html;
  }

  // ---------------- TAB 2: AYRINTILI İNCELEME & HIZ TESTİ ----------------
  document.getElementById("btnDeepPickDcp").addEventListener("click", () => send("deep_pick_dcp"));
  document.getElementById("btnDeepPickOv").addEventListener("click", () => send("deep_pick_ov"));
  document.getElementById("btnDeepPickKdm").addEventListener("click", () => send("deep_pick_kdm"));

  document.getElementById("btnDeepClearOv").addEventListener("click", () => {
    state.deepOvPath = "";
    document.getElementById("btnDeepPickOv").textContent = "İsteğe bağlı · Seç";
    document.getElementById("btnDeepClearOv").classList.add("hidden");
  });
  document.getElementById("btnDeepClearKdm").addEventListener("click", () => {
    state.deepKdmPath = "";
    document.getElementById("btnDeepPickKdm").textContent = "İsteğe bağlı · Seç";
    document.getElementById("btnDeepClearKdm").classList.add("hidden");
  });

  document.getElementById("btnDeepStart").addEventListener("click", () => {
    if (state.deepRunning) {
      send("deep_cancel");
      return;
    }
    if (!state.deepDcpPath) {
      showToast("Lütfen önce doğrulanacak DCP klasörünü seçin.");
      return;
    }
    setDeepRunning(true);
    send("deep_start", {
      dcpPath: state.deepDcpPath,
      ovPath: state.deepOvPath,
      kdmPath: state.deepKdmPath,
      verifySha1: document.getElementById("chkVerifySha1").checked
    });
  });

  document.getElementById("btnDeepClear").addEventListener("click", () => send("deep_clear"));

  function setDeepRunning(running) {
    state.deepRunning = running;
    const btn = document.getElementById("btnDeepStart");
    btn.textContent = running ? "Durdur" : "Doğrulamayı başlat";
    btn.classList.toggle("btn-danger", running);
  }

  // Speed Test Modal
  function runSpeedTest() {
    if (!state.deepDcpPath) {
      showToast("Hız testi için önce DCP klasörünü seçin.");
      return;
    }
    document.getElementById("speedModal").classList.remove("hidden");
    document.getElementById("speedModalBody").innerHTML = `<div class="empty-hint">Örnek MXF bloğu üzerinden okuma ve SHA-1 hızı ölçülüyor, lütfen bekleyin...</div>`;
    send("deep_speed_test", { dcpPath: state.deepDcpPath });
  }

  document.getElementById("btnDeepSpeedTest").addEventListener("click", runSpeedTest);
  document.getElementById("btnRetestSpeed").addEventListener("click", runSpeedTest);
  document.getElementById("btnCloseSpeedModal").addEventListener("click", () => document.getElementById("speedModal").classList.add("hidden"));
  document.getElementById("btnCloseSpeedModal2").addEventListener("click", () => document.getElementById("speedModal").classList.add("hidden"));
  document.getElementById("btnStartFromSpeedModal").addEventListener("click", () => {
    document.getElementById("speedModal").classList.add("hidden");
    if (!state.deepRunning && state.deepDcpPath) {
      document.getElementById("btnDeepStart").click();
    }
  });

  function renderSpeedResult(st) {
    const body = document.getElementById("speedModalBody");
    if (!st.ok) {
      body.innerHTML = `<div class="warn-strip">${esc(st.error)}</div>`;
      return;
    }
    body.innerHTML = `
      <div class="speed-dcp-strip">
        <div>
          <div class="kv-lbl">TEST EDİLEN DCP PAKETİ</div>
          <div class="kv-val selectable">${esc(st.folderName)}</div>
        </div>
        <div class="kv-val selectable" style="color:#3768e8;">${esc(st.totalPackageHuman)} · ${st.fileCount} Dosya</div>
      </div>
      <div class="speed-hero-grid">
        <div class="speed-metric-blue">
          <div class="kv-lbl" style="color:#3768e8;">ÖLÇÜLEN OKUMA + SHA-1 HIZI</div>
          <div class="speed-big selectable">${st.readSpeedMBps} MB/sn</div>
          <div style="font-size:11px; color:${st.isSlowBottleneck ? "#b73b2a" : "#53698d"}; font-weight:500;">${esc(st.connectionHint)}</div>
        </div>
        <div class="speed-metric-green">
          <div class="kv-lbl" style="color:#166548;">ORTALAMA TAHMİNİ TEST SÜRESİ</div>
          <div class="speed-big selectable" style="color:#166548;">${esc(st.estimatedFullText)}</div>
          <div style="font-size:11px; color:#287a5c; font-weight:500;">${esc(st.totalPackageHuman)} tam SHA-1 taraması için</div>
        </div>
      </div>
      <div class="speed-mode-box">
        <div class="speed-mode-row">
          <strong>●  Tam Ayrıntılı İnceleme (PKL SHA-1 + MXF + XSD)</strong>
          <strong style="color:#166548;">${esc(st.estimatedRangeText)}</strong>
        </div>
        <div class="hr-line" style="margin:6px 0;"></div>
        <div class="speed-mode-row">
          <span style="color:#53627a;">○  Hızlı Yapısal Kontrol (SHA-1 kapalı, yalnız XSD + MXF)</span>
          <strong style="color:#3768e8;">${esc(st.fastModeRangeText)}</strong>
        </div>
      </div>
      <div style="margin-top:10px; font-size:10px; color:#68768d;">
        ⓘ  Ölçüm, paketteki en büyük varlık (${esc(st.sampleFileName)}) üzerinden gerçek sıralı okuma ve SHA-1 hesaplanarak yapıldı.
      </div>`;
  }

  // Filter tabs in Deep Check
  document.querySelectorAll("#deepFilterBar .filter-tab").forEach(tab => {
    tab.addEventListener("click", () => {
      state.deepFilter = tab.dataset.filter;
      document.querySelectorAll("#deepFilterBar .filter-tab").forEach(t => t.classList.toggle("active", t === tab));
      renderDeepList();
    });
  });

  function renderDeepResult(d) {
    setDeepRunning(false);
    if (!d.ok) {
      document.getElementById("deepProgLabel").textContent = d.error || "İşlem durduruldu.";
      if (d.error) showToast(d.error);
      return;
    }

    state.deepData = d;
    state.selectedIssueIdx = 0;

    document.getElementById("deepProgFill").style.width = "100%";
    document.getElementById("deepProgLabel").textContent = d.hashVerified
      ? `✓ %100 Tamamlandı · ${d.assets.length} varlık SHA-1 (${d.averageSpeedMBps} MB/sn · ${d.durationSeconds} sn)`
      : `✓ Yapısal kontrol tamamlandı (${d.durationSeconds} sn · SHA-1 kapalı)`;

    document.getElementById("kpiStandard").textContent = `${d.standard} · ${d.packageType}`;
    document.getElementById("kpiSize").textContent = `${d.totalSizeHuman} · ${d.fileCount} Dosya`;
    document.getElementById("kpiChecks").textContent = `${d.totalChecks} / ${d.totalChecks}`;

    const issEl = document.getElementById("kpiIssues");
    issEl.textContent = `${d.errorCount} Hata · ${d.warningCount} Uyarı`;
    issEl.style.color = d.errorCount > 0 ? "#b73b2a" : (d.warningCount > 0 ? "#b25e09" : "#166548");

    const verdEl = document.getElementById("kpiVerdict");
    const verdSub = document.getElementById("kpiVerdictSub");
    if (d.valid) {
      verdEl.textContent = "✓ Geçerli DCP";
      verdEl.style.color = "#166548";
      verdSub.textContent = d.warningCount > 0 ? "Oynatmaya Hazır (Uyarı Var)" : "Kusursuz · Oynatmaya Hazır";
    } else {
      verdEl.textContent = "✗ Hatalı DCP";
      verdEl.style.color = "#b73b2a";
      verdSub.textContent = "Kritik hata tespit edildi";
    }

    const tabs = document.querySelectorAll("#deepFilterBar .filter-tab");
    tabs[0].textContent = `Tümü  ${d.totalChecks}`;
    tabs[1].textContent = `Hatalar  ${d.errorCount}`;
    tabs[2].textContent = `Uyarılar  ${d.warningCount}`;
    tabs[3].textContent = `Geçen Kontroller  ${d.passedCount}`;
    tabs[4].textContent = `CPL & MXF Varlıkları  ${d.assets.length}`;

    document.getElementById("deepFooterStatus").textContent =
      `${d.totalSizeHuman} DCP paketi doğrulandı · ${d.totalChecks} kontrolden ${d.passedCount} başarılı, ${d.warningCount} uyarı, ${d.errorCount} kritik hata`;

    renderDeepList();
    renderDeepInspector(d.issues && d.issues.length ? d.issues[0] : null);
  }

  function renderDeepList() {
    const d = state.deepData;
    const listEl = document.getElementById("deepFindingsList");
    if (!d) return;

    if (state.deepFilter === "assets") {
      listEl.innerHTML = d.assets.map(a => `
        <div class="finding-card ${a.ok ? "sev-PASSED" : "sev-ERROR"}">
          <div class="finding-top">
            <div><span class="pill ${a.ok ? "pill-green" : "pill-red"}">${esc(a.kind)}</span><span class="finding-title selectable">${esc(a.fileName)}</span></div>
            <span class="finding-code selectable">${esc(a.sizeHuman)}</span>
          </div>
          <div class="finding-msg selectable">${esc(a.details)} · <strong>${esc(a.hashStatus)}</strong></div>
          <div class="finding-asset selectable">UUID: ${esc(a.id)}</div>
        </div>`).join("");
      return;
    }

    const items = [];
    if (state.deepFilter === "all" || state.deepFilter === "errors" || state.deepFilter === "warnings") {
      (d.issues || []).forEach((iss, i) => {
        if (state.deepFilter === "errors" && iss.severity !== "ERROR") return;
        if (state.deepFilter === "warnings" && iss.severity !== "WARNING") return;
        items.push({ type: "issue", data: iss, idx: i });
      });
    }
    if (state.deepFilter === "all" || state.deepFilter === "passed") {
      (d.passedChecks || []).forEach(p => items.push({ type: "passed", data: p }));
    }

    if (!items.length) {
      listEl.innerHTML = `<div class="empty-hint">Bu filtrede kayıt bulunmuyor.</div>`;
      return;
    }

    listEl.innerHTML = items.map(entry => {
      if (entry.type === "issue") {
        const it = entry.data;
        const isErr = it.severity === "ERROR";
        const sel = entry.idx === state.selectedIssueIdx ? "selected" : "";
        return `
          <div class="finding-card sev-${it.severity} ${sel}" data-issue-idx="${entry.idx}">
            <div class="finding-top">
              <div><span class="pill ${isErr ? "pill-red" : "pill-amber"}">${isErr ? "HATA" : "UYARI"}</span><span class="finding-title selectable">${esc(it.title)}</span></div>
              <span class="finding-code selectable">${esc(it.code)}</span>
            </div>
            <div class="finding-msg selectable">${esc(it.message)}</div>
            <div class="finding-asset selectable">Varlık: ${esc(it.asset)}</div>
          </div>`;
      } else {
        const p = entry.data;
        return `
          <div class="finding-card sev-PASSED">
            <div class="finding-top">
              <div><span class="pill pill-green">GEÇTİ</span><span class="finding-title selectable">${esc(p.title)}</span></div>
              <span class="finding-code selectable">${esc(p.code)}</span>
            </div>
            <div class="finding-msg selectable">${esc(p.description)}</div>
            <div class="finding-asset selectable" style="color:#166548;">${esc(p.asset)}</div>
          </div>`;
      }
    }).join("");

    listEl.querySelectorAll("[data-issue-idx]").forEach(card => {
      card.addEventListener("click", () => {
        state.selectedIssueIdx = parseInt(card.dataset.issueIdx, 10);
        renderDeepList();
        renderDeepInspector(d.issues[state.selectedIssueIdx]);
      });
    });
  }

  function renderDeepInspector(issue) {
    const d = state.deepData;
    const pane = document.getElementById("deepInspectorPane");
    if (!d) return;

    let topHtml = `<div class="inspector-title">Seçili Bulgu Ayrıntısı</div>`;
    if (issue) {
      topHtml += `
        <div class="inspector-eyebrow" style="color:${issue.severity === "ERROR" ? "#b73b2a" : "#b25e09"};">
          ${issue.severity === "ERROR" ? "HATA" : "UYARI"} ${esc(issue.id)}  ·  ${esc(issue.code)}
        </div>
        <div class="cmp-box amber">
          <div class="cmp-lbl">PAKETTEKİ MEVCUT DEĞER / DURUM</div>
          <div class="cmp-val selectable">${esc(issue.currentValue || "-")}</div>
        </div>
        <div class="cmp-box blue">
          <div class="cmp-lbl">BEKLENEN STANDART BİÇİM</div>
          <div class="cmp-val selectable">${esc(issue.expectedValue || "-")}</div>
        </div>
        <div style="margin-top:8px; font-size:10.5px; font-weight:600; color:${issue.blocksPlayback ? "#b73b2a" : "#287a5c"};">
          ${issue.blocksPlayback ? "✗ " : "✓ "}${esc(issue.playabilityNote)}
        </div>`;
    } else {
      topHtml += `<div style="margin-top:10px; font-size:11.5px; color:#166548; font-weight:600;">✓ Pakette herhangi bir hata veya uyarı tespit edilmedi.</div>`;
    }

    const cpl = d.cpls && d.cpls.length ? d.cpls[0] : null;
    const kdmPill = cpl
      ? (cpl.encrypted
          ? (d.kdmInfo ? `<span class="pill pill-green">Şifreli · KDM Seçili</span>` : `<span class="pill pill-amber">Şifreli · KDM Gerekli</span>`)
          : `<span class="pill pill-green">Şifresiz · Açık</span>`)
      : "";

    let cplHtml = `
      <div class="hr-line" style="margin:14px 0 12px 0;"></div>
      <div class="detail-head">
        <span class="inspector-title" style="font-size:13px;">Paket CPL ve Varlık Özeti</span>
        ${kdmPill}
      </div>`;

    if (cpl) {
      cplHtml += `
        <div style="margin-top:6px;">
          <div class="tech-row"><span class="tech-k">Görüntü / Kare:</span><span class="tech-v selectable">${esc(cpl.resolutionText)} · ${esc(cpl.frameRateText)}</span></div>
          <div class="tech-row"><span class="tech-k">Ses Biçimi:</span><span class="tech-v selectable">${esc(cpl.soundText)}</span></div>
          <div class="tech-row"><span class="tech-k">Süre / Makara:</span><span class="tech-v selectable">${esc(cpl.durationText)}  ·  ${cpl.reelCount} Makara (Reel)</span></div>
          <div class="tech-row"><span class="tech-k">Şema / İmza:</span><span class="tech-v selectable">${esc(d.standard)} · ${cpl.signed ? "X.509 İmzalı" : "İmzasız"}</span></div>
          <div class="tech-row"><span class="tech-k">CPL UUID:</span><span class="tech-v selectable">${esc(cpl.cplId)}</span></div>
        </div>`;
    }

    pane.innerHTML = topHtml + cplHtml;
  }

  // ---------------- TAB 3: RAPOR ----------------
  function getReportOptions() {
    return {
      customTitle: state.titleManuallyEdited ? document.getElementById("inpReportTitle").value : "",
      format: state.reportFormat,
      language: document.getElementById("selReportLang").value,
      includeCplSummary: document.getElementById("chkRptCpl").checked,
      includeCompatibility: document.getElementById("chkRptCompat").checked,
      includeDeepIssues: document.getElementById("chkRptIssues").checked,
      includePassedChecks: document.getElementById("chkRptPassed").checked
    };
  }

  function requestReportPreview() {
    const langLabel = document.getElementById("selReportLang").value === "en" ? "English" : "Türkçe";
    document.getElementById("reportFooterMeta").textContent = `${state.reportFormat} Raporu · A4 · ${langLabel}`;
    send("report_preview", { options: getReportOptions() });
  }

  document.getElementById("inpReportTitle").addEventListener("input", () => {
    state.titleManuallyEdited = true;
    requestReportPreview();
  });

  document.querySelectorAll(".format-tile").forEach(tile => {
    tile.addEventListener("click", () => {
      state.reportFormat = tile.dataset.fmt;
      document.querySelectorAll(".format-tile").forEach(t => {
        const active = t === tile;
        t.classList.toggle("active", active);
        const titleDiv = t.querySelector(".fmt-title");
        titleDiv.textContent = (active ? "●   " : "○   ") + t.dataset.fmt;
      });
      requestReportPreview();
    });
  });

  ["chkRptCpl", "chkRptCompat", "chkRptIssues", "chkRptPassed", "selReportLang"].forEach(id => {
    document.getElementById(id).addEventListener("change", () => {
      if (id === "selReportLang" && !state.titleManuallyEdited) {
        document.getElementById("inpReportTitle").value = "";
      }
      requestReportPreview();
    });
  });

  document.getElementById("btnReportCopy").addEventListener("click", () => send("report_copy", { options: getReportOptions() }));
  document.getElementById("btnReportExport").addEventListener("click", () => send("report_export", { options: getReportOptions() }));

  // ---------------- TAB 4: YARDIM / HAKKINDA ----------------
  document.getElementById("btnShowLicenses").addEventListener("click", () => send("show_licenses"));
  document.getElementById("btnCloseLicenseModal").addEventListener("click", () => document.getElementById("licenseModal").classList.add("hidden"));
  document.getElementById("btnCloseLicenseModal2").addEventListener("click", () => document.getElementById("licenseModal").classList.add("hidden"));

  document.getElementById("btnCheckUpdates").addEventListener("click", () => {
    const box = document.getElementById("updateStatusBox");
    box.textContent = "GitHub sürümleri kontrol ediliyor...";
    box.classList.remove("hidden");
    send("check_updates");
  });

  // ---------------- C# -> JS MESSAGE RECEIVER ----------------
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", ev => {
      const msg = ev.data;
      if (!msg || !msg.type) return;
      const p = msg.payload || {};

      switch (msg.type) {
        case "simple_result":
          renderSimple(p);
          break;

        case "deep_folder_selected":
          if (p.field === "dcp") {
            state.deepDcpPath = p.path;
            document.getElementById("deepDcpPathText").textContent = p.path;
          } else if (p.field === "ov") {
            state.deepOvPath = p.path;
            document.getElementById("btnDeepPickOv").textContent = p.path.split(/[\\/]/).pop();
            document.getElementById("btnDeepClearOv").classList.remove("hidden");
          } else if (p.field === "kdm") {
            state.deepKdmPath = p.path;
            document.getElementById("btnDeepPickKdm").textContent = p.path.split(/[\\/]/).pop();
            document.getElementById("btnDeepClearKdm").classList.remove("hidden");
          }
          break;

        case "deep_progress":
          document.getElementById("deepProgFill").style.width = (p.pct || 0) + "%";
          document.getElementById("deepProgLabel").textContent = p.stage || "";
          break;

        case "deep_result":
          renderDeepResult(p);
          break;

        case "deep_cleared":
          state.deepData = null;
          state.deepDcpPath = "";
          document.getElementById("deepDcpPathText").textContent = "Doğrulanacak DCP klasörünü seçin veya buraya sürükleyin...";
          document.getElementById("deepProgFill").style.width = "0%";
          document.getElementById("deepProgLabel").textContent = "Hazır — DCP klasörünü seçip doğrulamayı başlatın";
          document.getElementById("kpiStandard").textContent = "—";
          document.getElementById("kpiSize").textContent = "—";
          document.getElementById("kpiChecks").textContent = "0 / 0";
          document.getElementById("kpiIssues").textContent = "0 Hata · 0 Uyarı";
          document.getElementById("kpiVerdict").textContent = "Bekleniyor";
          document.getElementById("kpiVerdictSub").textContent = "Henüz tarama yapılmadı";
          document.getElementById("deepFindingsList").innerHTML = `<div class="empty-hint">DCP doğrulaması tamamlandığında bulgular burada listelenir.</div>`;
          break;

        case "speed_test_result":
          renderSpeedResult(p);
          break;

        case "report_preview_result":
          if (!state.titleManuallyEdited) {
            document.getElementById("inpReportTitle").value = p.suggestedTitle || "";
          }
          document.getElementById("reportPreviewContainer").innerHTML = p.htmlPreview || "";
          document.getElementById("printContainer").innerHTML = p.htmlPreview || "";
          break;

        case "licenses_content":
          document.getElementById("licenseModalText").textContent = p.text || "";
          document.getElementById("licenseModal").classList.remove("hidden");
          break;

        case "update_result": {
          const box = document.getElementById("updateStatusBox");
          box.classList.remove("hidden");
          if (p.state === "update_available") {
            box.innerHTML = `${esc(p.message)} <a href="#" class="ext-link" data-url="${esc(p.releaseUrl)}">İndir</a>`;
          } else {
            box.textContent = p.message;
          }
          break;
        }

        case "toast":
          if (p.message) showToast(p.message);
          break;
      }
    });
  }

  send("ui_ready");
})();
