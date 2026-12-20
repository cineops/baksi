import Cocoa
import WebKit
import UniformTypeIdentifiers

// MARK: - Subclassed WKWebView for Native Finder File & DCP Folder Drag-and-Drop
final class BaksiWebView: WKWebView {
    var onFilesDropped: (([String]) -> Void)?

    private func extractDroppedPaths(_ sender: NSDraggingInfo) -> [String] {
        let pb = sender.draggingPasteboard
        let opts: [NSPasteboard.ReadingOptionKey: Any] = [.urlReadingFileURLsOnly: true]
        guard let urls = pb.readObjects(forClasses: [NSURL.self], options: opts) as? [URL] else {
            return []
        }
        return urls.map { $0.path }.filter { !$0.isEmpty }
    }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        let paths = extractDroppedPaths(sender)
        if !paths.isEmpty {
            evaluateJavaScript("document.querySelectorAll('.dropzone, .vault-toolbar-card').forEach(el => el.classList.add('drag-over'));", completionHandler: nil)
            return .copy
        }
        return super.draggingEntered(sender)
    }

    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation {
        let paths = extractDroppedPaths(sender)
        if !paths.isEmpty {
            return .copy
        }
        return super.draggingUpdated(sender)
    }

    override func draggingExited(_ sender: NSDraggingInfo?) {
        evaluateJavaScript("window.__baksiHoverDropMode = null; document.querySelectorAll('.dropzone, .vault-toolbar-card, .scan-row-ov').forEach(el => el.classList.remove('drag-over'));", completionHandler: nil)
        super.draggingExited(sender)
    }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        evaluateJavaScript("document.querySelectorAll('.dropzone, .vault-toolbar-card, .scan-row-ov').forEach(el => el.classList.remove('drag-over'));", completionHandler: nil)
        let paths = extractDroppedPaths(sender)
        if !paths.isEmpty {
            onFilesDropped?(paths)
            return true
        }
        return super.performDragOperation(sender)
    }

    override func willOpenMenu(_ menu: NSMenu, with event: NSEvent) {
        // Strip Reload / Back / Inspect items, keeping only Cut / Copy / Paste / Select All
        let allowedSelectors: Set<String> = ["cut:", "copy:", "paste:", "pasteAsPlainText:", "selectAll:"]
        for item in menu.items.reversed() {
            if item.isSeparatorItem {
                menu.removeItem(item)
                continue
            }
            let selName = item.action.map { NSStringFromSelector($0) } ?? ""
            if !allowedSelectors.contains(selName) {
                menu.removeItem(item)
            }
        }
        super.willOpenMenu(menu, with: event)
    }
}

// MARK: - Offscreen Vector A4 PDF Renderer
final class PdfExportHelper: NSObject, WKNavigationDelegate {
    private var pdfWebView: WKWebView?
    private var targetUrl: URL?
    private var onComplete: ((Bool) -> Void)?

