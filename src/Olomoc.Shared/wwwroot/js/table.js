// Table of an online game (TablePanel): an SVG in millimetres. The browser handles the gestures
// alone (smooth), .NET only hears of their result:
// - drag a movable piece ([data-piece][data-movable]): it follows the pointer, then
//   Dropped(id, x, y, rotation); a press without moving: Selected(id). Held, one without a round base
//   (terrain, template) turns with the wheel: 5° a notch (Shift: 15°), dropped turned even unmoved;
// - movement templates ([data-capsule]: a capsule of length × width): drag the handle of the selected
//   one ([data-handle], front or back, in a [data-handles-for] group above the bases) to rotate it. A magnetic template ([data-magnet]) dropped near a base
//   ([data-radius]) comes to touch it; a base dropped near a magnetic template comes to touch it;
//   shown while dragging;
// - a miniature's base or a template ([data-blocked]) never goes over an objective, nor a miniature
//   over another ([data-obstacle]), a template ([data-capsule]) or solid terrain ([data-outline]):
//   it slides around them, touching them; these and the objectives ([data-kept]) stay whole on the
//   mat, its edges stopping them (the same geometry as TableGeometry, for the other ways to put down);
//   while a piece moves or turns, the svg has the class tb-moving (the lines of sight, computed by
//   .NET from the positions, are hidden until the drop);
// - press on the board: Clicked(x, y) (placing a piece, deselecting); with the ruler, the distance
//   from the press to the pointer is drawn until the next press;
// - drag on the board (no ruler): pan; Ctrl+wheel (a touchpad's pinch too) or zoom(): zoom; the wheel
//   alone scrolls the page (not during a gesture). The viewBox belongs to this script;
// - keys 0 to 9 (top row): AuraKey(n), the ranges of the selected piece; Ctrl+C/X/V, Delete,
//   arrows (Ctrl: turn): Key(name, ctrl, shift).
window.olomocTable = {
    _tables: new Map(),

    /** Within this distance (mm, between the edges), a base and a magnetic template come to touch. */
    snap: 8,

    attach(svg, dotnet, size, margin) {
        const T = window.olomocTable;
        // Never twice on the same board (each press and key would be heard twice): the last one only.
        if (svg.dataset.table) T.detach(svg.dataset.table);
        const t = {
            svg, dotnet, ruler: false, drag: null, turn: null, pan: null, measure: null,
            size, view: { x: 0, y: 0, w: size, h: size },
            limits: { min: 40, max: size + 2 * margin, from: -margin, to: size + margin },
        };
        const point = e => {
            const p = svg.createSVGPoint();
            p.x = e.clientX; p.y = e.clientY;
            return p.matrixTransform(svg.getScreenCTM().inverse());
        };
        const apply = () => svg.setAttribute("viewBox", `${t.view.x} ${t.view.y} ${t.view.w} ${t.view.h}`);
        const clamp = v => Math.min(t.limits.to, Math.max(t.limits.from, v));
        const round = v => Math.round(v * 10) / 10;
        t.apply = apply;
        t.point = point;

        t.down = e => {
            t.obstacles = null;                         // the other pieces, read again for this gesture (_clear)
            if (e.button !== undefined && e.button !== 0) return;
            if (e.target.closest("[data-control]")) return;       // a control on a piece: its own click
            const p = point(e);
            t.notches = 0;                                      // the wheel's steps, counted again for each piece held
            const handle = !t.ruler && e.target.closest("[data-handle]");
            const handles = handle && handle.closest("[data-handles-for]");
            const turned = handles && svg.querySelector(`[data-piece="${handles.getAttribute("data-handles-for")}"]`);
            const piece = e.target.closest("[data-piece]");
            if (turned) {
                // The handles are drawn above the bases (never hidden by them), turned with the template.
                const [x, y] = T._at(turned);
                t.turn = { piece: turned, handles, id: +turned.getAttribute("data-piece"), x, y, cx: x, cy: y,
                    back: handle.getAttribute("data-handle") === "back", rotate: +(turned.getAttribute("data-rotate") || 0) };
                svg.setPointerCapture(e.pointerId);
                e.preventDefault();
                return;
            }
            if (piece && !t.ruler) {
                const movable = piece.hasAttribute("data-movable");
                const [x, y] = T._at(piece);
                t.drag = { piece, id: +piece.getAttribute("data-piece"), dx: x - p.x, dy: y - p.y, x, y, px: x, py: y, moved: false, movable,
                    rotate: +(piece.getAttribute("data-rotate") || 0), start: { x: e.clientX, y: e.clientY } };
                svg.setPointerCapture(e.pointerId);
                e.preventDefault();
                return;
            }
            if (t.ruler) {
                // From a miniature: from its centre, the distance counted from the edge of its base.
                const base = piece && piece.hasAttribute("data-radius") ? piece : null;
                const [cx, cy] = base ? T._at(base) : [p.x, p.y];
                t.measure = { x: cx, y: cy, from: piece ? +piece.getAttribute("data-piece") : null, r: base ? +base.getAttribute("data-radius") : 0 };
                T._ruler(t, p, e);
                svg.setPointerCapture(e.pointerId);
                e.preventDefault();
                return;
            }
            t.pan = { x: e.clientX, y: e.clientY, view: { ...t.view }, moved: false, p };
            svg.setPointerCapture(e.pointerId);
        };
        t.move = e => {
            if (t.turn) {
                // Rotation around the centre, towards the pointer (the handle is at the front); a magnetic
                // template stays against the base it touches.
                const p = point(e), r = t.turn;
                svg.classList.add("tb-moving");
                r.rotate = Math.round(Math.atan2(p.x - r.cx, -(p.y - r.cy)) * 180 / Math.PI) + (r.back ? 180 : 0);
                [r.x, r.y] = T._clear(t, r.piece, ...T._snapTemplate(t, r.piece, r.cx, r.cy, r.rotate), r.rotate);
                const transform = `translate(${r.x} ${r.y}) rotate(${r.rotate})`;
                r.piece.setAttribute("transform", transform);
                r.handles.setAttribute("transform", transform);
            } else if (t.drag) {
                const d = t.drag;
                if (Math.hypot(e.clientX - d.start.x, e.clientY - d.start.y) > 4) d.moved = true;
                if (!d.moved || !d.movable) return;
                svg.classList.add("tb-moving");
                const p = point(e);
                let x = clamp(p.x + d.dx), y = clamp(p.y + d.dy);
                d.px = x; d.py = y;                     // before the magnet: turned by the wheel, it snaps again
                if (d.piece.hasAttribute("data-radius")) [x, y] = T._snapBase(t, d.piece, x, y, +d.piece.getAttribute("data-radius"));
                else if (d.piece.hasAttribute("data-magnet")) [x, y] = T._snapTemplate(t, d.piece, x, y, d.rotate);
                [x, y] = T._clear(t, d.piece, x, y, d.rotate);
                d.x = x; d.y = y;
                d.piece.setAttribute("transform", `translate(${x} ${y}) rotate(${d.rotate})`);
            } else if (t.measure) {
                T._ruler(t, point(e), e);
            } else if (t.pan) {
                const rect = svg.getBoundingClientRect();
                const k = t.view.w / rect.width;
                const dx = (e.clientX - t.pan.x) * k, dy = (e.clientY - t.pan.y) * k;
                if (Math.hypot(e.clientX - t.pan.x, e.clientY - t.pan.y) > 4) t.pan.moved = true;
                t.view.x = t.pan.view.x - dx;
                t.view.y = t.pan.view.y - dy;
                apply();
            }
        };
        t.up = e => {
            svg.classList.remove("tb-moving");
            if (t.turn) {
                const r = t.turn;
                t.turn = null;
                dotnet.invokeMethodAsync("Dropped", r.id, round(r.x), round(r.y), ((r.rotate % 360) + 360) % 360);
            } else if (t.drag) {
                const d = t.drag;
                t.drag = null;
                if ((d.moved || d.turned) && d.movable)
                    dotnet.invokeMethodAsync("Dropped", d.id, round(d.x), round(d.y), d.turned ? ((d.rotate % 360) + 360) % 360 : null);
                else dotnet.invokeMethodAsync("Selected", d.id);
            } else if (t.measure) {
                const m = t.measure;
                t.measure = null;
                const live = svg.querySelector(".tb-ruler-live");
                if (live) live.style.display = "none";
                const p = point(e);
                const target = document.elementsFromPoint(e.clientX, e.clientY).map(el => el.closest && el.closest("[data-piece]")).find(el => el);
                dotnet.invokeMethodAsync("Measured", m.from, target ? +target.getAttribute("data-piece") : null,
                    m.x, m.y, p.x, p.y);
            } else if (t.pan) {
                const pan = t.pan;
                t.pan = null;
                if (!pan.moved) dotnet.invokeMethodAsync("Clicked", round(pan.p.x), round(pan.p.y));
            }
        };
        // In px (a line: about 33 px, a notch: 100 px), Shift+wheel giving a horizontal one on some systems.
        const delta = e => (e.deltaY || e.deltaX) * (e.deltaMode === 1 ? 33 : e.deltaMode === 2 ? 800 : 1);
        t.notches = 0;
        t.wheel = e => {
            const d = t.drag;
            if (d && d.movable && !d.piece.hasAttribute("data-radius")) {
                // A held terrain or template: a step a notch (a touchpad: once its 100 px are reached).
                e.preventDefault();
                t.notches += delta(e) / 100;
                const steps = Math.trunc(t.notches);
                if (!steps) return;
                t.notches -= steps;
                d.rotate += steps * (e.shiftKey ? 15 : 5);
                d.turned = true;
                [d.x, d.y] = T._clear(t, d.piece, ...(d.piece.hasAttribute("data-magnet") ? T._snapTemplate(t, d.piece, d.px, d.py, d.rotate) : [d.px, d.py]), d.rotate);
                d.piece.setAttribute("transform", `translate(${d.x} ${d.y}) rotate(${d.rotate})`);
            } else if (e.ctrlKey || e.metaKey) {
                // Zoom, rather than the page's: a notch about 15 %; a touchpad's pinch by its small steps.
                e.preventDefault();
                T._zoom(t, Math.exp(delta(e) * 0.0016), point(e));
            } else if (t.drag || t.turn || t.pan || t.measure) {
                e.preventDefault();                     // a gesture in progress: the page stays
            }
        };
        svg.addEventListener("pointerdown", t.down);
        svg.addEventListener("pointermove", t.move);
        svg.addEventListener("pointerup", t.up);
        svg.addEventListener("pointercancel", t.up);
        svg.addEventListener("wheel", t.wheel, { passive: false });
        // Keys 0 to 9 of the top row (whatever the layout: AZERTY gives &é"… without Shift), outside the
        // text fields: ranges of the selected piece.
        // Then Ctrl+C, X, V (copy, cut, paste), Delete and Backspace, arrows (Ctrl: turn): Key(name, ctrl,
        // shift). The browser's own action (scroll, copy) is kept when no piece is selected.
        t.key = e => {
            const el = document.activeElement;
            if (el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName))) return;
            const ctrl = e.ctrlKey || e.metaKey;
            const selected = !!svg.querySelector(".tb-piece.selected");
            const digit = /^Digit([0-9])$/.exec(e.code);
            if (digit && !ctrl && !e.altKey) {
                e.preventDefault();
                dotnet.invokeMethodAsync("AuraKey", +digit[1]);
                return;
            }
            if (e.altKey) return;
            const letter = ctrl && /^[cxv]$/i.exec(e.key);
            const name = letter ? letter[0].toLowerCase() : /^(Delete|Backspace|Arrow(Left|Right|Up|Down))$/.test(e.key) ? e.key : null;
            if (!name || (!selected && name !== "v") || (name === "v" && !ctrl)) return;
            e.preventDefault();
            dotnet.invokeMethodAsync("Key", name, ctrl, e.shiftKey);
        };
        document.addEventListener("keydown", t.key);
        apply();
        const id = Math.random().toString(36).slice(2);
        T._tables.set(id, t);
        svg.dataset.table = id;
        return id;
    },

    detach(id) {
        const t = window.olomocTable._tables.get(id);
        if (!t) return;
        if (t.svg.dataset.table === id) delete t.svg.dataset.table;
        t.svg.removeEventListener("pointerdown", t.down);
        t.svg.removeEventListener("pointermove", t.move);
        t.svg.removeEventListener("pointerup", t.up);
        t.svg.removeEventListener("pointercancel", t.up);
        t.svg.removeEventListener("wheel", t.wheel);
        document.removeEventListener("keydown", t.key);
        window.olomocTable._tables.delete(id);
    },

    // The table panel in full screen, or back (Esc too).
    async fullscreen(el) {
        try {
            if (document.fullscreenElement) await document.exitFullscreen();
            else await el.requestFullscreen();
        } catch { /* refused by the browser: nothing */ }
    },

    setRuler(id, on) {
        const t = window.olomocTable._tables.get(id);
        if (t) t.ruler = on;
    },

    // factor < 1: closer; 0: back to the whole board, filling the view (the margin around it: zoom out).
    zoom(id, factor) {
        const t = window.olomocTable._tables.get(id);
        if (!t) return;
        if (factor === 0) {
            t.view = { x: 0, y: 0, w: t.size, h: t.size };
            t.apply();
            return;
        }
        window.olomocTable._zoom(t, factor, { x: t.view.x + t.view.w / 2, y: t.view.y + t.view.h / 2 });
    },

    _zoom(t, factor, at) {
        const w = Math.min(t.limits.max, Math.max(t.limits.min, t.view.w * factor));
        const k = w / t.view.w;
        t.view = { x: at.x - (at.x - t.view.x) * k, y: at.y - (at.y - t.view.y) * k, w, h: w };
        t.apply();
    },

    // ---- Geometry of the movement templates ----

    _at: el => (el.getAttribute("data-at") || "0 0").split(" ").map(Number),

    // A template as a capsule: the segment A–B and the radius R around it (rotation 0: lengthwise, up).
    _capsule(el, x, y, rotate) {
        const [length, width] = el.getAttribute("data-capsule").split(" ").map(Number);
        const half = Math.max(0, (length - width) / 2), a = rotate * Math.PI / 180;
        const dx = Math.sin(a) * half, dy = -Math.cos(a) * half;
        return { ax: x + dx, ay: y + dy, bx: x - dx, by: y - dy, R: width / 2 };
    },

    // Point of the segment A–B closest to (px, py).
    _closest(c, px, py) {
        const vx = c.bx - c.ax, vy = c.by - c.ay, l2 = vx * vx + vy * vy;
        const s = l2 > 0 ? Math.max(0, Math.min(1, ((px - c.ax) * vx + (py - c.ay) * vy) / l2)) : 0;
        return { x: c.ax + s * vx, y: c.ay + s * vy };
    },

    // Unit vector from q to p (p on q: across the segment).
    _unit(c, q, px, py) {
        const ux = px - q.x, uy = py - q.y, d = Math.hypot(ux, uy);
        if (d > 1e-6) return { x: ux / d, y: uy / d, d };
        const vx = c.bx - c.ax, vy = c.by - c.ay, l = Math.hypot(vx, vy);
        return l > 1e-6 ? { x: -vy / l, y: vx / l, d: 0 } : { x: 0, y: -1, d: 0 };
    },

    // A base (centre x, y, radius r) near a magnetic template: the position where it touches the
    // nearest one (gap between the edges under `snap`, overlaps included), or where it is.
    _snapBase(t, self, x, y, r) {
        const T = window.olomocTable;
        let best = null;
        for (const el of t.svg.querySelectorAll("[data-magnet]")) {
            if (el === self) continue;
            const [cx, cy] = T._at(el);
            const c = T._capsule(el, cx, cy, +(el.getAttribute("data-rotate") || 0));
            const q = T._closest(c, x, y), u = T._unit(c, q, x, y);
            const gap = u.d - c.R - r;
            if (gap < T.snap && (!best || Math.abs(gap) < best.gap))
                best = { gap: Math.abs(gap), x: q.x + u.x * (c.R + r), y: q.y + u.y * (c.R + r) };
        }
        return best ? [best.x, best.y] : [x, y];
    },

    // A magnetic template at (x, y, rotate): moved without turning so that its point closest to the
    // nearest base touches it (under `snap`), or where it is. Not magnetic: where it is.
    _snapTemplate(t, self, x, y, rotate) {
        const T = window.olomocTable;
        if (!self.hasAttribute("data-magnet")) return [x, y];
        const c = T._capsule(self, x, y, rotate);
        let best = null;
        for (const el of t.svg.querySelectorAll("[data-radius]")) {
            const [bx, by] = T._at(el), r = +el.getAttribute("data-radius");
            const q = T._closest(c, bx, by), u = T._unit(c, q, bx, by);
            const gap = u.d - c.R - r;
            if (gap < T.snap && (!best || Math.abs(gap) < best.gap)) best = { gap: Math.abs(gap), x: x + u.x * gap, y: y + u.y * gap };
        }
        return best ? [best.x, best.y] : [x, y];
    },

    // A miniature's base or a template ([data-blocked]) at (x, y, rotate): where it is, or, over
    // obstacles, moved without turning to touch them: objectives ([data-obstacle=objective]) for both,
    // other miniatures ([data-obstacle=miniature]: cogs, hostiles) for a miniature. A base: the closest
    // place touching one (pushed out from its centre; right on it: up) or two (wedged between them),
    // overlapping none; a template: pushed out of each in turn. Kept whole on the mat ([data-kept]: these
    // and the objectives), its edges stopping them as the obstacles do. As TableGeometry.ClearBase /
    // ClearCapsule / OnMat.
    _clear(t, self, x, y, rotate) {
        const T = window.olomocTable, tolerance = 0.1, size = t.size, kept = self.hasAttribute("data-kept");
        const onMat = (v, r) => Math.min(Math.max(r, size - r), Math.max(r, v));
        if (!self.hasAttribute("data-blocked")) {
            if (!kept) return [x, y];
            const r = +self.getAttribute("data-radius");      // an objective
            return [onMat(x, r), onMat(y, r)];
        }
        // The other pieces do not move during a gesture: read once (t.obstacles, reset at pointerdown).
        if (!t.obstacles || t.obstacles.self !== self) t.obstacles = T._obstacles(t, self);
        const { obstacles, groups } = t.obstacles;
        if (groups) {
            const r = +self.getAttribute("data-radius");
            const free = ([px, py]) => groups.every(g => T._free(g, px, py, tolerance))
                && (!kept || px >= r - tolerance && py >= r - tolerance && px <= size - r + tolerance && py <= size - r + tolerance);
            if (free([x, y])) return [x, y];
            // The places touching one (the closest, on either side), or two (where their outlines
            // cross): among the obstacles near the base only.
            const near = groups.flatMap(g => g.shapes).filter(s => T._distance(s, x, y) <= s.R + 2 * r + 10);
            const candidates = near.flatMap(s => {
                const q = T._closest(s, x, y), d = Math.hypot(x - q.x, y - q.y), l = Math.hypot(s.bx - s.ax, s.by - s.ay);
                const [ux, uy] = d > 1e-6 ? [(x - q.x) / d, (y - q.y) / d] : l > 1e-6 ? [-(s.by - s.ay) / l, (s.bx - s.ax) / l] : [0, -1];
                return [[q.x + ux * s.R, q.y + uy * s.R], [q.x - ux * s.R, q.y - uy * s.R]];
            });
            for (let i = 0; i < near.length; i++)
                for (let j = i + 1; j < near.length; j++)
                    for (const a of T._outline(near[i]))
                        for (const b of T._outline(near[j]))
                            candidates.push(...T._cross(a, b));
            if (kept) {
                // Off the mat: brought back onto it; against an edge and an obstacle: touching both.
                candidates.push([onMat(x, r), onMat(y, r)]);
                const low = r, high = size - r;
                const edges = [{ x1: low, y1: low, x2: high, y2: low }, { x1: high, y1: low, x2: high, y2: high },
                    { x1: low, y1: high, x2: high, y2: high }, { x1: low, y1: low, x2: low, y2: high }];
                for (const s of near)
                    for (const a of T._outline(s))
                        for (const edge of edges) candidates.push(...T._cross(a, edge));
            }
            const best = candidates.filter(free).sort((a, b) => Math.hypot(a[0] - x, a[1] - y) - Math.hypot(b[0] - x, b[1] - y))[0];
            if (best) return best;
            // Hemmed in: the closest free place on rings around it (a millimetre apart).
            for (let ring = 1; ring <= 120; ring++) {
                const steps = Math.ceil(2 * Math.PI * ring / 1.5);
                for (let k = 0; k < steps; k++) {
                    const angle = 2 * Math.PI * k / steps, p = [x + ring * Math.sin(angle), y - ring * Math.cos(angle)];
                    if (free(p)) return p;
                }
            }
            return [x, y];
        }
        for (let pass = 0; pass < 8; pass++) {
            let moved = false;
            for (const o of obstacles) {
                const c = T._capsule(self, x, y, rotate), q = T._closest(c, o.x, o.y);
                const vx = c.bx - c.ax, vy = c.by - c.ay, l = Math.hypot(vx, vy);
                const d = Math.hypot(o.x - q.x, o.y - q.y), gap = d - c.R - o.r;
                if (gap >= -tolerance) continue;
                const [ux, uy] = d > 1e-6 ? [(o.x - q.x) / d, (o.y - q.y) / d] : l > 1e-6 ? [-vy / l, vx / l] : [0, 1];
                x += ux * gap; y += uy * gap;
                moved = true;
            }
            if (kept) {
                // Its ends' circles within the edges.
                const c = T._capsule(self, x, y, rotate);
                const rx = Math.abs(c.ax - x) + c.R, ry = Math.abs(c.ay - y) + c.R;
                const kx = onMat(x, rx), ky = onMat(y, ry);
                if (Math.abs(kx - x) > tolerance / 2 || Math.abs(ky - y) > tolerance / 2) moved = true;
                x = kx; y = ky;
            }
            if (!moved) break;
        }
        return [x, y];
    },

    // What a piece may not overlap: the objectives (and, for a miniature, the other miniatures) as
    // discs; for a miniature, also as groups: the objectives and the other miniatures, the templates
    // ([data-capsule]) and the solid terrain ([data-outline]: one shape per side, and its inside), each
    // one widened by its radius: the points within R of a segment A–B (A = B: a disc). Grouped per
    // obstacle, in a circle (skipped at once when far).
    _obstacles(t, self) {
        const T = window.olomocTable, miniature = self.hasAttribute("data-radius");
        const obstacles = [...t.svg.querySelectorAll(miniature ? "[data-obstacle]" : "[data-obstacle=objective]")].filter(el => el !== self)
            .map(el => { const [ox, oy] = T._at(el); return { x: ox, y: oy, r: +el.getAttribute("data-radius") }; });
        if (!miniature) return { self, obstacles, groups: null };
        const r = +self.getAttribute("data-radius");
        const groups = obstacles.map(o => T._group([{ ax: o.x, ay: o.y, bx: o.x, by: o.y, R: o.r + r }], null));
        for (const el of t.svg.querySelectorAll("[data-capsule]")) {
            const [cx, cy] = T._at(el), c = T._capsule(el, cx, cy, +(el.getAttribute("data-rotate") || 0));
            groups.push(T._group([{ ax: c.ax, ay: c.ay, bx: c.bx, by: c.by, R: c.R + r }], null));
        }
        for (const el of t.svg.querySelectorAll("[data-outline]")) {
            if (el === self) continue;
            const [cx, cy] = T._at(el), a = +(el.getAttribute("data-rotate") || 0) * Math.PI / 180, cos = Math.cos(a), sin = Math.sin(a);
            const p = el.getAttribute("data-outline").split(" ").map(s => s.split(",").map(Number))
                .map(([px, py]) => ({ x: cx + px * cos - py * sin, y: cy + px * sin + py * cos }));
            if (p.length < 3) continue;
            groups.push(T._group(p.map((q, i) => ({ ax: q.x, ay: q.y, bx: p[(i + 1) % p.length].x, by: p[(i + 1) % p.length].y, R: r })), p));
        }
        return { self, obstacles, groups };
    },

    // An obstacle (as TableGeometry.Group): its widened shapes, its polygon (terrain: inside it is not
    // free either), the circle around them.
    _group(shapes, polygon) {
        const xs = shapes.flatMap(s => [s.ax, s.bx]), ys = shapes.flatMap(s => [s.ay, s.by]);
        const cx = (Math.min(...xs) + Math.max(...xs)) / 2, cy = (Math.min(...ys) + Math.max(...ys)) / 2;
        const radius = Math.max(...shapes.flatMap(s => [Math.hypot(s.ax - cx, s.ay - cy), Math.hypot(s.bx - cx, s.by - cy)]))
            + Math.max(...shapes.map(s => s.R));
        return { shapes, polygon, cx, cy, radius };
    },

    _distance(s, px, py) {
        const q = window.olomocTable._closest(s, px, py);
        return Math.hypot(px - q.x, py - q.y);
    },

    _free(g, px, py, tolerance) {
        const T = window.olomocTable;
        if (Math.hypot(px - g.cx, py - g.cy) > g.radius) return true;
        return g.shapes.every(s => T._distance(s, px, py) >= s.R - tolerance) && !(g.polygon && T._inside(g.polygon, px, py));
    },

    // Inside a polygon (a ray to the right crosses its sides an odd number of times).
    _inside(p, x, y) {
        let inside = false;
        for (let i = 0, j = p.length - 1; i < p.length; j = i++)
            if ((p[i].y > y) !== (p[j].y > y) && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x) inside = !inside;
        return inside;
    },

    // The outline of a widened shape: a circle (a disc), or its two end circles and two straight sides
    // (a template). A circle: { x, y, r }; a side: { x1, y1, x2, y2 }.
    _outline(s) {
        const l = Math.hypot(s.bx - s.ax, s.by - s.ay);
        if (l < 1e-6) return [{ x: s.ax, y: s.ay, r: s.R }];
        const nx = -(s.by - s.ay) / l * s.R, ny = (s.bx - s.ax) / l * s.R;
        return [{ x: s.ax, y: s.ay, r: s.R }, { x: s.bx, y: s.by, r: s.R },
            { x1: s.ax + nx, y1: s.ay + ny, x2: s.bx + nx, y2: s.by + ny }, { x1: s.ax - nx, y1: s.ay - ny, x2: s.bx - nx, y2: s.by - ny }];
    },

    // Where two pieces of outline cross (as TableGeometry.Crossings).
    _cross(a, b) {
        if (a.r !== undefined && b.r !== undefined) {
            const d = Math.hypot(b.x - a.x, b.y - a.y);
            if (d < 1e-6 || d > a.r + b.r || d < Math.abs(a.r - b.r)) return [];
            const along = (a.r * a.r - b.r * b.r + d * d) / (2 * d), h = Math.sqrt(Math.max(0, a.r * a.r - along * along));
            const ux = (b.x - a.x) / d, uy = (b.y - a.y) / d, mx = a.x + ux * along, my = a.y + uy * along;
            return [[mx - uy * h, my + ux * h], [mx + uy * h, my - ux * h]];
        }
        if (a.r === undefined && b.r !== undefined) [a, b] = [b, a];
        if (a.r !== undefined) {
            // A circle and a side.
            const dx = b.x2 - b.x1, dy = b.y2 - b.y1, fx = b.x1 - a.x, fy = b.y1 - a.y;
            const qa = dx * dx + dy * dy, qb = 2 * (fx * dx + fy * dy), qc = fx * fx + fy * fy - a.r * a.r, delta = qb * qb - 4 * qa * qc;
            if (qa < 1e-12 || delta < 0) return [];
            return [(-qb - Math.sqrt(delta)) / (2 * qa), (-qb + Math.sqrt(delta)) / (2 * qa)]
                .filter(t => t >= 0 && t <= 1).map(t => [b.x1 + t * dx, b.y1 + t * dy]);
        }
        // Two sides.
        const rx = a.x2 - a.x1, ry = a.y2 - a.y1, sx = b.x2 - b.x1, sy = b.y2 - b.y1, cross = rx * sy - ry * sx;
        if (Math.abs(cross) < 1e-9) return [];
        const qx = b.x1 - a.x1, qy = b.y1 - a.y1, t = (qx * sy - qy * sx) / cross, u = (qx * ry - qy * rx) / cross;
        return t >= 0 && t <= 1 && u >= 0 && u <= 1 ? [[a.x1 + t * rx, a.y1 + t * ry]] : [];
    },

    // Line from the press to the pointer, with its length in inches (the exact figures: Measured). As soon
    // as a miniature is involved (start, or under the pointer), from the edge of its base.
    _ruler(t, p, e) {
        const g = t.svg.querySelector(".tb-ruler-live");
        if (!g || !t.measure) return;
        const line = g.querySelector("line"), text = g.querySelector("text");
        line.setAttribute("x1", t.measure.x); line.setAttribute("y1", t.measure.y);
        let end = p, r = 0;
        const target = document.elementsFromPoint(e.clientX, e.clientY).map(el => el.closest && el.closest("[data-radius]")).find(el => el);
        if (target && +target.getAttribute("data-piece") !== t.measure.from) {
            const [x, y] = window.olomocTable._at(target);
            end = { x, y };
            r = +target.getAttribute("data-radius");
        }
        line.setAttribute("x2", end.x); line.setAttribute("y2", end.y);
        text.setAttribute("x", (t.measure.x + end.x) / 2); text.setAttribute("y", (t.measure.y + end.y) / 2 - 4);
        const d = Math.max(0, Math.hypot(end.x - t.measure.x, end.y - t.measure.y) - t.measure.r - r);
        text.textContent = `${(d / 25.4).toFixed(1)}″`;
        g.style.display = "";
    },
};

// Planning cards of the "Hors Bloc" panel ([data-card], drag & drop handled by Blazor): Firefox starts
// a drag only once some data is set.
document.addEventListener("dragstart", e => {
    const card = e.target instanceof Element ? e.target.closest("[data-card]") : null;
    if (card && e.dataTransfer) {
        try { e.dataTransfer.setData("text/plain", card.dataset.card); e.dataTransfer.effectAllowed = "move"; } catch { }
    }
});
