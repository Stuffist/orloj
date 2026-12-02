// Small browser services for the Blazor apps (called through JS interop).
window.olomoc = {
    // Saves a text as a file (download).
    download(fileName, text, type) {
        const url = URL.createObjectURL(new Blob([text], { type: type || "application/octet-stream" }));
        const link = Object.assign(document.createElement("a"), { href: url, download: fileName });
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    // Card sheet as a PNG image: white page of widthMm × heightMm at dpi dots per inch, each card
    // drawn at its position (mm). Images from the same site (otherwise the browser forbids
    // exporting the canvas).
    // title (optional): { text, y, size, left, right } in mm, as on the printed sheet (.card-sheet-title).
    async renderCards(fileName, widthMm, heightMm, dpi, cards, title) {
        const px = mm => Math.round(mm / 25.4 * dpi);
        const canvas = Object.assign(document.createElement("canvas"), { width: px(widthMm), height: px(heightMm) });
        const ctx = canvas.getContext("2d");
        ctx.fillStyle = "#fff";
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        ctx.imageSmoothingQuality = "high";
        const images = await Promise.all(cards.map(c => new Promise((resolve, reject) => {
            const img = new Image();
            img.onload = () => resolve(img);
            img.onerror = () => reject(new Error(c.src));
            img.src = c.src;
        })));
        cards.forEach((c, i) => ctx.drawImage(images[i], px(c.x), px(c.y), px(c.w), px(c.h)));
        if (title) {
            ctx.fillStyle = "#1a1a1a";
            ctx.font = `700 ${px(title.size)}px ${getComputedStyle(document.body).fontFamily}`;
            ctx.textAlign = "center";
            ctx.textBaseline = "middle";
            // Too long: narrowed to the cards' width.
            ctx.fillText(title.text, px((title.left + title.right) / 2), px(title.y), px(title.right - title.left));
        }
        const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/png"));
        const url = URL.createObjectURL(blob);
        const link = Object.assign(document.createElement("a"), { href: url, download: fileName });
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    // Small separate window (reused if it is already open under this name), to place next to the
    // page (optional width and height). Returns false if the browser blocked it.
    openWindow(url, name, width = 480, height = 900) {
        const w = window.open(url, name, `popup,width=${width},height=${height}`);
        if (!w) return false;
        w.focus();
        return true;
    },

    // Browser print window (print or "Save as PDF").
    print() { window.print(); },

    // Back on the tab (page visible again): calls the given .NET method.
    // Returns an identifier for offVisible.
    onVisible(dotnetRef, method) {
        const handler = () => { if (document.visibilityState === "visible") dotnetRef.invokeMethodAsync(method); };
        document.addEventListener("visibilitychange", handler);
        window.olomoc._handlers.push(handler);
        return window.olomoc._handlers.length - 1;
    },
    offVisible(id) {
        const handler = window.olomoc._handlers[id];
        if (handler) document.removeEventListener("visibilitychange", handler);
        window.olomoc._handlers[id] = null;
    },

    // localStorage key changed by another window of the site (cabal published by the builder):
    // calls the given .NET method with the new value. Returns an identifier for offStorage.
    onStorage(dotnetRef, key, method) {
        const handler = e => { if (e.key === key) dotnetRef.invokeMethodAsync(method, e.newValue); };
        window.addEventListener("storage", handler);
        window.olomoc._handlers.push(handler);
        return window.olomoc._handlers.length - 1;
    },
    offStorage(id) {
        const handler = window.olomoc._handlers[id];
        if (handler) window.removeEventListener("storage", handler);
        window.olomoc._handlers[id] = null;
    },
    // Ctrl+Z (⌘Z on a Mac), without Shift nor Alt, outside the text fields (their own undo kept): calls
    // the given .NET method instead of the browser's. Returns an identifier for offUndoKey.
    onUndoKey(dotnetRef, method) {
        const handler = e => {
            if (!(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || e.key.toLowerCase() !== "z") return;
            const el = document.activeElement;
            if (el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName))) return;
            e.preventDefault();
            dotnetRef.invokeMethodAsync(method);
        };
        document.addEventListener("keydown", handler);
        window.olomoc._handlers.push(handler);
        return window.olomoc._handlers.length - 1;
    },
    offUndoKey(id) {
        const handler = window.olomoc._handlers[id];
        if (handler) document.removeEventListener("keydown", handler);
        window.olomoc._handlers[id] = null;
    },
    _handlers: [],
};

// App usable offline: the site's service worker (/service-worker.js, scope "/").
if ("serviceWorker" in navigator) {
    performance.setResourceTimingBufferSize(1000);      // all the Blazor files (hundreds in Debug)
    navigator.serviceWorker.register("/service-worker.js", { scope: "/" }).catch(() => { });

    // Page and files loaded so far, to keep in the cache if they are not there yet: those of the
    // first visit, loaded before the service worker takes over.
    const sendLoaded = () => navigator.serviceWorker.controller?.postMessage({
        type: "loaded",
        page: location.href,
        files: performance.getEntriesByType("resource").map(e => e.name),
    });
    navigator.serviceWorker.addEventListener("controllerchange", sendLoaded);
    document.addEventListener("visibilitychange", () => { if (document.visibilityState === "hidden") sendLoaded(); });
}

// Cards bigger when hovered (img.card-zoom): one enlarged copy, fixed beside the card and kept on
// screen, in the full-screen element when there is one (outside it, nothing shows). Fixed, it is
// not clipped by a scrolling column as a scaled image would be. Its image: the card's data-zoom
// (bigger, loaded only then; the card's own image meanwhile), else the card's. Mouse only (a tap
// acts on the card).
(() => {
    const width = 23.4;                     // rem: the hostiles' profiles at a readable size
    const margin = 8;                       // px from the edges of the screen and from the card
    let zoom = null, shown = null;
    // The shown card changing image (a hostile turned over by a click): the enlarged copy follows.
    const follow = new MutationObserver(() => { if (shown) show(shown); });

    const bigOf = card => new URL(card.dataset.zoom || card.src, document.baseURI).href;
    const hide = () => { if (zoom) zoom.style.display = "none"; shown = null; follow.disconnect(); };
    const place = card => {
        if (!zoom.naturalWidth) return;
        const r = card.getBoundingClientRect();
        const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
        const ratio = zoom.naturalHeight / zoom.naturalWidth;
        const w = Math.min(width * rem, innerWidth - 2 * margin, (innerHeight - 2 * margin) / ratio);
        const h = w * ratio;
        // Beside the card on its right, else on its left, else over it; its top at the card's top.
        let x = r.right + margin;
        if (x + w > innerWidth - margin) x = r.left - margin - w;
        if (x < margin) x = Math.min(Math.max(r.left, margin), innerWidth - margin - w);
        const y = Math.min(Math.max(r.top, margin), innerHeight - margin - h);
        Object.assign(zoom.style, { width: `${w}px`, left: `${x}px`, top: `${y}px`, display: "block" });
    };
    const show = card => {
        if (!zoom) {
            zoom = Object.assign(document.createElement("img"), { className: "card-zoom-view", alt: "" });
            zoom.setAttribute("aria-hidden", "true");
            zoom.addEventListener("load", () => { if (shown) place(shown); });
        }
        const host = document.fullscreenElement || document.body;
        if (zoom.parentNode !== host) host.appendChild(zoom);
        const other = shown !== card;
        if (other) { follow.disconnect(); follow.observe(card, { attributes: true, attributeFilter: ["src", "data-zoom"] }); }
        shown = card;
        const big = bigOf(card);
        if (zoom.src === big) { place(card); return; }
        // Another card: its own image at once (already loaded), enlarged. The same card turned over:
        // its old side. Then the big image, once loaded.
        if (other) zoom.src = card.src;
        if (zoom.complete && zoom.naturalWidth) place(card);     // already there (a load event may not come)
        const loader = new Image();
        loader.onload = () => { if (shown === card && bigOf(card) === big) zoom.src = big; };
        loader.src = big;
    };

    document.addEventListener("pointerover", e => {
        if (e.pointerType !== "mouse") return;
        const card = e.target.closest?.("img.card-zoom");
        if (card) show(card); else if (shown) hide();
    });
    // A drag or a scroll moves the card: hidden until hovered again. Not a click on a card that is a
    // button (a hostile, turned over): it stays, with the new side.
    document.addEventListener("pointerdown", e => { if (!e.target.closest?.("button img.card-zoom")) hide(); }, true);
    document.addEventListener("scroll", hide, true);
    document.addEventListener("fullscreenchange", hide);
})();