    func renderAndSave(htmlBody: String, stylesCss: String, to saveUrl: URL, completion: @escaping (Bool) -> Void) {
        self.targetUrl = saveUrl
        self.onComplete = completion

        let cfg = WKWebViewConfiguration()
        let wv = WKWebView(frame: NSRect(x: 0, y: 0, width: 794, height: 1123), configuration: cfg)
        wv.navigationDelegate = self
        self.pdfWebView = wv

        let fullHtml = """
        <!DOCTYPE html>
        <html>
        <head>
          <meta charset="utf-8" />
          <style>
          \(stylesCss)
          html, body {
            background: #ffffff !important;
            width: 794px !important;
            height: auto !important;
            min-height: 0 !important;
            overflow: visible !important;
            margin: 0 !important;
            padding: 18px 22px !important;
            -webkit-print-color-adjust: exact !important;
            print-color-adjust: exact !important;
          }
          .a4-sheet {
            width: 100% !important;
            max-width: none !important;
            border: none !important;
            box-shadow: none !important;
            padding: 0 !important;
            margin: 0 !important;
          }
          </style>
        </head>
        <body>\(htmlBody)</body>
        </html>
        """

        wv.loadHTMLString(fullHtml, baseURL: nil)
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.14) { [weak self] in
            guard let self = self, let saveUrl = self.targetUrl else { return }
            webView.evaluateJavaScript("Math.max(document.body.scrollHeight, document.documentElement.scrollHeight, 1123)") { res, _ in
                let h: CGFloat
                if let num = res as? NSNumber {
                    h = CGFloat(truncating: num)
                } else if let dbl = res as? Double {
                    h = CGFloat(dbl)
                } else {
                    h = 1123.0
                }
                webView.setFrameSize(NSSize(width: 794, height: h))
                let pdfCfg = WKPDFConfiguration()
                pdfCfg.rect = CGRect(x: 0, y: 0, width: 794, height: h)
                webView.createPDF(configuration: pdfCfg) { result in
                    var ok = false
                    if case .success(let data) = result {
                        do {
                            try data.write(to: saveUrl, options: .atomic)
                            ok = true
                        } catch {
                            ok = false
                        }
                    }
                    let cb = self.onComplete
                    self.pdfWebView = nil
                    self.onComplete = nil
                    cb?(ok)
                }
            }
        }
    }
}

// MARK: - Main macOS Application Delegate & Bridge Controller
final class AppDelegate: NSObject, NSApplicationDelegate, WKScriptMessageHandler, NSWindowDelegate {
    private var window: NSWindow!
    private var webView: BaksiWebView!
    private var engineProcess: Process?
    private var engineStdin: FileHandle?
    private var stylesCssCache: String = ""
    private var activePdfHelper: PdfExportHelper?
    private var currentLang: String = "tr"
    private var pendingOpenFiles: [String] = []
    private var uiReadyReceived: Bool = false

    func application(_ sender: NSApplication, openFiles filenames: [String]) {
        if uiReadyReceived {
            sendToEngine(["action": "simple_add_paths", "lang": currentLang, "paths": filenames])
        } else {
            pendingOpenFiles.append(contentsOf: filenames)
        }
        sender.reply(toOpenOrPrint: .success)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        setupMainMenu()
        startEngineProcess()
        setupWindowAndWebView()
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        try? engineStdin?.close()
        if let proc = engineProcess, proc.isRunning {
            proc.terminate()
        }
    }

