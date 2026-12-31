(function () {
  "use strict";

  const SUPPORTED_LANGS = ["tr", "en", "de", "es"];
  const LANG_NAMES = { tr: "Türkçe", en: "English", de: "Deutsch", es: "Español" };

  function detectInitialLang() {
    try {
      const saved = localStorage.getItem("baksi_lang");
      if (saved && SUPPORTED_LANGS.includes(saved)) return saved;
    } catch (_) {}
    const sys = (navigator.language || "tr").toLowerCase();
    for (const code of SUPPORTED_LANGS) {
      if (sys.startsWith(code)) return code;
    }
    return "en";
  }

  const state = {
    lang: detectInitialLang(),
    activeTab: "simple",
    simpleData: null,
    vaultData: { activeCinemaId: "ALL", totalCinemaCount: 0, totalScreenCount: 0, cinemas: [], screens: [], allScreens: [], conflicts: [], summaryText: "" },
    confirmDeleteCinemaId: "",
    kdmUnmatchedFilterOnly: false,
    selectedCplFilterId: "",
    moveQueue: [],
    activeMoveCtx: null,
    deepOvPath: "",
    deepVfPath: "",
    deepVf2Path: "",
    deepOvAutoDetected: false,
    deepKdmPath: "",
    deepRunning: false,
    deepData: null,
    deepFilter: "all",
    selectedIssueIdx: 0,
    reportFormat: "PDF",
    titleManuallyEdited: false,
    hasDesktopShortcut: false
  };

  function T(key, ...args) {
    const dict = (window.BAKSI_I18N && window.BAKSI_I18N[state.lang]) || window.BAKSI_I18N.tr;
    let val = dict[key] !== undefined ? dict[key] : (window.BAKSI_I18N.tr[key] || key);
    args.forEach((a, idx) => {
      val = val.replace(new RegExp("\\{" + idx + "\\}", "g"), a);
    });
    return val;
  }

  function send(action, extra) {
    const msg = Object.assign({ action, lang: state.lang }, extra || {});
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(msg);
    }
  }

  function esc(str) {
    const d = document.createElement("div");
    d.textContent = str == null ? "" : String(str);
    return d.innerHTML;
  }

  function stripHexFromSerial(raw) {
    return String(raw == null ? "" : raw)
      .replace(/\s*\((?:H\d+\s*\/\s*)?Hex:\s*[0-9A-Fa-f]+\)/gi, "")
      .trim() || "-";
  }

  function showToast(text, canClear) {
    const box = document.getElementById("toastBox");
    if (canClear) {
      box.innerHTML = `<span>${esc(text)}</span><button class="toast-action-btn" id="btnToastClearNow">${esc(T("btn_reset_all"))}</button>`;
      document.getElementById("btnToastClearNow").addEventListener("click", () => {
        box.classList.add("hidden");
        triggerFullReset();
      });
    } else {
      box.textContent = text;
    }
    box.classList.remove("hidden");
    clearTimeout(showToast._t);
    showToast._t = setTimeout(() => box.classList.add("hidden"), canClear ? 7000 : 3400);
  }

  // ---------------- LANGUAGE APPLICATION ----------------
  function applyLanguage(lang, notifyBackend) {
    if (!SUPPORTED_LANGS.includes(lang)) lang = "tr";
    state.lang = lang;
    try { localStorage.setItem("baksi_lang", lang); } catch (_) {}
    document.documentElement.lang = lang;

    document.querySelectorAll("#langSwitcher .lang-btn").forEach(b => {
      b.classList.toggle("active", b.dataset.lang === lang);
    });

    document.querySelectorAll("[data-i18n]").forEach(el => {
      el.textContent = T(el.dataset.i18n);
    });
    document.querySelectorAll("[data-i18n-html]").forEach(el => {
      el.innerHTML = T(el.dataset.i18nHtml);
    });

    // Sync report language selector if user hasn't manually diverged
    document.getElementById("selReportLang").value = lang;
    if (!state.titleManuallyEdited) {
      document.getElementById("inpReportTitle").value = "";
    }

    // Refresh dynamic texts
    refreshDeepInputRows();
    if (!state.deepKdmPath) {
      document.getElementById("btnDeepPickKdm").textContent = T("opt_choose");
    }
    refreshShortcutButtons();
    setDeepRunning(state.deepRunning);

    if (state.deepData) {
      renderDeepResult(state.deepData);
    } else {
      resetDeepVisualsOnly();
    }

    if (state.simpleData) {
      renderSimple(state.simpleData);
    } else {
      renderSimple({ files: [], cpls: [], kdms: [], pems: [], totalSummaryText: "0", bottomStatusText: "" });
    }

    renderVault(state.vaultData);

    if (notifyBackend) {
      send("set_lang", { lang });
      if (state.activeTab === "report") {
        requestReportPreview();
      }
    }
  }

  document.querySelectorAll("#langSwitcher .lang-btn").forEach(btn => {
    btn.addEventListener("click", () => applyLanguage(btn.dataset.lang, true));
  });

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

  document.addEventListener("click", e => {
    const link = e.target.closest(".ext-link");
    if (link) {
      e.preventDefault();
      send("open_url", { url: link.dataset.url || "https://www.cineops.com.tr" });
    }
  });

  // ---------------- DRAG & DROP ----------------
  function wireDropzone(el, mode, stopProp) {
    if (!el) return;
    el.addEventListener("dragover", e => {
      e.preventDefault();
      if (stopProp) e.stopPropagation();
      window.__baksiHoverDropMode = mode;
      el.classList.add("drag-over");
    });
    el.addEventListener("dragleave", e => {
      if (stopProp) e.stopPropagation();
      el.classList.remove("drag-over");
    });
    el.addEventListener("drop", e => {
      e.preventDefault();
      if (stopProp) e.stopPropagation();
      el.classList.remove("drag-over");
      const files = e.dataTransfer && e.dataTransfer.files ? Array.from(e.dataTransfer.files) : [];
      if (!files.length) return;
      if (window.chrome && window.chrome.webview && window.chrome.webview.postMessageWithAdditionalObjects) {
        const msg = { action: "drop_files", mode, lang: state.lang };
        if (mode === "vault" && state.vaultData && state.vaultData.activeCinemaId && state.vaultData.activeCinemaId !== "ALL") {
          msg.cinemaId = state.vaultData.activeCinemaId;
        }
        window.chrome.webview.postMessageWithAdditionalObjects(msg, files);
      }
    });
  }
  wireDropzone(document.getElementById("simpleDropzone"), "simple", false);
  wireDropzone(document.getElementById("deepDropzone"), "deep", false);
  wireDropzone(document.getElementById("deepVfDropzone"), "deep_vf", true);
  wireDropzone(document.getElementById("deepVf2Dropzone"), "deep_vf2", true);
  wireDropzone(document.getElementById("vaultDropzone"), "vault", false);

  // ---------------- DESKTOP SHORTCUT ----------------
  function refreshShortcutButtons() {
    const sbBtn = document.getElementById("btnSidebarShortcut");
    if (sbBtn) {
      sbBtn.textContent = state.hasDesktopShortcut ? T("btn_desktop_shortcut_done") : T("btn_desktop_shortcut_short");
      sbBtn.classList.toggle("shortcut-ready", !!state.hasDesktopShortcut);
    }
  }
  const btnSidebarSc = document.getElementById("btnSidebarShortcut");
  if (btnSidebarSc) btnSidebarSc.addEventListener("click", () => send("create_desktop_shortcut"));
  const btnHelpSc = document.getElementById("btnHelpShortcut");
  if (btnHelpSc) btnHelpSc.addEventListener("click", () => send("create_desktop_shortcut"));

  // Block accidental browser refresh / view-source / print shortcuts while keeping Ctrl+C/V/X/A/Z
  document.addEventListener("keydown", e => {
    const k = (e.key || "").toLowerCase();
    const ctrl = e.ctrlKey || e.metaKey;
    if (e.key === "F5" || e.key === "F3" || e.key === "F7" || e.key === "F12") {
      e.preventDefault();
      return;
    }
    if (e.altKey && (e.key === "ArrowLeft" || e.key === "ArrowRight")) {
      e.preventDefault();
      return;
    }
    if (ctrl && (k === "r" || k === "u" || k === "p" || k === "g" || k === "f" || k === "j" || (e.shiftKey && k === "i"))) {
      e.preventDefault();
    }
  });

  // ---------------- FULL RESET ("EKRANI TEMİZLE") ----------------
  function triggerFullReset() {
    state.titleManuallyEdited = false;
    state.selectedCplFilterId = "";
    document.getElementById("inpReportTitle").value = "";
    send("reset_all");
  }

  document.getElementById("btnResetAll").addEventListener("click", triggerFullReset);

  // ---------------- TAB 1: BASİT İNCELEME ----------------
  document.getElementById("btnSimplePickFiles").addEventListener("click", () => send("simple_pick_files"));
  document.getElementById("btnSimplePickOv").addEventListener("click", () => send("simple_pick_ov"));
  document.getElementById("btnSimplePickVf").addEventListener("click", () => send("simple_pick_vf"));
  document.getElementById("btnSimplePickFolder").addEventListener("click", () => send("simple_pick_folder"));
  document.getElementById("btnSimpleClear").addEventListener("click", () => {
    state.titleManuallyEdited = false;
    state.kdmUnmatchedFilterOnly = false;
    state.selectedCplFilterId = "";
    send("simple_clear");
  });

  const selSimpleScope = document.getElementById("selSimpleCinemaScope");
  if (selSimpleScope) {
    selSimpleScope.addEventListener("change", () => {
      state.kdmUnmatchedFilterOnly = false;
      send("vault_set_active_cinema", { cinemaId: selSimpleScope.value || "ALL" });
    });
  }

  function refreshSimpleScopeBar() {
    const bar = document.getElementById("simpleChainScopeBar");
    const sel = document.getElementById("selSimpleCinemaScope");
    if (!bar || !sel) return;
    const cinemas = (state.vaultData && state.vaultData.cinemas) || [];
    if (cinemas.length <= 1) {
      bar.classList.add("hidden");
      return;
    }
    bar.classList.remove("hidden");
    const totalScr = state.vaultData.totalScreenCount || 0;
    const activeId = state.vaultData.activeCinemaId || "ALL";
    let opts = `<option value="ALL"${activeId === "ALL" ? " selected" : ""}>${esc(T("s_scope_all", cinemas.length, totalScr))}</option>`;
    cinemas.forEach(c => {
      opts += `<option value="${esc(c.id)}"${c.id === activeId ? " selected" : ""}>${esc(c.cinemaName)} (${c.screenCount})</option>`;
    });
    sel.innerHTML = opts;
  }

  function renderSimple(data) {
    state.simpleData = data;
    document.getElementById("simpleFileSummary").textContent = data.totalSummaryText || "0";
    document.getElementById("simpleFooterStatus").textContent = data.bottomStatusText || "";

    const listEl = document.getElementById("simpleFileList");
    if (!data.files || data.files.length === 0) {
      listEl.innerHTML = `<div class="empty-hint">${esc(T("empty_files"))}</div>`;
    } else {
      listEl.innerHTML = data.files.map(f => {
        let cls = "pill-muted";
        if (f.kind === "CPL") cls = "pill-cpl";
        else if (f.kind === "KDM") cls = "pill-kdm";
        else if (f.kind === "PEM") cls = "pill-pem";
        else if (f.kind === "DCP" || f.kind === "PKL" || f.kind === "AMAP" || f.kind === "VOL") cls = f.valid ? "pill-blue" : "pill-red";
        const stCls = f.valid === false ? "file-status err" : "file-status";
        return `
          <div class="file-row">
            <div class="file-badge ${cls}">${esc(f.kind)}</div>
            <div class="file-info">
              <div class="file-name selectable" title="${esc(f.fileName)}">${esc(f.fileName)}</div>
              <div class="file-meta selectable">${esc(f.metaSummary)}</div>
            </div>
            <span class="${stCls}">${esc(f.statusText)}</span>
            <button class="file-remove" data-remove="${esc(f.filePath)}" title="×">×</button>
          </div>`;
      }).join("");

      listEl.querySelectorAll("[data-remove]").forEach(btn => {
        btn.addEventListener("click", () => send("simple_remove_file", { path: btn.dataset.remove }));
      });
    }

    const rightEl = document.getElementById("simpleResultsPane");
    const hasAny = (data.packages && data.packages.length) || (data.cpls && data.cpls.length) || (data.kdms && data.kdms.length) || (data.pems && data.pems.length);
    if (!hasAny) {
      rightEl.innerHTML = `
        <div class="empty-results-card">
          <div class="empty-results-title">${esc(T("empty_res_title"))}</div>
          <div class="empty-results-sub">${T("empty_res_sub")}</div>
        </div>`;
      return;
    }

    let html = "";

    if (data.compatibility && data.compatibility.visible) {
      const c = data.compatibility;
      const lvlCls = c.level === "error" ? "error" : (c.level === "warn" ? "warn" : "");
      const icon = c.level === "error" ? "✗   " : (c.level === "warn" ? "⚠   " : "✓   ");
      const detailsHtml = (c.details && c.details.length)
        ? `<div class="compat-details-note selectable">ⓘ  ${c.details.map(d => esc(d)).join("  ·  ")}</div>`
        : "";
      const hasAnyPill = c.dcpPkgPillText || c.ovVfPillText || c.cplKdmPillText || c.kdmPemPillText;
      html += `<div class="compat-banner ${lvlCls}">
        <div class="compat-headline selectable">${icon}${esc(c.headline)}</div>
        ${hasAnyPill ? `<div class="compat-pills">
          ${c.dcpPkgPillText ? `<div class="compat-pill ${c.dcpPkgState === "error" ? "error" : (c.dcpPkgState === "warn" ? "warn" : "")} selectable">${esc(c.dcpPkgPillText)}</div>` : ""}
          ${c.ovVfPillText ? `<div class="compat-pill ${c.ovVfState === "error" ? "error" : (c.ovVfState === "warn" ? "warn" : "")} selectable">${esc(c.ovVfPillText)}</div>` : ""}
          ${c.cplKdmPillText ? `<div class="compat-pill ${c.cplKdmState === "error" ? "error" : (c.cplKdmState === "warn" ? "warn" : "")} selectable">${esc(c.cplKdmPillText)}</div>` : ""}
          ${c.kdmPemPillText ? `<div class="compat-pill ${c.kdmPemState === "error" ? "error" : (c.kdmPemState === "warn" ? "warn" : "")} selectable">${esc(c.kdmPemPillText)}</div>` : ""}
        </div>` : ""}
        ${detailsHtml}
      </div>`;
    }

    (data.packages || []).forEach(pkg => {
      const cardStateCls = !pkg.valid ? "pkg-invalid" : (pkg.hasWarnings ? "pkg-warn" : "");
      const verdictPillCls = !pkg.valid ? "pill-red" : (pkg.hasWarnings ? "pill-amber" : "pill-green");
      const stdBadgeTxt = (pkg.standard && pkg.standard !== "-") ? `${pkg.standard} · ${pkg.packageType || "OV"}` : (pkg.packageType || "DCP");
      const pkgTypeCls = pkg.packageType === "VF" ? "pill-amber" : "pill-blue";
      const pillars = [pkg.assetMap, pkg.volIndex, pkg.pkl, pkg.cpl].filter(Boolean);
      const pillarsHtml = pillars.map(p => {
        const boxCls = p.state === "error" ? "error" : (p.state === "warn" ? "warn" : "ok");
        return `
          <div class="dcp-pillar-box ${boxCls}">
            <div class="dcp-pillar-top">
              <span class="dcp-pillar-name">${esc(p.name)}</span>
              <span class="dcp-pillar-badge selectable">${esc(p.badgeText)}</span>
            </div>
            <div class="dcp-pillar-file selectable" title="${esc(p.fileName)}">${esc(p.fileName || "-")}</div>
            <div class="dcp-pillar-sum selectable" title="${esc(p.summaryText)}">${esc(p.summaryText || "")}</div>
          </div>`;
      }).join("");

      const errLinesHtml = (pkg.errors || []).map(e => `<div class="dcp-pkg-issue-line err selectable">✗  ${esc(e)}</div>`).join("");
      const warnLinesHtml = (pkg.warnings || []).map(w => `<div class="dcp-pkg-issue-line warn selectable">⚠  ${esc(w)}</div>`).join("");
      const issuesWrapHtml = (errLinesHtml || warnLinesHtml)
        ? `<div class="dcp-pkg-issues">${errLinesHtml}${warnLinesHtml}</div>`
        : "";

      html += `
        <div class="detail-card dcp-pkg-card ${cardStateCls}">
          <div class="detail-head">
            <div class="detail-head-left" style="min-width:0;">
              <span class="pill ${pkg.valid ? "pill-blue" : "pill-red"}">DCP</span>
              <span class="pill ${pkgTypeCls}">${esc(stdBadgeTxt)}</span>
              <span class="detail-title selectable" style="overflow:hidden; text-overflow:ellipsis; white-space:nowrap;" title="${esc(pkg.folderName)}">${esc(pkg.folderName)}</span>
            </div>
            <span class="pill ${verdictPillCls}">${esc(pkg.statusBadgeText)}</span>
          </div>
          <div class="dcp-pillars-grid">${pillarsHtml}</div>
          ${issuesWrapHtml}
        </div>`;
    });

    const activeBranchId = (!state.kdmUnmatchedFilterOnly && data.activeCinemaId && data.activeCinemaId !== "ALL" && (data.vaultCinemaCount || 0) > 1)
      ? data.activeCinemaId
      : "ALL";
    const activeCovObj = (data.cinemaCoverages || []).find(c => c.cinemaId === activeBranchId) || null;
    if (state.kdmUnmatchedFilterOnly && (!data.unmatchedKdmCount || data.unmatchedKdmCount <= 0)) {
      state.kdmUnmatchedFilterOnly = false;
    }

    if (data.cinemaCoverages && data.cinemaCoverages.length > 0) {
      const anyMissingAll = !!data.allMissingCopyText;
      const showResetAllBtn = (activeBranchId !== "ALL" || state.kdmUnmatchedFilterOnly) && (data.kdms && data.kdms.length > 0);
      html += `
        <div class="detail-card chain-cov-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="detail-title">${esc(T("s_cov_title"))}</span>
            </div>
            <div style="display:flex; align-items:center; gap:6px;">
              ${showResetAllBtn
                ? `<button class="btn-mini" data-select-branch="ALL">${esc(T("s_cov_show_all", data.kdms.length))}</button>`
                : ""}
              ${anyMissingAll && data.cinemaCoverages.length > 1
                ? `<button class="btn-mini" data-copy-missing-raw="${esc(data.allMissingCopyText)}">${esc(T("s_cov_copy_all"))}</button>`
                : ""}
            </div>
          </div>
          <div class="chain-cov-list">
            ${data.cinemaCoverages.map(cov => {
              const missingCnt = Math.max(0, cov.totalScreens - cov.matchedScreens);
              const isSelected = !state.kdmUnmatchedFilterOnly && activeBranchId !== "ALL" && cov.cinemaId === activeBranchId;
              const rowCls = (cov.state === "complete" ? "cov-complete" : (cov.state === "partial" ? "cov-partial" : "cov-none")) + (isSelected ? " branch-selected" : "");
              const pillCls = cov.state === "complete" ? "pill-green" : (cov.state === "partial" ? "pill-amber" : "pill-red");
              const pillTxt = cov.state === "complete"
                ? T("s_cov_all_ok", cov.matchedScreens, cov.totalScreens)
                : (cov.state === "partial"
                    ? T("s_cov_partial", cov.matchedScreens, cov.totalScreens, missingCnt)
                    : T("s_cov_none", cov.totalScreens));
              const mailSub = cov.kdmEmail ? ` <span style="font-weight:500; color:#68768d; font-size:11px;">(${esc(cov.kdmEmail)})</span>` : "";
              const selDot = isSelected ? `<span class="branch-sel-dot"></span>` : "";
              return `
                <div class="chain-cov-row ${rowCls}" data-select-branch="${esc(cov.cinemaId)}" title="${esc(T("s_cov_click_tip"))}">
                  <div class="chain-cov-top">
                    <span class="chain-cov-name selectable">${selDot}${esc(cov.cinemaName)}${mailSub}</span>
                    <span class="pill ${pillCls}">${esc(pillTxt)}</span>
                  </div>
                  ${cov.missingScreenNames && cov.missingScreenNames.length > 0 ? `
                    <div class="chain-cov-missing">
                      <span class="selectable">${esc(T("s_cov_missing_lbl", cov.missingScreenNames.join(", ")))}</span>
                      ${cov.missingCopyText ? `<button class="btn-mini" data-copy-missing-raw="${esc(cov.missingCopyText)}">${esc(T("s_cov_copy_one"))}</button>` : ""}
                    </div>` : ""}
                </div>`;
            }).join("")}
            ${data.unmatchedKdmCount > 0 ? `
              <div class="chain-cov-row cov-none${state.kdmUnmatchedFilterOnly ? " branch-selected" : ""}" data-select-branch="__UNMATCHED__" title="${esc(T("s_cov_click_tip"))}">
                <div class="chain-cov-top">
                  <span class="chain-cov-name selectable">${state.kdmUnmatchedFilterOnly ? `<span class="branch-sel-dot"></span>` : ""}${esc(T("s_cov_unmatched_row"))}</span>
                  <span class="pill pill-red">${esc(T("s_cov_unmatched_cnt", data.unmatchedKdmCount))}</span>
                </div>
              </div>` : ""}
          </div>
        </div>`;
    }

    const totalCpls = (data.cpls || []).length;
    const hasLoadedKdms = !!(data.kdms && data.kdms.length > 0);
    if (state.selectedCplFilterId && !(data.cpls || []).some(c => c.cplId === state.selectedCplFilterId)) {
      state.selectedCplFilterId = "";
    }

    if (totalCpls > 0) {
      const canFilterByCpl = totalCpls > 1 && hasLoadedKdms;
      const cplCardsHtml = (data.cpls || []).map((cpl, cIdx) => {
        const encCls = cpl.encrypted ? "pill-amber" : "pill-green";
        const encTxt = cpl.encrypted ? T("enc_req") : T("enc_clear");
        const pkgType = cpl.packageType || "OV";
        const pkgCls = pkgType === "VF" ? "pill-amber" : "pill-blue";
        const isSelCpl = canFilterByCpl && state.selectedCplFilterId === cpl.cplId;
        const cardExtraCls = (canFilterByCpl ? " cpl-filterable" : "") + (isSelCpl ? " cpl-selected" : "");
        const idxPrefix = totalCpls > 1 ? ` #${cIdx + 1}` : "";
        let kdmCountBadge = "";
        if (hasLoadedKdms) {
          kdmCountBadge = cpl.matchedKdmCount > 0
            ? `<span class="pill pill-green">${esc(T("cpl_kdm_cnt_badge", cpl.matchedKdmCount))}</span>`
            : (cpl.encrypted ? `<span class="pill pill-muted">${esc(T("cpl_no_kdm_badge"))}</span>` : "");
        }
        return `
          <div class="detail-card${cardExtraCls}" ${canFilterByCpl ? `data-select-cpl="${esc(cpl.cplId)}" title="${esc(T("cpl_filter_tip"))}"` : ""}>
            <div class="detail-head">
              <div class="detail-head-left">
                <span class="pill pill-cpl">CPL${idxPrefix}</span>
                <span class="pill ${pkgCls}">${esc(pkgType)}</span>
                <span class="detail-title">${esc(T("cpl_details"))}</span>
                ${kdmCountBadge}
              </div>
              <span class="pill ${encCls}">${esc(encTxt)}</span>
            </div>
            <div class="cpl-main-title selectable">${esc(cpl.contentTitle)}</div>
            <div class="kv-grid3">
              <div><div class="kv-lbl">${esc(T("lbl_std_fps"))}</div><div class="kv-val selectable">${esc(cpl.standard)} · ${esc(cpl.frameRateText)}</div></div>
              <div><div class="kv-lbl">${esc(T("lbl_pic_snd"))}</div><div class="kv-val selectable">${esc(cpl.resolutionText)} · ${esc(cpl.soundText)}</div></div>
              <div><div class="kv-lbl">${esc(T("lbl_duration"))}</div><div class="kv-val selectable">${esc(cpl.durationText)}</div></div>
            </div>
            <div class="mono-line selectable">CPL UUID:  ${esc(cpl.cplId)}</div>
            ${cpl.ovLinkState && cpl.ovLinkState !== "none" && cpl.ovLinkNote ? `<div class="ov-link-line ${esc(cpl.ovLinkState)} selectable">${esc(cpl.ovLinkNote)}</div>` : ""}
            ${cpl.isStandaloneCplFile ? `<div class="ov-link-line standalone-hint selectable">${esc(T("cpl_standalone_note"))}</div>` : ""}
          </div>`;
      }).join("");

      html += totalCpls >= 3
        ? `<div class="multi-cpl-scroll">${cplCardsHtml}</div>`
        : cplCardsHtml;
    }

    const isKdmProblematic = k =>
      k.validityState === "expired" ||
      k.cplMatchState === "mismatch" ||
      k.cplMatchState === "missing_keys" ||
      k.pemMatchState === "mismatch";

    const hasBranchContext = (data.cinemaCoverages && data.cinemaCoverages.length > 0) || activeBranchId !== "ALL" || state.kdmUnmatchedFilterOnly || !!state.selectedCplFilterId;

    if (data.kdms && data.kdms.length === 1 && !hasBranchContext) {
      const k = data.kdms[0];
      const vCls = k.validityState === "active" ? "pill-green" : (k.validityState === "expired" ? "pill-red" : "pill-amber");
      const hallPill = k.matchedScreenName
        ? `<span class="pill pill-green">${esc(T("kdm_hall_ok", k.matchedScreenName))}</span>`
        : ((data.vaultScreenCount > 0 && (!data.pems || data.pems.length === 0))
            ? `<span class="pill pill-red">${esc(T("kdm_hall_none"))}</span>`
            : "");
      html += `
        <div class="detail-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-kdm">KDM</span>
              <span class="detail-title">${esc(T("kdm_details"))}</span>
              ${hallPill}
            </div>
            <span class="pill ${vCls}">${esc(k.validityBadgeText)}</span>
          </div>
          <div class="kv-grid2">
            <div><div class="kv-lbl">${esc(T("lbl_target_srv"))}</div><div class="kv-val selectable">${esc(k.mediablock.manufacturer)} · ${esc(k.mediablock.modelLabel)} (${esc(k.mediablock.serialDisplay)})</div></div>
            <div><div class="kv-lbl">${esc(T("lbl_start_end"))}</div><div class="kv-val selectable">${esc(k.windowCompactText)}</div></div>
          </div>
          ${k.matchedCplTitle ? `<div class="kdm-cpl-tag selectable">✓ ${esc(T("kdm_unlocked_cpl_lbl"))} ${esc(k.matchedCplTitle)}</div>` : ""}
          <div class="mono-line selectable">${esc(T("lbl_target_cpl"))}  ${esc(k.targetCplId)} ${k.cplMatchState === "matched" ? " ✓" : (k.cplMatchState === "mismatch" ? " ✗" : "")}</div>
          <div class="mono-line selectable">${esc(T("lbl_target_dnq"))}  ${esc(k.mediablock.deviceDnQualifier)} ${k.pemMatchState === "matched" ? " ✓" : (k.pemMatchState === "mismatch" ? " ✗" : "")}</div>
        </div>`;
    } else if (data.kdms && data.kdms.length >= 1) {
      let visibleKdms;
      let missingScreensToRender = [];
      let scopeBadgeHtml = "";

      if (state.kdmUnmatchedFilterOnly) {
        visibleKdms = data.kdms.filter(k => !k.matchedCinemaId);
        scopeBadgeHtml = `<span class="pill pill-red">${esc(T("s_cov_unmatched_cnt", visibleKdms.length))}</span>`;
      } else if (activeBranchId !== "ALL") {
        visibleKdms = data.kdms.filter(k => k.matchedCinemaId === activeBranchId);
        if (activeCovObj && activeCovObj.missingScreens && activeCovObj.missingScreens.length > 0) {
          missingScreensToRender = activeCovObj.missingScreens;
        }
        const bLabel = (activeCovObj && activeCovObj.cinemaName) || data.activeCinemaName || "";
        if (bLabel) {
          scopeBadgeHtml = `<span class="pill pill-blue">${esc(bLabel)}</span>`;
        }
      } else {
        visibleKdms = data.kdms.slice();
        (data.cinemaCoverages || []).forEach(cov => {
          if (cov.missingScreens && cov.missingScreens.length > 0) {
            missingScreensToRender = missingScreensToRender.concat(cov.missingScreens);
          }
        });
      }

      if (state.selectedCplFilterId) {
        visibleKdms = visibleKdms.filter(k => String(k.targetCplId || "").toLowerCase() === String(state.selectedCplFilterId).toLowerCase());
        missingScreensToRender = [];
        const selCplObj = (data.cpls || []).find(c => c.cplId === state.selectedCplFilterId);
        if (selCplObj) {
          scopeBadgeHtml += ` <span class="pill pill-cpl" title="${esc(selCplObj.contentTitle)}">${esc(selCplObj.contentTitle.slice(0, 26))}${selCplObj.contentTitle.length > 26 ? "…" : ""}</span>`;
          scopeBadgeHtml += ` <button class="btn-mini" data-reset-cpl-filter="1">${esc(T("cpl_show_all_kdms", data.kdms.length))}</button>`;
        }
      }

      // Sort: failed/expired/mismatched KDMs FIRST, then by Cinema Name -> Salon Number!
      visibleKdms = visibleKdms.slice().sort((a, b) => {
        const pa = isKdmProblematic(a) ? 0 : 1;
        const pb = isKdmProblematic(b) ? 0 : 1;
        if (pa !== pb) return pa - pb;
        const ca = String(a.matchedCinemaName || "\uffff");
        const cb = String(b.matchedCinemaName || "\uffff");
        const cCmp = ca.localeCompare(cb, state.lang);
        if (cCmp !== 0) return cCmp;
        const sa = typeof a.matchedScreenSortOrder === "number" ? a.matchedScreenSortOrder : 999;
        const sb = typeof b.matchedScreenSortOrder === "number" ? b.matchedScreenSortOrder : 999;
        return sa - sb;
      });

      const okCnt = visibleKdms.filter(x => !isKdmProblematic(x)).length;
      const denomCnt = visibleKdms.length + missingScreensToRender.length;
      const allHealthy = denomCnt > 0 && okCnt === denomCnt;

      const missingRowsHtml = missingScreensToRender.map(ms => {
        const hallDisp = activeBranchId !== "ALL" ? ms.screenName : (ms.fullDisplayName || ms.screenName);
        return `
          <div class="kdm-row-card mismatched">
            <div class="kdm-row-top">
              <span class="kv-val selectable"><span class="pill pill-red" style="margin-right:6px;">${esc(hallDisp)}</span>${esc(ms.manufacturer)} · ${esc(ms.modelLabel)} (${esc(ms.serialDisplay)})</span>
              <span class="pill pill-red">${esc(T("s_kdm_missing_badge"))}</span>
            </div>
            <div class="kdm-row-bot">
              <span class="selectable" style="color:#96271b; font-weight:600;">${esc(ms.cinemaName ? (ms.cinemaName + " · " + ms.screenName) : ms.screenName)}</span>
              <span class="selectable">dnQ: ${esc(ms.deviceDnQualifier)}</span>
            </div>
          </div>`;
      }).join("");

      const kdmRowsHtml = visibleKdms.map((k, idx) => {
        const dispScreenLabel = (activeBranchId !== "ALL" && k.matchedScreenShortName)
          ? k.matchedScreenShortName
          : k.matchedScreenName;

        let tagTxt = k.validityBadgeText;
        let tagCls = k.validityState === "active" ? "pill-green" : "pill-red";
        let rowCls = "";

        if (k.cplMatchState === "mismatch") {
          tagTxt = T("tag_cpl_err");
          tagCls = "pill-red";
          rowCls = "mismatched";
        } else if (k.cplMatchState === "missing_keys") {
          tagTxt = T("s_kdm_missing_keys_badge");
          tagCls = "pill-red";
          rowCls = "mismatched";
        } else if (k.pemMatchState === "mismatch") {
          tagTxt = T("kdm_hall_none");
          tagCls = "pill-red";
          rowCls = "mismatched";
        } else if (k.validityState === "expired") {
          tagTxt = k.validityBadgeText;
          tagCls = "pill-red";
          rowCls = "mismatched";
        } else if (k.cplMatchState === "matched" && k.pemMatchState === "matched") {
          tagTxt = dispScreenLabel ? `✓ ${dispScreenLabel} · CPL + PEM` : T("tag_cpl_pem_ok");
          tagCls = "pill-green";
          rowCls = "matched-pem";
        } else if (k.pemMatchState === "matched" && k.cplMatchState === "none") {
          tagTxt = T("kdm_hall_ok", dispScreenLabel || "PEM");
          tagCls = "pill-green";
          rowCls = "matched-pem";
        } else if (k.cplMatchState === "matched") {
          tagTxt = T("tag_cpl_ok");
          tagCls = "pill-blue";
        }

        const hallPillCls = rowCls === "mismatched" ? "pill-red" : "pill-green";
        const hallPrefix = dispScreenLabel
          ? `<span class="pill ${hallPillCls}" style="margin-right:6px;">${esc(dispScreenLabel)}</span>`
          : "";
        const showCplTitleOnRow = totalCpls > 1 && k.matchedCplTitle;
        return `
          <div class="kdm-row-card ${rowCls}">
            <div class="kdm-row-top">
              <span class="kv-val selectable">${String(idx + 1).padStart(2, "0")}&nbsp;&nbsp;${hallPrefix}${esc(k.mediablock.manufacturer)} · ${esc(k.mediablock.modelLabel)} (${esc(k.mediablock.serialDisplay)})</span>
              <span class="pill ${tagCls}">${esc(tagTxt)}</span>
            </div>
            ${showCplTitleOnRow ? `<div class="kdm-cpl-tag selectable">✓ ${esc(T("kdm_unlocked_cpl_lbl"))} ${esc(k.matchedCplTitle)}</div>` : ""}
            <div class="kdm-row-bot">
              <span class="selectable">${esc(k.windowCompactText)}</span>
              <span class="selectable">dnQ: ${esc(k.mediablock.deviceDnQualifier)}</span>
            </div>
          </div>`;
      }).join("");

      const emptyBranchHtml = (!missingRowsHtml && !kdmRowsHtml)
        ? `<div class="empty-hint" style="padding:14px 4px;">${esc(T("s_kdm_empty_branch"))}</div>`
        : "";

      html += `
        <div class="detail-card kdm-scroll-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-kdm">KDM</span>
              <span class="detail-title">${esc(T("kdm_details"))}</span>
              ${scopeBadgeHtml}
              <span class="pill pill-muted">${visibleKdms.length} KDM</span>
            </div>
            <span class="pill ${allHealthy ? "pill-green" : "pill-amber"}">${okCnt} / ${denomCnt} ${esc(T("lbl_valid_cnt"))}</span>
          </div>
          <div class="kdm-list-viewport">
            ${missingRowsHtml}
            ${kdmRowsHtml}
            ${emptyBranchHtml}
          </div>
        </div>`;
    }

    (data.pems || []).forEach(pem => {
      const pCls = pem.validityState === "valid" ? "pill-blue" : "pill-red";
      const vaultActionHtml = pem.matchedScreenName
        ? `<span class="pill pill-green">${esc(T("v_saved_as", pem.matchedScreenName))}</span>`
        : `<button class="btn-mini" data-save-loaded-pem="${esc(pem.filePath)}">${esc(T("v_btn_save_here"))}</button>`;
      html += `
        <div class="detail-card">
          <div class="detail-head">
            <div class="detail-head-left">
              <span class="pill pill-pem">PEM</span>
              <span class="detail-title">${esc(T("pem_details"))}</span>
              ${vaultActionHtml}
            </div>
            <span class="pill ${pCls}">${esc(pem.validityBadgeText)}</span>
          </div>
          <div class="kv-grid3">
            <div><div class="kv-lbl">${esc(T("lbl_brand"))}</div><div class="kv-val selectable">${esc(pem.mediablock.manufacturer)}</div></div>
            <div><div class="kv-lbl">${esc(T("lbl_model"))}</div><div class="kv-val selectable">${esc(pem.mediablock.modelLabel)}</div></div>
            <div><div class="kv-lbl">${esc(T("lbl_mediablock"))}</div><div class="kv-val selectable">${esc(pem.mediablock.serialDisplay)}</div></div>
          </div>
          <div class="hr-line" style="margin: 8px 0 6px 0;"></div>
          <div class="mono-line selectable"><strong>${esc(T("lbl_dev_dnq"))}</strong>&nbsp;&nbsp;${esc(pem.mediablock.deviceDnQualifier)}</div>
          <div class="mono-line selectable"><strong>${esc(T("lbl_iss_dnq"))}</strong>&nbsp;&nbsp;${esc(pem.mediablock.issuerDnQualifier)}</div>
        </div>`;
    });

    rightEl.innerHTML = html;

    rightEl.querySelectorAll("[data-save-loaded-pem]").forEach(btn => {
      btn.addEventListener("click", () => {
        const cid = state.vaultData && state.vaultData.activeCinemaId !== "ALL" ? state.vaultData.activeCinemaId : null;
        send("vault_save_loaded_pem", { path: btn.dataset.saveLoadedPem, cinemaId: cid });
      });
    });

    rightEl.querySelectorAll("[data-copy-missing-raw]").forEach(btn => {
      btn.addEventListener("click", e => {
        e.stopPropagation();
        send("copy_text", { text: btn.dataset.copyMissingRaw });
      });
    });

    rightEl.querySelectorAll("[data-select-cpl]").forEach(card => {
      card.addEventListener("click", e => {
        if (window.getSelection && String(window.getSelection()).length > 0) return;
        const cid = card.dataset.selectCpl || "";
        state.selectedCplFilterId = state.selectedCplFilterId === cid ? "" : cid;
        renderSimple(state.simpleData);
      });
    });

    rightEl.querySelectorAll("[data-reset-cpl-filter]").forEach(btn => {
      btn.addEventListener("click", e => {
        e.stopPropagation();
        state.selectedCplFilterId = "";
        renderSimple(state.simpleData);
      });
    });

    rightEl.querySelectorAll("[data-select-branch]").forEach(el => {
      el.addEventListener("click", () => {
        const target = el.dataset.selectBranch;
        if (target === "__UNMATCHED__") {
          state.kdmUnmatchedFilterOnly = !state.kdmUnmatchedFilterOnly;
          renderSimple(state.simpleData);
          return;
        }
        state.kdmUnmatchedFilterOnly = false;
        const curActive = (state.simpleData && state.simpleData.activeCinemaId) || "ALL";
        const nextId = (target === "ALL" || target === curActive) ? "ALL" : target;
        send("vault_set_active_cinema", { cinemaId: nextId });
      });
    });
  }

  // ---------------- TAB 2B: SİNEMALARIM & SALONLAR (.PEM) ----------------
  function currentSpecificVaultCinemaId() {
    const cid = state.vaultData && state.vaultData.activeCinemaId;
    return cid && cid !== "ALL" ? cid : null;
  }

  const btnVaultMerkut = document.getElementById("btnVaultPickMerkut");
  if (btnVaultMerkut) btnVaultMerkut.addEventListener("click", () => send("vault_pick_merkut"));

  document.getElementById("btnVaultPickFiles").addEventListener("click", () => {
    send("vault_pick_files", { cinemaId: currentSpecificVaultCinemaId() });
  });
  document.getElementById("btnVaultPickFolder").addEventListener("click", () => {
    send("vault_pick_folder", { cinemaId: currentSpecificVaultCinemaId() });
  });
  const btnVaultExport = document.getElementById("btnVaultExportChain");
  if (btnVaultExport) {
    btnVaultExport.addEventListener("click", () => send("vault_export_chain", { cinemaId: "ALL" }));
  }
  document.getElementById("btnVaultClearAll").addEventListener("click", () => send("vault_clear_all"));

  // New Cinema Modal wiring
  function openNewCinemaModal() {
    const modal = document.getElementById("cinemaModal");
    const inpName = document.getElementById("inpNewCinemaName");
    const inpCity = document.getElementById("inpNewCinemaCity");
    const inpMail = document.getElementById("inpNewCinemaEmail");
    inpName.placeholder = T("v_ph_cinema_name");
    inpCity.placeholder = T("v_ph_city");
    inpMail.placeholder = T("v_ph_kdm_email");
    inpName.value = "";
    inpCity.value = "";
    inpMail.value = "";
    modal.classList.remove("hidden");
    setTimeout(() => inpName.focus(), 40);
  }
  function closeNewCinemaModal() {
    document.getElementById("cinemaModal").classList.add("hidden");
  }
  function submitNewCinemaModal() {
    const cName = document.getElementById("inpNewCinemaName").value.trim();
    const city = document.getElementById("inpNewCinemaCity").value.trim();
    const mail = document.getElementById("inpNewCinemaEmail").value.trim();
    closeNewCinemaModal();
    send("vault_create_cinema", { cinemaName: cName, city, kdmEmail: mail });
  }
  document.getElementById("btnCloseCinemaModal").addEventListener("click", closeNewCinemaModal);
  document.getElementById("btnCloseCinemaModal2").addEventListener("click", closeNewCinemaModal);
  document.getElementById("btnCreateCinemaConfirm").addEventListener("click", submitNewCinemaModal);
  document.getElementById("inpNewCinemaName").addEventListener("keydown", e => {
    if (e.key === "Enter") submitNewCinemaModal();
  });

  function renderVault(vData) {
    state.vaultData = vData || { activeCinemaId: "ALL", totalCinemaCount: 0, totalScreenCount: 0, cinemas: [], screens: [], summaryText: "" };
    state.confirmDeleteCinemaId = "";
    const cinemas = state.vaultData.cinemas || [];
    const screens = state.vaultData.screens || [];
    const activeCid = state.vaultData.activeCinemaId || "ALL";
    const totalScreenCount = typeof state.vaultData.totalScreenCount === "number" ? state.vaultData.totalScreenCount : screens.length;

    const navBadge = document.getElementById("navHallsCount");
    if (navBadge) navBadge.textContent = String(totalScreenCount);

    refreshSimpleScopeBar();

    document.getElementById("vaultFooterStatus").textContent = state.vaultData.summaryText || "";
    document.getElementById("btnVaultClearAll").classList.toggle("hidden", cinemas.length === 0 && totalScreenCount === 0);
    if (btnVaultExport) btnVaultExport.classList.toggle("hidden", totalScreenCount === 0);

    // 1) Render Cinema Tabs Strip
    const tabsEl = document.getElementById("vaultCinemaTabs");
    if (tabsEl) {
      let tabsHtml = "";
      if (cinemas.length >= 2) {
        tabsHtml += `<button class="cinema-tab-btn${activeCid === "ALL" ? " active" : ""}" data-cinema-tab="ALL">
          <span>${esc(T("v_tab_all"))}</span>
          <span class="cinema-tab-cnt">${totalScreenCount}</span>
        </button>`;
      }
      cinemas.forEach(c => {
        const isAct = c.id === activeCid || (cinemas.length === 1 && activeCid === "ALL");
        const mkBadge = c.sourceTag === "MERKUT" ? `<span class="cinema-tab-merkut">MERKÜT</span>` : "";
        tabsHtml += `<button class="cinema-tab-btn${isAct ? " active" : ""}" data-cinema-tab="${esc(c.id)}">
          <span>${esc(c.cinemaName)}</span>
          ${mkBadge}
          <span class="cinema-tab-cnt">${c.screenCount}</span>
        </button>`;
      });
      tabsHtml += `<button class="cinema-tab-btn cinema-tab-add" id="btnVaultAddCinemaTab">${esc(T("v_btn_new_cinema"))}</button>`;
      tabsEl.innerHTML = tabsHtml;

      tabsEl.querySelectorAll("[data-cinema-tab]").forEach(btn => {
        btn.addEventListener("click", () => send("vault_set_active_cinema", { cinemaId: btn.dataset.cinemaTab }));
      });
      const btnAddTab = document.getElementById("btnVaultAddCinemaTab");
      if (btnAddTab) btnAddTab.addEventListener("click", openNewCinemaModal);
    }

    // 2) Render Active Cinema Metadata Bar (when a single cinema is selected)
    const metaBar = document.getElementById("vaultCinemaMetaBar");
    const activeCinObj = cinemas.find(c => c.id === activeCid) || (cinemas.length === 1 ? cinemas[0] : null);
    if (metaBar) {
      if (activeCinObj && activeCid !== "ALL") {
        metaBar.classList.remove("hidden");
        metaBar.innerHTML = `
          <div class="vault-cmeta-fields">
            <input type="text" class="vault-cmeta-inp inp-cname" id="inpActiveCinName" value="${esc(activeCinObj.cinemaName)}" title="${esc(T("v_lbl_cinema_name"))}" />
            <input type="text" class="vault-cmeta-inp inp-ccity" id="inpActiveCinCity" value="${esc(activeCinObj.city || "")}" placeholder="${esc(T("v_cmeta_city_ph"))}" />
            <input type="text" class="vault-cmeta-inp inp-cmail" id="inpActiveCinMail" value="${esc(activeCinObj.kdmEmail || "")}" placeholder="${esc(T("v_cmeta_mail_ph"))}" />
          </div>
          <div class="vault-cmeta-actions">
            ${screens.length > 0 ? `<button class="btn-mini" id="btnCopyEntireCinema">${esc(T("v_btn_copy_cinema"))}</button>` : ""}
            <button class="btn-mini btn-mini-danger" id="btnDeleteActiveCinema">${esc(T("v_btn_del_cinema"))}</button>
          </div>`;

        const pushCinemaMeta = () => {
          const nm = document.getElementById("inpActiveCinName").value.trim();
          const ct = document.getElementById("inpActiveCinCity").value.trim();
          const ml = document.getElementById("inpActiveCinMail").value.trim();
          if (nm) send("vault_update_cinema", { cinemaId: activeCinObj.id, cinemaName: nm, city: ct, kdmEmail: ml });
        };
        ["inpActiveCinName", "inpActiveCinCity", "inpActiveCinMail"].forEach(id => {
          const el = document.getElementById(id);
          if (!el) return;
          el.addEventListener("change", pushCinemaMeta);
          el.addEventListener("keydown", e => { if (e.key === "Enter") el.blur(); });
        });

        const btnCopyCin = document.getElementById("btnCopyEntireCinema");
        if (btnCopyCin) {
          btnCopyCin.addEventListener("click", () => {
            const headParts = [activeCinObj.cinemaName];
            if (activeCinObj.city) headParts.push(activeCinObj.city);
            if (activeCinObj.kdmEmail) headParts.push("KDM: " + activeCinObj.kdmEmail);
            const lines = [headParts.join(" · ")];
            screens.forEach(s => {
              const cSn = stripHexFromSerial(s.mediablock.serialDisplay);
              const extras = [];
              if (s.soundFormat) extras.push(s.soundFormat);
              if (s.screenFormat) extras.push(s.screenFormat);
              if (s.seatCount) extras.push(s.seatCount + " " + T("v_seats_word"));
              const extSuffix = extras.length ? " (" + extras.join(" · ") + ")" : "";
              lines.push(`- ${s.screenName}${extSuffix} | ${s.mediablock.manufacturer} ${s.mediablock.modelLabel} | MediaBlock: ${cSn}`);
            });
            send("copy_text", { text: lines.join("\n") });
          });
        }

        const btnDelCin = document.getElementById("btnDeleteActiveCinema");
        if (btnDelCin) {
          btnDelCin.addEventListener("click", () => {
            if (state.confirmDeleteCinemaId !== activeCinObj.id) {
              state.confirmDeleteCinemaId = activeCinObj.id;
              btnDelCin.textContent = T("v_btn_del_confirm");
              return;
            }
            send("vault_delete_cinema", { cinemaId: activeCinObj.id });
          });
        }
      } else {
        metaBar.classList.add("hidden");
        metaBar.innerHTML = "";
      }
    }

    const emptyEl = document.getElementById("vaultEmptyState");
    const gridEl = document.getElementById("vaultCardsGrid");

    if (screens.length === 0) {
      emptyEl.classList.remove("hidden");
      const subEl = emptyEl.querySelector(".empty-results-sub");
      if (subEl) {
        subEl.innerHTML = cinemas.length > 0 ? esc(T("v_empty_cinema_sub")) : T("v_empty_sub");
      }
      gridEl.classList.add("hidden");
      gridEl.innerHTML = "";
      return;
    }

    emptyEl.classList.add("hidden");
    gridEl.classList.remove("hidden");

    const showCinemaBadgeOnCard = activeCid === "ALL" && cinemas.length >= 2;

    gridEl.innerHTML = screens.map(s => {
      const vCls = s.validityState === "valid" ? "pill-green" : "pill-red";
      const cleanSn = stripHexFromSerial(s.mediablock.serialDisplay);
      const fileTip = s.originalFileName + (s.addedAtText ? " · " + s.addedAtText : "");
      const cinBadge = showCinemaBadgeOnCard && s.cinemaName
        ? `<span class="vault-cinema-pill" title="${esc(s.cinemaName)}">${esc(s.cinemaName)}</span>`
        : "";

      const techChips = [];
      if (s.screenFormat) techChips.push(s.screenFormat);
      if (s.soundFormat) techChips.push(s.soundFormat);
      if (s.seatCount) techChips.push(`${s.seatCount} ${T("v_seats_word")}`);
      if (s.projectorSummary) techChips.push(s.projectorSummary);
      const techRowHtml = techChips.length > 0
        ? `<div class="vault-tech-tags">${techChips.map(tc => `<span class="vault-tech-tag selectable">${esc(tc)}</span>`).join("")}</div>`
        : "";

      const copyScreenTitle = (cinemas.length >= 2 || (activeCinObj && !activeCinObj.isDefaultCinema)) && s.cinemaName
        ? `${s.cinemaName} — ${s.screenName}`
        : s.screenName;

      return `
        <div class="vault-card">
          <div class="vault-card-head">
            <div class="vault-name-wrap">
              ${cinBadge}
              <input type="text" class="vault-name-inp" data-vault-rename="${esc(s.id)}" value="${esc(s.screenName)}" title="${esc(T("v_name_tip"))}" />
            </div>
            <span class="pill ${vCls}">${esc(s.validityBadgeText)}</span>
          </div>

          ${techRowHtml}

          <div class="vault-meta-grid">
            <div><div class="kv-lbl">${esc(T("lbl_brand"))}</div><div class="kv-val selectable">${esc(s.mediablock.manufacturer)}</div></div>
            <div><div class="kv-lbl">${esc(T("lbl_model"))}</div><div class="kv-val selectable">${esc(s.mediablock.modelLabel)}</div></div>
            <div><div class="kv-lbl">${esc(T("lbl_mediablock"))}</div><div class="kv-val vault-sn-val selectable">${esc(cleanSn)}</div></div>
          </div>

          <div class="vault-copy-row">
            <button class="btn-mini btn-copy-hall" data-copy-hall="${esc(s.id)}" data-cinema="${esc(s.cinemaName || "")}" data-use-cin="${(cinemas.length >= 2 || (activeCinObj && !activeCinObj.isDefaultCinema)) ? "1" : "0"}" data-screen="${esc(copyScreenTitle)}" data-brand="${esc(s.mediablock.manufacturer)}" data-model="${esc(s.mediablock.modelLabel)}" data-sn="${esc(cleanSn)}">${esc(T("v_btn_copy_info"))}</button>
          </div>

          <div class="vault-card-foot">
            <div class="mono-line vault-dnq-foot selectable" title="${esc(s.mediablock.deviceDnQualifier)}"><strong>${esc(T("lbl_dev_dnq"))}</strong> ${esc(s.mediablock.deviceDnQualifier)}</div>
            <div class="vault-foot-btns">
              <button class="btn-mini" data-vault-move="${esc(s.id)}">${esc(T("v_btn_move_dev"))}</button>
              <button class="btn-mini" data-vault-replace="${esc(s.id)}" title="${esc(fileTip)}">${esc(T("v_btn_replace"))}</button>
              <button class="btn-mini btn-mini-danger" data-vault-remove="${esc(s.id)}">${esc(T("v_btn_delete"))}</button>
            </div>
          </div>
        </div>`;
    }).join("");

    gridEl.querySelectorAll("[data-vault-rename]").forEach(inp => {
      inp.addEventListener("change", () => {
        const val = inp.value.trim();
        if (val) send("vault_rename", { id: inp.dataset.vaultRename, screenName: val });
      });
      inp.addEventListener("keydown", e => {
        if (e.key === "Enter") inp.blur();
      });
    });

    gridEl.querySelectorAll("[data-copy-hall]").forEach(btn => {
      btn.addEventListener("click", () => {
        const card = btn.closest(".vault-card");
        const nameInp = card ? card.querySelector("[data-vault-rename]") : null;
        const rawScr = (nameInp && nameInp.value.trim()) ? nameInp.value.trim() : "";
        const screenLabel = (btn.dataset.useCin === "1" && btn.dataset.cinema && rawScr)
          ? `${btn.dataset.cinema} — ${rawScr}`
          : (rawScr || btn.dataset.screen || "");
        const copyLine = T("v_copy_tpl")
          .replace("{0}", screenLabel)
          .replace("{1}", btn.dataset.brand || "-")
          .replace("{2}", btn.dataset.model || "-")
          .replace("{3}", btn.dataset.sn || "-");
        send("copy_text", { text: copyLine });
      });
    });

    gridEl.querySelectorAll("[data-vault-move]").forEach(btn => {
      btn.addEventListener("click", () => openManualMoveDeviceModal(btn.dataset.vaultMove));
    });

    gridEl.querySelectorAll("[data-vault-replace]").forEach(btn => {
      btn.addEventListener("click", () => send("vault_replace_pem", { id: btn.dataset.vaultReplace }));
    });

    gridEl.querySelectorAll("[data-vault-remove]").forEach(btn => {
      btn.addEventListener("click", () => send("vault_remove", { id: btn.dataset.vaultRemove }));
    });
  }

  // ---------------- DEVICE MOVE & CROSS-CINEMA CONFLICT MODAL ----------------
  function guessNextScreenNameForCinema(cinemaId) {
    const allScr = (state.vaultData && state.vaultData.allScreens) || (state.vaultData && state.vaultData.screens) || [];
    const word = state.lang === "tr" ? "Salon" : (state.lang === "de" ? "Saal" : (state.lang === "es" ? "Sala" : "Screen"));
    if (!cinemaId || cinemaId === "__NEW__") return `${word} 1`;
    const cScreens = allScr.filter(s => s.cinemaId === cinemaId);
    const used = new Set();
    cScreens.forEach(s => {
      const m = String(s.screenName || "").match(/(\d{1,3})/);
      if (m) used.add(parseInt(m[1], 10));
    });
    for (let i = 1; i <= 99; i++) {
      if (!used.has(i)) return `${word} ${i}`;
    }
    return `${word} ${cScreens.length + 1}`;
  }

  function openManualMoveDeviceModal(sourceScreenId) {
    const allScr = (state.vaultData && state.vaultData.allScreens) || (state.vaultData && state.vaultData.screens) || [];
    const src = allScr.find(s => s.id === sourceScreenId);
    if (!src) return;
    const cinemas = (state.vaultData && state.vaultData.cinemas) || [];
    const otherCin = cinemas.find(c => c.id !== src.cinemaId);
    const defaultTargetCid = otherCin ? otherCin.id : (cinemas.length === 1 ? "__NEW__" : src.cinemaId);

    state.moveQueue = [{
      isConflict: false,
      sourceScreenId: src.id,
      existingCinemaId: src.cinemaId,
      existingCinemaName: src.cinemaName || "",
      existingScreenName: src.screenName || "",
      targetCinemaId: defaultTargetCid,
      targetScreenId: "NEW",
      suggestedNewScreenName: guessNextScreenNameForCinema(defaultTargetCid),
      incomingRawCertBase64: "",
      incomingFileName: "",
      deviceBrandModel: `${src.mediablock.manufacturer} ${src.mediablock.modelLabel}`.trim(),
      deviceSerial: stripHexFromSerial(src.mediablock.serialDisplay)
    }];
    presentNextMoveModalItem();
  }

  function enqueueVaultConflicts(conflicts) {
    if (!conflicts || !conflicts.length) return;
    state.moveQueue = conflicts.map(c => ({
      isConflict: true,
      sourceScreenId: c.existingScreenId,
      existingCinemaId: c.existingCinemaId,
      existingCinemaName: c.existingCinemaName || "",
      existingScreenName: c.existingScreenName || "",
      targetCinemaId: c.targetCinemaId || "",
      targetScreenId: c.targetScreenId || "NEW",
      suggestedNewScreenName: c.suggestedNewScreenName || guessNextScreenNameForCinema(c.targetCinemaId),
      incomingRawCertBase64: c.incomingRawCertBase64 || "",
      incomingFileName: c.incomingFileName || "",
      deviceBrandModel: c.incomingMediablock ? `${c.incomingMediablock.manufacturer} ${c.incomingMediablock.modelLabel}`.trim() : "",
      deviceSerial: c.incomingMediablock ? stripHexFromSerial(c.incomingMediablock.serialDisplay) : "-"
    }));
    presentNextMoveModalItem();
  }

  function presentNextMoveModalItem() {
    const modal = document.getElementById("moveDeviceModal");
    if (!state.moveQueue || state.moveQueue.length === 0) {
      state.activeMoveCtx = null;
      if (modal) modal.classList.add("hidden");
      return;
    }

    const ctx = state.moveQueue[0];
    state.activeMoveCtx = ctx;

    const badgeEl = document.getElementById("moveModalBadge");
    const titleEl = document.getElementById("moveModalTitle");
    const bannerEl = document.getElementById("moveSourceBanner");
    const counterEl = document.getElementById("moveQueueCounter");

    if (ctx.isConflict) {
      badgeEl.className = "pill pill-amber";
      badgeEl.textContent = T("mv_badge_conflict");
      titleEl.textContent = T("mv_title_conflict");
      bannerEl.className = "move-source-banner is-conflict selectable";
      bannerEl.textContent = T("mv_banner_conflict", ctx.deviceBrandModel, ctx.deviceSerial, ctx.existingCinemaName, ctx.existingScreenName);
    } else {
      badgeEl.className = "pill pill-blue";
      badgeEl.textContent = T("mv_badge_move");
      titleEl.textContent = T("mv_title_move");
      bannerEl.className = "move-source-banner selectable";
      bannerEl.textContent = T("mv_banner_move", ctx.deviceBrandModel, ctx.deviceSerial, ctx.existingCinemaName, ctx.existingScreenName);
    }

    counterEl.textContent = state.moveQueue.length > 1 ? `1 / ${state.moveQueue.length}` : "";

    const cinemas = (state.vaultData && state.vaultData.cinemas) || [];
    const selCin = document.getElementById("selMoveTargetCinema");
    let cinOpts = cinemas.map(c => {
      const sel = c.id === ctx.targetCinemaId ? " selected" : "";
      return `<option value="${esc(c.id)}"${sel}>${esc(c.cinemaName)} (${c.screenCount})</option>`;
    }).join("");
    cinOpts += `<option value="__NEW__"${ctx.targetCinemaId === "__NEW__" ? " selected" : ""}>${esc(T("mv_opt_new_cinema"))}</option>`;
    selCin.innerHTML = cinOpts;

    const inpNewCin = document.getElementById("inpMoveNewCinemaName");
    inpNewCin.placeholder = T("v_ph_cinema_name");
    inpNewCin.value = "";

    populateMoveTargetScreens(ctx.targetScreenId, ctx.suggestedNewScreenName);
    modal.classList.remove("hidden");
  }

  function populateMoveTargetScreens(preferredScreenId, preferredNewName) {
    const ctx = state.activeMoveCtx;
    if (!ctx) return;
    const selCinVal = document.getElementById("selMoveTargetCinema").value;
    const wrapNewCin = document.getElementById("wrapMoveNewCinemaName");
    wrapNewCin.classList.toggle("hidden", selCinVal !== "__NEW__");

    const allScr = (state.vaultData && state.vaultData.allScreens) || (state.vaultData && state.vaultData.screens) || [];
    const targetScreens = selCinVal === "__NEW__"
      ? []
      : allScr.filter(s => s.cinemaId === selCinVal && s.id !== ctx.sourceScreenId);

    const nextNewLabel = preferredNewName || guessNextScreenNameForCinema(selCinVal);
    const selScr = document.getElementById("selMoveTargetScreen");
    let scrOpts = "";
    const hasPreferredExisting = preferredScreenId && preferredScreenId !== "NEW" && targetScreens.some(s => s.id === preferredScreenId);

    targetScreens.forEach(s => {
      const cSn = stripHexFromSerial(s.mediablock.serialDisplay);
      const bm = `${s.mediablock.manufacturer} ${s.mediablock.modelLabel}`.trim();
      const sel = hasPreferredExisting && s.id === preferredScreenId ? " selected" : "";
      scrOpts += `<option value="${esc(s.id)}" data-sn="${esc(cSn)}" data-bm="${esc(bm)}" data-sname="${esc(s.screenName)}"${sel}>${esc(T("mv_opt_overwrite_screen", s.screenName, cSn, bm))}</option>`;
    });
    scrOpts += `<option value="NEW"${!hasPreferredExisting ? " selected" : ""}>${esc(T("mv_opt_new_screen", nextNewLabel))}</option>`;
    selScr.innerHTML = scrOpts;

    const inpNewScr = document.getElementById("inpMoveNewScreenName");
    inpNewScr.value = nextNewLabel;

    refreshMoveImpactWarning();
  }

  function refreshMoveImpactWarning() {
    const ctx = state.activeMoveCtx;
    if (!ctx) return;

    const selCin = document.getElementById("selMoveTargetCinema");
    const selCinVal = selCin.value;
    const cinemas = (state.vaultData && state.vaultData.cinemas) || [];
    const cinObj = cinemas.find(c => c.id === selCinVal);
    const dstCinName = selCinVal === "__NEW__"
      ? (document.getElementById("inpMoveNewCinemaName").value.trim() || T("v_modal_badge"))
      : (cinObj ? cinObj.cinemaName : "");

    const selScr = document.getElementById("selMoveTargetScreen");
    const selScrVal = selScr.value;
    const isNewScr = !selScrVal || selScrVal === "NEW";
    document.getElementById("wrapMoveNewScreenName").classList.toggle("hidden", !isNewScr);

    const impactBox = document.getElementById("moveImpactBox");
    const btnConfirm = document.getElementById("btnConfirmMoveModal");

    if (!isNewScr) {
      const opt = selScr.options[selScr.selectedIndex];
      const dstScrName = (opt && opt.dataset.sname) || "";
      const existingSn = (opt && opt.dataset.sn) || "-";
      const existingBm = (opt && opt.dataset.bm) || "";
      const snWithModel = existingBm ? `${existingSn} (${existingBm})` : existingSn;
      impactBox.className = "move-impact-box impact-overwrite selectable";
      impactBox.textContent = T("mv_impact_overwrite", ctx.existingCinemaName, ctx.existingScreenName, dstCinName, dstScrName, snWithModel);
      btnConfirm.textContent = T("mv_btn_confirm_overwrite");
    } else {
      const newScrName = document.getElementById("inpMoveNewScreenName").value.trim() || guessNextScreenNameForCinema(selCinVal);
      impactBox.className = "move-impact-box selectable";
      impactBox.textContent = T("mv_impact_new", ctx.existingCinemaName, ctx.existingScreenName, dstCinName, newScrName, ctx.deviceSerial);
      btnConfirm.textContent = T("mv_btn_confirm");
    }
  }

  function dismissCurrentMoveItem() {
    if (state.moveQueue && state.moveQueue.length > 0) {
      state.moveQueue.shift();
    }
    presentNextMoveModalItem();
  }

  function confirmCurrentMoveItem() {
    const ctx = state.activeMoveCtx;
    if (!ctx) return;

    const dstCinemaId = document.getElementById("selMoveTargetCinema").value;
    const newCinemaName = document.getElementById("inpMoveNewCinemaName").value.trim();
    const dstScreenId = document.getElementById("selMoveTargetScreen").value || "NEW";
    const newScreenName = document.getElementById("inpMoveNewScreenName").value.trim();

    state.moveQueue.shift();
    state.activeMoveCtx = null;
    document.getElementById("moveDeviceModal").classList.add("hidden");

    send("vault_move_device", {
      sourceScreenId: ctx.sourceScreenId,
      targetCinemaId: dstCinemaId,
      newCinemaName,
      targetScreenId: dstScreenId,
      newScreenName,
      incomingRawCertBase64: ctx.incomingRawCertBase64 || "",
      incomingFileName: ctx.incomingFileName || ""
    });

    if (state.moveQueue.length > 0) {
      setTimeout(presentNextMoveModalItem, 160);
    }
  }

  document.getElementById("selMoveTargetCinema").addEventListener("change", () => populateMoveTargetScreens("NEW", ""));
  document.getElementById("selMoveTargetScreen").addEventListener("change", refreshMoveImpactWarning);
  document.getElementById("inpMoveNewScreenName").addEventListener("input", refreshMoveImpactWarning);
  document.getElementById("inpMoveNewCinemaName").addEventListener("input", refreshMoveImpactWarning);
  document.getElementById("btnCloseMoveModal").addEventListener("click", dismissCurrentMoveItem);
  document.getElementById("btnCancelMoveModal").addEventListener("click", dismissCurrentMoveItem);
  document.getElementById("btnConfirmMoveModal").addEventListener("click", confirmCurrentMoveItem);

  // ---------------- TAB 2: AYRINTILI İNCELEME & HIZ TESTİ ----------------
  function resetDeepVisualsOnly() {
    document.getElementById("deepProgFill").style.width = "0%";
    document.getElementById("deepProgLabel").textContent = T("d_prog_ready");
    document.getElementById("kpiStandard").textContent = "—";
    document.getElementById("kpiSize").textContent = "—";
    document.getElementById("kpiChecks").textContent = "0 / 0";
    const issEl = document.getElementById("kpiIssues");
    issEl.textContent = "0 / 0";
    issEl.style.color = "";
    const verdEl = document.getElementById("kpiVerdict");
    verdEl.textContent = T("kpi_waiting");
    verdEl.style.color = "";
    document.getElementById("kpiVerdictSub").textContent = T("kpi_not_scanned");

    const tabs = document.querySelectorAll("#deepFilterBar .filter-tab");
    tabs[0].textContent = `${T("flt_all")}  0`;
    tabs[1].textContent = `${T("flt_err")}  0`;
    tabs[2].textContent = `${T("flt_warn")}  0`;
    tabs[3].textContent = `${T("flt_pass")}  0`;
    tabs[4].textContent = `${T("flt_assets")}  0`;

    document.getElementById("deepFindingsList").innerHTML = `<div class="empty-hint">${esc(T("d_empty_findings"))}</div>`;
    document.getElementById("deepInspectorPane").innerHTML = `
      <div class="inspector-title">${esc(T("ins_title"))}</div>
      <div class="empty-hint" style="padding: 18px 0;">${esc(T("ins_empty"))}</div>
      <div class="hr-line"></div>
      <div class="inspector-title" style="font-size:13px; margin-top:12px;">${esc(T("ins_cpl_title"))}</div>
      <div class="empty-hint" style="padding: 12px 0;">${esc(T("ins_no_pkg"))}</div>`;
    document.getElementById("deepFooterStatus").textContent = T("d_footer_idle");
  }

  function refreshDeepInputRows() {
    const ovBox = document.getElementById("deepOvSlotBox");
    const ovPill = document.getElementById("deepOvSlotPill");
    const ovAuto = document.getElementById("deepOvAutoBadge");
    const ovTxt = document.getElementById("deepOvSlotText");
    const ovClear = document.getElementById("btnDeepClearOvSlot");

    const vfBox = document.getElementById("deepVfSlotBox");
    const vfPill = document.getElementById("deepVfSlotPill");
    const vfTxt = document.getElementById("deepVfSlotText");
    const vfClear = document.getElementById("btnDeepClearVfSlot");

    const vf2Box = document.getElementById("deepVf2SlotBox");
    const vf2Pill = document.getElementById("deepVf2SlotPill");
    const vf2Txt = document.getElementById("deepVf2SlotText");
    const vf2Clear = document.getElementById("btnDeepClearVf2Slot");

    const hasAnyVf = !!(state.deepVfPath || state.deepVf2Path);

    if (state.deepOvPath) {
      ovTxt.textContent = state.deepOvPath;
      ovTxt.classList.remove("path-text-muted");
      ovBox.classList.remove("needs-ov");
      ovBox.classList.add("has-ov");
      ovPill.className = "pill pill-green";
      ovAuto.classList.toggle("hidden", !state.deepOvAutoDetected);
      ovClear.classList.remove("hidden");
    } else {
      ovTxt.textContent = hasAnyVf ? T("d_ov_slot_needed") : T("d_ov_slot_placeholder");
      ovTxt.classList.add("path-text-muted");
      ovBox.classList.remove("has-ov");
      ovBox.classList.toggle("needs-ov", hasAnyVf);
      ovPill.className = "pill pill-blue";
      ovAuto.classList.add("hidden");
      ovClear.classList.add("hidden");
    }

    if (state.deepVfPath) {
      vfTxt.textContent = state.deepVfPath;
      vfTxt.classList.remove("path-text-muted");
      vfBox.classList.add("has-ov");
      vfPill.className = "pill pill-green";
      vfClear.classList.remove("hidden");
    } else {
      vfTxt.textContent = T("d_vf_slot_placeholder");
      vfTxt.classList.add("path-text-muted");
      vfBox.classList.remove("has-ov");
      vfPill.className = "pill pill-amber";
      vfClear.classList.add("hidden");
    }

    if (state.deepVf2Path) {
      vf2Txt.textContent = state.deepVf2Path;
      vf2Txt.classList.remove("path-text-muted");
      vf2Box.classList.add("has-ov");
      vf2Pill.className = "pill pill-green";
      vf2Clear.classList.remove("hidden");
    } else {
      vf2Txt.textContent = T("d_vf2_slot_placeholder");
      vf2Txt.classList.add("path-text-muted");
      vf2Box.classList.remove("has-ov");
      vf2Pill.className = "pill pill-amber";
      vf2Clear.classList.add("hidden");
    }
  }

  function clearDeepComplete() {
    setDeepRunning(false);
    state.deepData = null;
    state.deepOvPath = "";
    state.deepVfPath = "";
    state.deepVf2Path = "";
    state.deepOvAutoDetected = false;
    state.deepKdmPath = "";
    state.selectedIssueIdx = 0;
    refreshDeepInputRows();
    document.getElementById("btnDeepPickKdm").textContent = T("opt_choose");
    document.getElementById("btnDeepClearKdm").classList.add("hidden");
    resetDeepVisualsOnly();
  }

  document.getElementById("btnDeepPickOvSlot").addEventListener("click", () => send("deep_pick_ov_slot"));
  document.getElementById("btnDeepPickVfSlot").addEventListener("click", () => send("deep_pick_vf_slot"));
  document.getElementById("btnDeepPickVf2Slot").addEventListener("click", () => send("deep_pick_vf2_slot"));
  document.getElementById("btnDeepPickKdm").addEventListener("click", () => send("deep_pick_kdm"));

  document.getElementById("btnDeepClearOvSlot").addEventListener("click", () => {
    state.deepOvPath = "";
    state.deepOvAutoDetected = false;
    refreshDeepInputRows();
  });
  document.getElementById("btnDeepClearVfSlot").addEventListener("click", () => {
    state.deepVfPath = "";
    if (!state.deepVf2Path && state.deepOvAutoDetected) {
      state.deepOvPath = "";
      state.deepOvAutoDetected = false;
    }
    refreshDeepInputRows();
  });
  document.getElementById("btnDeepClearVf2Slot").addEventListener("click", () => {
    state.deepVf2Path = "";
    if (!state.deepVfPath && state.deepOvAutoDetected) {
      state.deepOvPath = "";
      state.deepOvAutoDetected = false;
    }
    refreshDeepInputRows();
  });
  document.getElementById("btnDeepClearKdm").addEventListener("click", () => {
    state.deepKdmPath = "";
    document.getElementById("btnDeepPickKdm").textContent = T("opt_choose");
    document.getElementById("btnDeepClearKdm").classList.add("hidden");
  });

  document.getElementById("btnDeepStart").addEventListener("click", () => {
    if (state.deepRunning) {
      send("deep_cancel");
      return;
    }
    if (!state.deepOvPath && !state.deepVfPath && !state.deepVf2Path) {
      showToast(T("toast_pick_dcp"));
      return;
    }
    setDeepRunning(true);
    send("deep_start", {
      ovPath: state.deepOvPath,
      vfPath: state.deepVfPath,
      vf2Path: state.deepVf2Path,
      kdmPath: state.deepKdmPath,
      verifySha1: document.getElementById("chkVerifySha1").checked
    });
  });

  document.getElementById("btnDeepClear").addEventListener("click", () => send("deep_clear"));

  function setDeepRunning(running) {
    state.deepRunning = running;
    const btn = document.getElementById("btnDeepStart");
    btn.textContent = running ? T("btn_stop_val") : T("btn_start_val");
    btn.classList.toggle("btn-danger", running);
  }

  function runSpeedTest() {
    if (!state.deepOvPath && !state.deepVfPath && !state.deepVf2Path) {
      showToast(T("toast_pick_dcp"));
      return;
    }
    document.getElementById("speedModal").classList.remove("hidden");
    document.getElementById("speedModalBody").innerHTML = `<div class="empty-hint">${esc(T("sp_measuring"))}</div>`;
    send("deep_speed_test", { ovPath: state.deepOvPath, vfPath: state.deepVfPath, vf2Path: state.deepVf2Path });
  }

  document.getElementById("btnDeepSpeedTest").addEventListener("click", runSpeedTest);
  document.getElementById("btnRetestSpeed").addEventListener("click", runSpeedTest);
  document.getElementById("btnCloseSpeedModal").addEventListener("click", () => document.getElementById("speedModal").classList.add("hidden"));
  document.getElementById("btnCloseSpeedModal2").addEventListener("click", () => document.getElementById("speedModal").classList.add("hidden"));
  document.getElementById("btnStartFromSpeedModal").addEventListener("click", () => {
    document.getElementById("speedModal").classList.add("hidden");
    if (!state.deepRunning && (state.deepOvPath || state.deepVfPath || state.deepVf2Path)) {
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
          <div class="kv-lbl">${esc(T("sp_pkg_lbl"))}</div>
          <div class="kv-val selectable">${esc(st.folderName)}</div>
        </div>
        <div class="kv-val selectable" style="color:#3768e8;">${esc(st.totalPackageHuman)} · ${st.fileCount} ${esc(T("sp_files_word"))}</div>
      </div>
      <div class="speed-hero-grid">
        <div class="speed-metric-blue">
          <div class="kv-lbl" style="color:#3768e8;">${esc(T("sp_speed_lbl"))}</div>
          <div class="speed-big selectable">${st.readSpeedMBps} MB/s</div>
          <div style="font-size:11px; color:${st.isSlowBottleneck ? "#b73b2a" : "#53698d"}; font-weight:500;">${esc(st.connectionHint)}</div>
        </div>
        <div class="speed-metric-green">
          <div class="kv-lbl" style="color:#166548;">${esc(T("sp_time_lbl"))}</div>
          <div class="speed-big selectable" style="color:#166548;">${esc(st.estimatedFullText)}</div>
          <div style="font-size:11px; color:#287a5c; font-weight:500;">${esc(T("sp_time_sub", st.totalPackageHuman))}</div>
        </div>
      </div>
      <div class="speed-mode-box">
        <div class="speed-mode-row">
          <strong>${esc(T("sp_full_mode"))}</strong>
          <strong style="color:#166548;">${esc(st.estimatedRangeText)}</strong>
        </div>
        <div class="hr-line" style="margin:6px 0;"></div>
        <div class="speed-mode-row">
          <span style="color:#53627a;">${esc(T("sp_fast_mode"))}</span>
          <strong style="color:#3768e8;">${esc(st.fastModeRangeText)}</strong>
        </div>
      </div>
      <div style="margin-top:10px; font-size:10px; color:#68768d;">
        ${esc(T("sp_note", st.sampleFileName))}
      </div>`;
  }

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
      document.getElementById("deepProgLabel").textContent = d.error || "";
      if (d.error) showToast(d.error);
      return;
    }

    state.deepData = d;
    if (state.selectedIssueIdx >= (d.issues ? d.issues.length : 0)) state.selectedIssueIdx = 0;

    document.getElementById("deepProgFill").style.width = "100%";
    document.getElementById("deepProgLabel").textContent = d.hashVerified
      ? T("d_prog_done_sha1", d.assets.length, d.averageSpeedMBps, d.durationSeconds)
      : T("d_prog_done_fast", d.durationSeconds);

    document.getElementById("kpiStandard").textContent = `${d.standard} · ${d.packageType}`;
    document.getElementById("kpiSize").textContent = `${d.totalSizeHuman} · ${d.fileCount}`;
    document.getElementById("kpiChecks").textContent = `${d.totalChecks} / ${d.totalChecks}`;

    const issEl = document.getElementById("kpiIssues");
    issEl.textContent = `${d.errorCount} ${T("flt_err")} · ${d.warningCount} ${T("flt_warn")}`;
    issEl.style.color = d.errorCount > 0 ? "#b73b2a" : (d.warningCount > 0 ? "#b25e09" : "#166548");

    const verdEl = document.getElementById("kpiVerdict");
    const verdSub = document.getElementById("kpiVerdictSub");
    if (d.valid) {
      verdEl.textContent = T("kpi_valid_dcp");
      verdEl.style.color = "#166548";
      verdSub.textContent = d.warningCount > 0 ? T("kpi_ready_warn") : T("kpi_ready_clean");
    } else {
      verdEl.textContent = T("kpi_invalid_dcp");
      verdEl.style.color = "#b73b2a";
      verdSub.textContent = T("kpi_crit_err");
    }

    const tabs = document.querySelectorAll("#deepFilterBar .filter-tab");
    tabs[0].textContent = `${T("flt_all")}  ${d.totalChecks}`;
    tabs[1].textContent = `${T("flt_err")}  ${d.errorCount}`;
    tabs[2].textContent = `${T("flt_warn")}  ${d.warningCount}`;
    tabs[3].textContent = `${T("flt_pass")}  ${d.passedCount}`;
    tabs[4].textContent = `${T("flt_assets")}  ${d.assets.length}`;

    document.getElementById("deepFooterStatus").textContent =
      T("d_footer_done", d.totalSizeHuman, d.totalChecks, d.passedCount, d.warningCount, d.errorCount);

    renderDeepList();
    renderDeepInspector(d.issues && d.issues.length ? d.issues[state.selectedIssueIdx] : null);
  }

  function renderDeepList() {
    const d = state.deepData;
    const listEl = document.getElementById("deepFindingsList");
    if (!d) return;

    if (state.deepFilter === "assets") {
      const hasVfPkg = d.packageType && d.packageType.indexOf("VF") !== -1;
      listEl.innerHTML = d.assets.map(a => {
        const srcBadge = (hasVfPkg && a.sourcePackage)
          ? `<span class="pill ${a.sourcePackage === "OV" ? "pill-blue" : "pill-amber"}" style="margin-right:5px;">${esc(a.sourcePackage)}</span>`
          : "";
        return `
        <div class="finding-card ${a.ok ? "sev-PASSED" : "sev-ERROR"}">
          <div class="finding-top">
            <div>${srcBadge}<span class="pill ${a.ok ? "pill-green" : "pill-red"}">${esc(a.kind)}</span><span class="finding-title selectable">${esc(a.fileName)}</span></div>
            <span class="finding-code selectable">${esc(a.sizeHuman)}</span>
          </div>
          <div class="finding-msg selectable">${esc(a.details)} · <strong>${esc(a.hashStatus)}</strong></div>
          <div class="finding-asset selectable">UUID: ${esc(a.id)}</div>
        </div>`;
      }).join("");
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
      listEl.innerHTML = `<div class="empty-hint">${esc(T("d_empty_filter"))}</div>`;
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
              <div><span class="pill ${isErr ? "pill-red" : "pill-amber"}">${esc(isErr ? T("sev_err") : T("sev_warn"))}</span><span class="finding-title selectable">${esc(it.title)}</span></div>
              <span class="finding-code selectable">${esc(it.code)}</span>
            </div>
            <div class="finding-msg selectable">${esc(it.message)}</div>
            <div class="finding-asset selectable">${esc(T("lbl_asset"))}: ${esc(it.asset)}</div>
          </div>`;
      } else {
        const p = entry.data;
        return `
          <div class="finding-card sev-PASSED">
            <div class="finding-top">
              <div><span class="pill pill-green">${esc(T("sev_pass"))}</span><span class="finding-title selectable">${esc(p.title)}</span></div>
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

    let topHtml = `<div class="inspector-title">${esc(T("ins_title"))}</div>`;
    if (issue) {
      const isErr = issue.severity === "ERROR";
      topHtml += `
        <div class="inspector-eyebrow" style="color:${isErr ? "#b73b2a" : "#b25e09"};">
          ${esc(isErr ? T("sev_err") : T("sev_warn"))} ${esc(issue.id)}  ·  ${esc(issue.code)}
        </div>
        <div class="cmp-box amber">
          <div class="cmp-lbl">${esc(T("ins_cur_lbl"))}</div>
          <div class="cmp-val selectable">${esc(issue.currentValue || "-")}</div>
        </div>
        <div class="cmp-box blue">
          <div class="cmp-lbl">${esc(T("ins_exp_lbl"))}</div>
          <div class="cmp-val selectable">${esc(issue.expectedValue || "-")}</div>
        </div>
        <div style="margin-top:8px; font-size:10.5px; font-weight:600; color:${issue.blocksPlayback ? "#b73b2a" : "#287a5c"};">
          ${issue.blocksPlayback ? "✗ " : "✓ "}${esc(issue.playabilityNote)}
        </div>`;
    } else {
      topHtml += `<div style="margin-top:10px; font-size:11.5px; color:#166548; font-weight:600;">${esc(T("ins_no_issues"))}</div>`;
    }

    const cpl = d.cpls && d.cpls.length ? d.cpls[0] : null;
    const kdmPill = cpl
      ? (cpl.encrypted
          ? (d.kdmInfo ? `<span class="pill pill-green">${esc(T("ins_kdm_sel"))}</span>` : `<span class="pill pill-amber">${esc(T("enc_req"))}</span>`)
          : `<span class="pill pill-green">${esc(T("enc_clear"))}</span>`)
      : "";

    let cplHtml = `
      <div class="hr-line" style="margin:14px 0 12px 0;"></div>
      <div class="detail-head">
        <span class="inspector-title" style="font-size:13px;">${esc(T("ins_cpl_title"))}</span>
        ${kdmPill}
      </div>`;

    if (cpl) {
      const hasVfPkg = d.packageType && d.packageType.indexOf("VF") !== -1;
      const ovRowHtml = hasVfPkg
        ? `<div class="tech-row"><span class="tech-k">${esc(T("ins_linked_ov"))}</span><span class="tech-v selectable" style="color:${d.ovFolderName ? "#166548" : "#b25e09"}; font-weight:600;">${d.ovFolderName ? ("✓ " + esc(d.ovFolderName)) : ("⚠ " + esc(T("ins_ov_none", d.externalOvAssetCount || 0)))}</span></div>`
        : "";
      const multiCplHtml = (d.cpls && d.cpls.length > 1)
        ? d.cpls.map(c => `<div class="tech-row"><span class="tech-k">${esc(c.packageType || "CPL")}:</span><span class="tech-v selectable" style="font-size:10.5px;">${esc(c.contentTitle)}</span></div>`).join("")
        : `<div class="tech-row"><span class="tech-k">CPL UUID:</span><span class="tech-v selectable">${esc(cpl.cplId)}</span></div>`;
      cplHtml += `
        <div style="margin-top:6px;">
          <div class="tech-row"><span class="tech-k">${esc(T("ins_pic_fps"))}</span><span class="tech-v selectable">${esc(cpl.resolutionText)} · ${esc(cpl.frameRateText)}</span></div>
          <div class="tech-row"><span class="tech-k">${esc(T("ins_snd"))}</span><span class="tech-v selectable">${esc(cpl.soundText)}</span></div>
          <div class="tech-row"><span class="tech-k">${esc(T("ins_dur_reel"))}</span><span class="tech-v selectable">${esc(cpl.durationText)}  ·  ${cpl.reelCount} ${esc(T("ins_reels"))}</span></div>
          <div class="tech-row"><span class="tech-k">${esc(T("ins_schema"))}</span><span class="tech-v selectable">${esc(d.standard)} ${esc(d.packageType)} · ${esc(cpl.signed ? T("ins_signed") : T("ins_unsigned"))}</span></div>
          ${ovRowHtml}
          ${multiCplHtml}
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
    const rLang = document.getElementById("selReportLang").value;
    document.getElementById("reportFooterMeta").textContent = T("r_footer_fmt", state.reportFormat, LANG_NAMES[rLang] || rLang);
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
    box.textContent = T("upd_checking");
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
        case "app_init":
          if (typeof p.hasDesktopShortcut === "boolean") {
            state.hasDesktopShortcut = p.hasDesktopShortcut;
            refreshShortcutButtons();
          }
          if (p.appVersion) {
            const verLbl = "BAKSI " + p.appVersion;
            const topTitle = document.getElementById("topAppTitle");
            const aboutBadge = document.getElementById("aboutVerBadge");
            const helpFooter = document.getElementById("helpFooterVer");
            if (topTitle) topTitle.textContent = verLbl;
            if (aboutBadge) aboutBadge.textContent = verLbl;
            if (helpFooter) helpFooter.textContent = `CINEOPS · ${verLbl}  ·  Open-Source Digital Cinema Analyzer`;
            document.title = "CINEOPS · " + verLbl;
          }
          break;

        case "shortcut_result":
          if (typeof p.exists === "boolean") {
            state.hasDesktopShortcut = p.exists;
            refreshShortcutButtons();
          }
          break;

        case "vault_result":
          renderVault(p);
          if (p && p.conflicts && p.conflicts.length > 0) {
            enqueueVaultConflicts(p.conflicts);
          } else if (state.moveQueue && state.moveQueue.length > 0 && !state.activeMoveCtx) {
            presentNextMoveModalItem();
          }
          break;

        case "simple_result":
          renderSimple(p);
          if (state.activeTab === "report") requestReportPreview();
          break;

        case "deep_slot_selected": {
          const pr = p.probe || null;
          const samePath = (a, b) => !!a && !!b && a.replace(/[\\/]+$/, "").toLowerCase() === b.replace(/[\\/]+$/, "").toLowerCase();
          if (p.slot === "ov") {
            if (pr && pr.packageType === "VF" && (!state.deepVfPath || !state.deepVf2Path)) {
              if (!samePath(p.path, state.deepVfPath) && !samePath(p.path, state.deepVf2Path)) {
                if (!state.deepVfPath) state.deepVfPath = p.path;
                else state.deepVf2Path = p.path;
              }
              if (!state.deepOvPath && pr.suggestedOvPath) {
                state.deepOvPath = pr.suggestedOvPath;
                state.deepOvAutoDetected = true;
                showToast(T("toast_vf_ov_auto", pr.suggestedOvPath.split(/[\\/]/).pop()));
              } else {
                showToast(T("toast_vf_moved_to_vf_slot"));
              }
            } else {
              state.deepOvPath = p.path;
              state.deepOvAutoDetected = false;
            }
            refreshDeepInputRows();
          } else if (p.slot === "vf" || p.slot === "vf2") {
            if (pr && pr.packageType === "OV" && pr.hasAssetMap && !state.deepOvPath) {
              state.deepOvPath = p.path;
              state.deepOvAutoDetected = false;
              showToast(T("toast_ov_moved_to_ov_slot"));
            } else {
              const otherVf = p.slot === "vf" ? state.deepVf2Path : state.deepVfPath;
              if (samePath(p.path, otherVf)) {
                showToast(T("toast_vf_dup"));
              } else {
                if (p.slot === "vf") state.deepVfPath = p.path;
                else state.deepVf2Path = p.path;

                if (!state.deepOvPath && p.suggestedOvPath) {
                  state.deepOvPath = p.suggestedOvPath;
                  state.deepOvAutoDetected = true;
                  showToast(T("toast_vf_ov_auto", p.suggestedOvPath.split(/[\\/]/).pop()));
                } else if (!state.deepOvPath && pr && pr.externalRefCount > 0) {
                  showToast(T("toast_vf_need_ov", pr.externalRefCount));
                }
              }
            }
            refreshDeepInputRows();
          } else if (p.slot === "kdm") {
            state.deepKdmPath = p.path;
            document.getElementById("btnDeepPickKdm").textContent = p.path.split(/[\\/]/).pop();
            document.getElementById("btnDeepClearKdm").classList.remove("hidden");
          }
          break;
        }

        case "deep_slots_dropped":
          if (p.ovPath) {
            state.deepOvPath = p.ovPath;
            state.deepOvAutoDetected = !!p.ovAutoDetected;
          }
          if (p.vfPath) {
            state.deepVfPath = p.vfPath;
          }
          if (p.vf2Path) {
            state.deepVf2Path = p.vf2Path;
          }
          if (p.ovAutoDetected && p.ovPath) {
            showToast(T("toast_vf_ov_auto", p.ovPath.split(/[\\/]/).pop()));
          }
          if (p.kdmPath) {
            state.deepKdmPath = p.kdmPath;
            document.getElementById("btnDeepPickKdm").textContent = p.kdmPath.split(/[\\/]/).pop();
            document.getElementById("btnDeepClearKdm").classList.remove("hidden");
          }
          refreshDeepInputRows();
          break;

        case "deep_progress":
          document.getElementById("deepProgFill").style.width = (p.pct || 0) + "%";
          document.getElementById("deepProgLabel").textContent = p.stage || "";
          break;

        case "deep_result":
          renderDeepResult(p);
          if (state.activeTab === "report") requestReportPreview();
          break;

        case "deep_localized":
          if (!state.deepRunning) {
            renderDeepResult(p);
            if (state.activeTab === "report") requestReportPreview();
          }
          break;

        case "deep_cleared":
          clearDeepComplete();
          break;

        case "all_cleared":
          clearDeepComplete();
          state.titleManuallyEdited = false;
          document.getElementById("inpReportTitle").value = "";
          switchTab("simple");
          if (p.message) showToast(p.message, false);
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
            box.innerHTML = `${esc(p.message)} <a href="#" class="ext-link" data-url="${esc(p.releaseUrl)}">${esc(T("upd_download"))}</a>`;
          } else {
            box.textContent = p.message;
          }
          break;
        }

        case "toast":
          if (p.message) showToast(p.message, !!p.canClear);
          break;
      }
    });
  }

  applyLanguage(state.lang, false);
  send("ui_ready", { lang: state.lang });
})();