    private func setupMainMenu() {
        let mainMenu = NSMenu()

        // App Menu
        let appMenuItem = NSMenuItem()
        mainMenu.addItem(appMenuItem)
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "About CineOPS BAKSI", action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent: "")
        appMenu.addItem(NSMenuItem.separator())
        appMenu.addItem(withTitle: "Hide CineOPS BAKSI", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        let hideOthers = appMenu.addItem(withTitle: "Hide Others", action: #selector(NSApplication.hideOtherApplications(_:)), keyEquivalent: "h")
        hideOthers.keyEquivalentModifierMask = [.command, .option]
        appMenu.addItem(NSMenuItem.separator())
        appMenu.addItem(withTitle: "Quit CineOPS BAKSI", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appMenuItem.submenu = appMenu

        // Edit Menu (essential for Cmd+C / Cmd+V / Cmd+X / Cmd+A inside WKWebView inputs)
        let editMenuItem = NSMenuItem()
        mainMenu.addItem(editMenuItem)
        let editMenu = NSMenu(title: "Edit")
        editMenu.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        editMenu.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "Z")
        editMenu.addItem(NSMenuItem.separator())
        editMenu.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editMenuItem.submenu = editMenu

        // Window Menu
        let winMenuItem = NSMenuItem()
        mainMenu.addItem(winMenuItem)
        let winMenu = NSMenu(title: "Window")
        winMenu.addItem(withTitle: "Minimize", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        winMenu.addItem(withTitle: "Zoom", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")
        winMenu.addItem(withTitle: "Close Window", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        winMenuItem.submenu = winMenu

        NSApp.mainMenu = mainMenu
    }

    private func startEngineProcess() {
        let execUrl = Bundle.main.executableURL ?? URL(fileURLWithPath: CommandLine.arguments[0])
        let macOsDir = execUrl.deletingLastPathComponent()
        let engineUrl = macOsDir.appendingPathComponent("baksi-engine")

        let proc = Process()
        proc.executableURL = engineUrl

        let inPipe = Pipe()
        let outPipe = Pipe()
        proc.standardInput = inPipe
        proc.standardOutput = outPipe
        proc.standardError = FileHandle.nullDevice

        self.engineStdin = inPipe.fileHandleForWriting
        self.engineProcess = proc

        let outHandle = outPipe.fileHandleForReading
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            var buffer = Data()
            let newline = UInt8(ascii: "\n")
            while true {
                let chunk = outHandle.availableData
                if chunk.isEmpty { break }
                buffer.append(chunk)
                while let idx = buffer.firstIndex(of: newline) {
                    let lineData = buffer.subdata(in: 0..<idx)
                    buffer.removeSubrange(0...idx)
                    if let lineStr = String(data: lineData, encoding: .utf8), !lineStr.isEmpty {
                        DispatchQueue.main.async {
                            self?.handleEngineLine(lineStr)
                        }
                    }
                }
            }
        }

        do {
            try proc.run()
        } catch {
            let alert = NSAlert()
            alert.messageText = "CINEOPS · BAKSI Engine Error"
            alert.informativeText = "Could not launch embedded baksi-engine:\n\(error.localizedDescription)"
            alert.runModal()
        }
    }

    private func setupWindowAndWebView() {
        let rect = NSRect(x: 0, y: 0, width: 1320, height: 900)
        window = NSWindow(
            contentRect: rect,
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = "CINEOPS · BAKSI v1.3.0 — DCP Analyzer"
        window.minSize = NSSize(width: 1120, height: 760)
        window.backgroundColor = NSColor(calibratedRed: 245/255.0, green: 247/255.0, blue: 251/255.0, alpha: 1.0)
        window.center()
        window.delegate = self

        let ucc = WKUserContentController()
        ucc.add(self, name: "baksi")

        // Inject WebView2 compatibility bridge + hide Windows-only min/max/close buttons on macOS
        let bridgeJs = """
        (function() {
          window.__baksiListeners = [];
          window.chrome = window.chrome || {};
          window.chrome.webview = {
            postMessage: function(msg) {
              window.webkit.messageHandlers.baksi.postMessage(JSON.stringify(msg));
            },
            postMessageWithAdditionalObjects: function(msg, files) {
              window.webkit.messageHandlers.baksi.postMessage(JSON.stringify(msg));
            },
            addEventListener: function(type, fn) {
              if (type === "message" && typeof fn === "function") {
                window.__baksiListeners.push(fn);
              }
            }
          };
          window.__baksiDeliver = function(msgObj) {
            for (var i = 0; i < window.__baksiListeners.length; i++) {
              try { window.__baksiListeners[i]({ data: msgObj }); } catch (e) {}
            }
          };
          document.addEventListener("DOMContentLoaded", function() {
            var st = document.createElement("style");
            st.textContent = "#winControls { display: none !important; }";
            document.head.appendChild(st);
          });
        })();
        """
        ucc.addUserScript(WKUserScript(source: bridgeJs, injectionTime: .atDocumentStart, forMainFrameOnly: true))

        let cfg = WKWebViewConfiguration()
        cfg.userContentController = ucc
        cfg.preferences.setValue(false, forKey: "developerExtrasEnabled")

        webView = BaksiWebView(frame: rect, configuration: cfg)
        webView.autoresizingMask = [.width, .height]
        webView.registerForDraggedTypes([.fileURL])
        webView.onFilesDropped = { [weak self] paths in
            self?.handleDroppedFiles(paths)
        }

        window.contentView = webView

        let resUrl = Bundle.main.resourceURL ?? URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
        let uiDir = resUrl.appendingPathComponent("UI", isDirectory: true)
        let cssUrl = uiDir.appendingPathComponent("styles.css")
        if let cssTxt = try? String(contentsOf: cssUrl, encoding: .utf8) {
            self.stylesCssCache = cssTxt
        }

        let indexUrl = uiDir.appendingPathComponent("index.html")
        webView.loadFileURL(indexUrl, allowingReadAccessTo: uiDir)
        window.makeKeyAndOrderFront(nil)
    }

    private func handleDroppedFiles(_ paths: [String]) {
        let js = """
        (function() {
          var hover = window.__baksiHoverDropMode;
          window.__baksiHoverDropMode = null;
          var active = document.querySelector('.workspace.active');
          if (!active) return 'simple';
          if (active.id === 'tab-halls') return 'vault';
          if (active.id === 'tab-deep') {
            if (hover === 'deep_vf2') return 'deep_vf2';
            if (hover === 'deep_vf') return 'deep_vf';
            return 'deep';
          }
          return 'simple';
        })()
        """
        webView.evaluateJavaScript(js) { [weak self] res, _ in
            guard let self = self else { return }
            let mode = (res as? String) ?? "simple"
            self.sendToEngine([
                "action": "mac_drop_paths",
                "mode": mode,
                "lang": self.currentLang,
                "paths": paths
            ])
        }
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard let rawStr = message.body as? String,
              let data = rawStr.data(using: .utf8),
              let obj = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            return
        }

        let action = (obj["action"] as? String) ?? ""
        if let l = obj["lang"] as? String, !l.isEmpty {
            currentLang = l
        }

        switch action {
        case "ui_ready":
            uiReadyReceived = true
            sendRawToEngine(rawStr)
            if !pendingOpenFiles.isEmpty {
                let queued = pendingOpenFiles
                pendingOpenFiles.removeAll()
                sendToEngine(["action": "simple_add_paths", "lang": currentLang, "paths": queued])
            }

        case "win_drag":
            if let ev = NSApp.currentEvent {
                window.performDrag(with: ev)
            }
        case "win_minimize":
            window.miniaturize(nil)
        case "win_maximize":
            window.zoom(nil)
        case "win_close":
            window.performClose(nil)

        case "open_url":
            let urlStr = (obj["url"] as? String) ?? "https://www.cineops.com.tr"
            if (urlStr.hasPrefix("https://") || urlStr.hasPrefix("http://")), let u = URL(string: urlStr) {
                NSWorkspace.shared.open(u)
            }

        case "simple_pick_files":
            pickFiles(
                title: locPick("CPL, KDM, .PEM veya .ZIP Dosyalarını Seçin",
                               "Select CPL, KDM, .PEM, or .ZIP Files",
                               "CPL-, KDM-, .PEM- oder .ZIP-Dateien auswählen",
                               "Seleccionar archivos CPL, KDM, .PEM o .ZIP"),
                extensions: ["xml", "pem", "cer", "crt", "zip"],
                multiple: true
            ) { [weak self] paths in
                guard let self = self, !paths.isEmpty else { return }
                self.sendToEngine(["action": "simple_add_paths", "lang": self.currentLang, "paths": paths])
            }

        case "simple_pick_folder":
            pickFolder(
                title: locPick("CPL, KDM veya .PEM İçeren Klasörü Seçin",
                               "Select Folder Containing CPL, KDM, or .PEM Files",
                               "Ordner mit CPL-, KDM- oder .PEM-Dateien auswählen",
                               "Seleccionar carpeta con archivos CPL, KDM o .PEM")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "simple_add_paths", "lang": self.currentLang, "paths": [f]])
            }

        case "simple_pick_ov":
            pickFolder(
                title: locPick("Basit İnceleme İçin Ana OV DCP Klasörünü Seçin",
                               "Select Base OV DCP Folder for Quick Check",
                               "Basis-OV-DCP-Ordner für Schnellprüfung auswählen",
                               "Seleccionar carpeta DCP OV base para Inspección rápida")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "simple_add_paths", "lang": self.currentLang, "paths": [f]])
            }

        case "simple_pick_vf":
            pickFolder(
                title: locPick("Basit İnceleme İçin VF (Ek Versiyon) DCP Klasörünü Seçin",
                               "Select VF (Supplemental) DCP Folder for Quick Check",
                               "VF-DCP-Ordner (Zusatzpaket) für Schnellprüfung auswählen",
                               "Seleccionar carpeta DCP VF (Suplementario) para Inspección rápida")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "simple_add_paths", "lang": self.currentLang, "paths": [f]])
            }

        case "vault_pick_files":
            pickFiles(
                title: locPick("Salonlarım İçin .PEM / .CER / .CRT veya .ZIP Seçin",
                               "Select .PEM / .CER / .CRT or .ZIP Certificates",
                               ".PEM- / .CER- / .CRT- oder .ZIP-Zertifikate auswählen",
                               "Seleccionar certificados .PEM / .CER / .CRT o .ZIP"),
                extensions: ["pem", "cer", "crt", "zip"],
                multiple: true
            ) { [weak self] paths in
                guard let self = self, !paths.isEmpty else { return }
                self.sendToEngine(["action": "vault_add_paths", "lang": self.currentLang, "paths": paths])
            }

        case "vault_pick_folder":
            pickFolder(
                title: locPick("Salon .PEM Sertifikalarını İçeren Klasörü Seçin",
                               "Select Folder Containing Screen .PEM Certificates",
                               "Ordner mit Saal-.PEM-Zertifikaten auswählen",
                               "Seleccionar carpeta con certificados .PEM de salas")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "vault_add_paths", "lang": self.currentLang, "paths": [f]])
            }

        case "vault_replace_pem":
            let vid = (obj["id"] as? String) ?? ""
            pickFiles(
                title: locPick("Bu Salon İçin Yeni .PEM veya .ZIP Seçin",
                               "Select Replacement .PEM or .ZIP for This Screen",
                               "Neues .PEM-Zertifikat oder .ZIP für diesen Saal auswählen",
                               "Seleccionar nuevo .PEM o .ZIP para esta sala"),
                extensions: ["pem", "cer", "crt", "zip"],
                multiple: false
            ) { [weak self] paths in
                guard let self = self, let first = paths.first, !vid.isEmpty else { return }
                self.sendToEngine(["action": "vault_replace_pem_path", "lang": self.currentLang, "id": vid, "path": first])
            }

        case "deep_pick_ov_slot":
            pickFolder(
                title: locPick("Ana OV (Original Version) DCP Klasörünü Seçin",
                               "Select Base OV (Original Version) DCP Folder",
                               "Basis-OV-DCP-Ordner (Original Version) auswählen",
                               "Seleccionar carpeta DCP OV base (Original Version)")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "deep_probe_picked", "lang": self.currentLang, "slot": "ov", "path": f])
            }

        case "deep_pick_vf_slot", "deep_pick_vf2_slot":
            let targetSlot = (action == "deep_pick_vf2_slot") ? "vf2" : "vf"
            pickFolder(
                title: (targetSlot == "vf2")
                    ? locPick("2. VF (İkinci Ek Versiyon) DCP Klasörünü Seçin",
                              "Select 2nd VF (Supplemental) DCP Folder",
                              "2. VF-DCP-Ordner auswählen",
                              "Seleccionar 2.ª carpeta DCP VF")
                    : locPick("1. VF (Altyazı / Dublaj / Ek Versiyon) DCP Klasörünü Seçin",
                              "Select 1st VF (Subtitle / Dubbing / Supplemental) DCP Folder",
                              "1. VF-DCP-Ordner (Untertitel / Synchronfassung) auswählen",
                              "Seleccionar 1.ª carpeta DCP VF (Subtítulos / Doblaje)")
            ) { [weak self] folder in
                guard let self = self, let f = folder else { return }
                self.sendToEngine(["action": "deep_probe_picked", "lang": self.currentLang, "slot": targetSlot, "path": f])
            }

        case "create_desktop_shortcut":
            createMacDesktopAlias()

        case "deep_pick_kdm":
            pickFiles(
                title: locPick("Şifreli DCP ile Doğrulanacak KDM (.xml) Dosyasını Seçin",
                               "Select KDM (.xml) File to Validate Against DCP",
                               "KDM-Datei (.xml) für DCP-Prüfung auswählen",
                               "Seleccionar archivo KDM (.xml) para validar con el DCP"),
                extensions: ["xml"],
                multiple: false
            ) { [weak self] paths in
                guard let self = self, let first = paths.first else { return }
                self.deliverToJs(type: "deep_slot_selected", payload: ["slot": "kdm", "path": first])
            }

        default:
            sendRawToEngine(rawStr)
        }
    }

    private func handleEngineLine(_ line: String) {
        guard let data = line.data(using: .utf8),
              let obj = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let msgType = obj["type"] as? String else {
            return
        }

        if msgType == "mac_set_clipboard" {
            if let payload = obj["payload"] as? [String: Any] {
                if let text = payload["text"] as? String {
                    let pb = NSPasteboard.general
                    pb.clearContents()
                    pb.setString(text, forType: .string)
                }
                if let toastMsg = payload["toast"] as? String, !toastMsg.isEmpty {
                    deliverToJs(type: "toast", payload: ["message": toastMsg, "canClear": false])
                }
            }
            return
        }

        if msgType == "mac_save_report" {
            if let payload = obj["payload"] as? [String: Any] {
                handleSaveReport(payload)
            }
            return
        }

        // Deliver JSON directly to window.__baksiDeliver(...)
        webView.evaluateJavaScript("window.__baksiDeliver(\(line));", completionHandler: nil)
    }

    private func handleSaveReport(_ payload: [String: Any]) {
        let isPdf = (payload["isPdf"] as? Bool) ?? true
        let fileName = (payload["fileName"] as? String) ?? (isPdf ? "BAKSI_Report.pdf" : "BAKSI_Report.txt")
        let plainText = (payload["plainText"] as? String) ?? ""
        let htmlPreview = (payload["htmlPreview"] as? String) ?? ""

        let panel = NSSavePanel()
        panel.title = locPick("Teknik Doğrulama Raporunu Dışa Aktar",
                              "Export Technical Validation Report",
                              "Technischen Prüfbericht exportieren",
                              "Exportar informe de validación técnica")
        panel.nameFieldStringValue = fileName
        panel.canCreateDirectories = true

        panel.beginSheetModal(for: window) { [weak self] resp in
            guard let self = self, resp == .OK, let saveUrl = panel.url else { return }
            if !isPdf {
                do {
                    try plainText.write(to: saveUrl, atomically: true, encoding: .utf8)
                    let msg = self.locPick("TXT raporu kaydedildi: ", "TXT report saved: ", "TXT-Bericht gespeichert: ", "Informe TXT guardado: ") + saveUrl.lastPathComponent
                    self.deliverToJs(type: "toast", payload: ["message": msg, "canClear": true])
                } catch {
                    self.deliverToJs(type: "toast", payload: ["message": error.localizedDescription, "canClear": false])
                }
            } else {
                let helper = PdfExportHelper()
                self.activePdfHelper = helper
                helper.renderAndSave(htmlBody: htmlPreview, stylesCss: self.stylesCssCache, to: saveUrl) { ok in
                    self.activePdfHelper = nil
                    let msg = ok
                        ? (self.locPick("PDF raporu kaydedildi: ", "PDF report saved: ", "PDF-Bericht gespeichert: ", "Informe PDF guardado: ") + saveUrl.lastPathComponent)
                        : self.locPick("PDF oluşturma hatası.", "Failed to generate PDF.", "Fehler beim PDF-Export.", "Error al generar PDF.")
                    self.deliverToJs(type: "toast", payload: ["message": msg, "canClear": ok])
                }
            }
        }
    }

    private func pickFiles(title: String, extensions: [String], multiple: Bool, completion: @escaping ([String]) -> Void) {
        let panel = NSOpenPanel()
        panel.title = title
        panel.message = title
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = multiple
        let contentTypes = extensions.compactMap { UTType(filenameExtension: $0) }
        if !contentTypes.isEmpty {
            panel.allowedContentTypes = contentTypes
        }
        panel.allowsOtherFileTypes = true
        panel.beginSheetModal(for: window) { resp in
            if resp == .OK {
                completion(panel.urls.map { $0.path })
            }
        }
    }

    private func pickFolder(title: String, completion: @escaping (String?) -> Void) {
        let panel = NSOpenPanel()
        panel.title = title
        panel.message = title
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        panel.beginSheetModal(for: window) { resp in
            if resp == .OK {
                completion(panel.url?.path)
            }
        }
    }

    private func sendToEngine(_ dict: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: dict),
              let str = String(data: data, encoding: .utf8) else { return }
        sendRawToEngine(str)
    }

    private func sendRawToEngine(_ jsonLine: String) {
        guard let fh = engineStdin,
              let data = (jsonLine + "\n").data(using: .utf8) else { return }
        try? fh.write(contentsOf: data)
    }

    private func deliverToJs(type: String, payload: [String: Any]) {
        let msg: [String: Any] = ["type": type, "payload": payload]
        guard let data = try? JSONSerialization.data(withJSONObject: msg),
              let str = String(data: data, encoding: .utf8) else { return }
        webView.evaluateJavaScript("window.__baksiDeliver(\(str));", completionHandler: nil)
    }

    private func createMacDesktopAlias() {
        guard let desktopUrl = FileManager.default.urls(for: .desktopDirectory, in: .userDomainMask).first else {
            let msg = locPick("Masaüstü klasörü bulunamadı.", "Desktop folder not found.", "Desktop-Ordner nicht gefunden.", "No se encontró la carpeta del Escritorio.")
            deliverToJs(type: "toast", payload: ["message": msg, "canClear": false])
            return
        }
        let aliasUrl = desktopUrl.appendingPathComponent("CineOPS BAKSI")
        let existed = FileManager.default.fileExists(atPath: aliasUrl.path)
        let targetUrl = Bundle.main.bundleURL
        do {
            let bookmark = try targetUrl.bookmarkData(options: .suitableForBookmarkFile, includingResourceValuesForKeys: nil, relativeTo: nil)
            try URL.writeBookmarkData(bookmark, to: aliasUrl)
            let msg = existed
                ? locPick("✓ Masaüstü kısayolu güncellendi (CineOPS BAKSI).",
                          "✓ Desktop alias updated (CineOPS BAKSI).",
                          "✓ Desktop-Alias aktualisiert (CineOPS BAKSI).",
                          "✓ Acceso directo en el escritorio actualizado (CineOPS BAKSI).")
                : locPick("✓ Masaüstüne 'CineOPS BAKSI' kısayolu oluşturuldu.",
                          "✓ 'CineOPS BAKSI' alias created on Desktop.",
                          "✓ Alias 'CineOPS BAKSI' auf dem Desktop erstellt.",
                          "✓ Acceso directo 'CineOPS BAKSI' creado en el Escritorio.")
            deliverToJs(type: "shortcut_result", payload: ["ok": true, "exists": true, "message": msg])
            deliverToJs(type: "toast", payload: ["message": msg, "canClear": false])
        } catch {
            let msg = locPick("Masaüstü kısayolu oluşturulamadı: ",
                              "Could not create desktop alias: ",
                              "Desktop-Alias konnte nicht erstellt werden: ",
                              "No se pudo crear el acceso directo: ") + error.localizedDescription
            deliverToJs(type: "shortcut_result", payload: ["ok": false, "exists": existed, "message": msg])
            deliverToJs(type: "toast", payload: ["message": msg, "canClear": false])
        }
    }

    private func locPick(_ tr: String, _ en: String, _ de: String, _ es: String) -> String {
        switch currentLang.lowercased() {
        case "en": return en
        case "de": return de
        case "es": return es
        default: return tr
        }
    }
}

// MARK: - App Entrypoint
let app = NSApplication.shared
app.setActivationPolicy(.regular)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
