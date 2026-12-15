// Small browser-side helpers for the Blazor components. Everything runs locally inside the app.
(function () {
    'use strict';

    // ---------------- Barcode drawing ----------------
    // Bars are drawn at the canvas's real device-pixel size, each module a whole number of pixels wide,
    // so edges stay sharp (blurry or uneven bars are what makes barcodes hard to scan).

    const barcodes = new WeakMap(); // canvas -> { modules, quietZone, width, height }
    const observed = new Set();     // the canvases being watched for resizes

    const resizeObserver = typeof ResizeObserver === 'function'
        ? new ResizeObserver(entries => {
            for (const entry of entries) {
                const state = barcodes.get(entry.target);
                if (!state) continue;
                // Exact device pixels where the browser reports them (and they agree with the CSS size);
                // otherwise render() measures the CSS size times the pixel ratio.
                const box = entry.devicePixelContentBoxSize && entry.devicePixelContentBoxSize[0];
                const ratio = window.devicePixelRatio || 1;
                if (box && Math.abs(box.inlineSize - entry.contentRect.width * ratio) <= 2) {
                    state.width = box.inlineSize;
                    state.height = box.blockSize;
                } else {
                    state.width = state.height = 0;
                }
                render(entry.target, state);
            }
        })
        : null;

    function drawBarcode(canvas, modules, quietZone) {
        if (!canvas) return;
        dropDetached();
        let state = barcodes.get(canvas);
        if (!state) {
            state = { modules: [], quietZone: 10, width: 0, height: 0 };
            barcodes.set(canvas, state);
            observed.add(canvas);
            if (resizeObserver) {
                try {
                    resizeObserver.observe(canvas, { box: 'device-pixel-content-box' });
                } catch {
                    resizeObserver.observe(canvas);
                }
            }
        }
        state.modules = modules || [];
        state.quietZone = quietZone || 0;
        render(canvas, state);
    }

    function forgetBarcode(canvas) {
        if (!canvas) return;
        barcodes.delete(canvas);
        observed.delete(canvas);
        if (resizeObserver) resizeObserver.unobserve(canvas);
    }

    // A deleted wildcard's canvas leaves the page before its component can say goodbye,
    // so stop watching the ones that are no longer in it.
    function dropDetached() {
        for (const canvas of observed) {
            if (!canvas.isConnected) forgetBarcode(canvas);
        }
    }

    function render(canvas, state) {
        let width = state.width, height = state.height;
        if (!width || !height) {
            const ratio = window.devicePixelRatio || 1;
            const rect = canvas.getBoundingClientRect();
            width = Math.round(rect.width * ratio);
            height = Math.round(rect.height * ratio);
        }
        if (width < 1 || height < 1) return; // not visible yet; the resize observer redraws it later

        if (canvas.width !== width) canvas.width = width;
        if (canvas.height !== height) canvas.height = height;

        const ctx = canvas.getContext('2d');
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.fillStyle = '#ffffff';
        ctx.fillRect(0, 0, width, height);

        const modules = state.modules;
        if (!modules.length) return;

        let barModules = 0;
        for (const m of modules) barModules += m;
        const totalModules = barModules + 2 * state.quietZone;

        // Whole pixels per module when it fits; otherwise squeeze to fit (very long values only).
        let moduleWidth = Math.floor(width / totalModules);
        if (moduleWidth < 1) moduleWidth = width / totalModules;

        let x = Math.floor((width - barModules * moduleWidth) / 2);
        ctx.fillStyle = '#000000';
        for (let i = 0; i < modules.length; i++) {
            const w = modules[i] * moduleWidth;
            if (i % 2 === 0) ctx.fillRect(x, 0, w, height); // even entries are bars, odd are spaces
            x += w;
        }
    }

    // ---------------- Kit number: digits only ----------------
    // Typed or pasted, only 0-9 gets in. A paste that is not a number is ignored entirely.

    function digitsOnly(input) {
        if (!input || input.dataset.digitsOnly) return;
        input.dataset.digitsOnly = '1';

        input.addEventListener('beforeinput', e => {
            if (e.inputType === 'insertText' && e.data && /\D/.test(e.data) && e.cancelable) {
                e.preventDefault();
            }
        });

        input.addEventListener('paste', e => {
            const text = ((e.clipboardData && e.clipboardData.getData('text')) || '').trim();
            e.preventDefault();
            if (!/^\d+$/.test(text)) return;
            input.setRangeText(text, input.selectionStart ?? input.value.length,
                               input.selectionEnd ?? input.value.length, 'end');
            input.dispatchEvent(new Event('input', { bubbles: true }));
        });

        // Last line of defence (e.g. phone keyboards that bypass the events above):
        // strip anything that is not a digit before Blazor sees the value.
        input.addEventListener('input', () => {
            if (!/\D/.test(input.value)) return;
            const caret = input.selectionStart ?? input.value.length;
            const removedBeforeCaret = (input.value.slice(0, caret).match(/\D/g) || []).length;
            input.value = input.value.replace(/\D/g, '');
            const position = Math.max(0, caret - removedBeforeCaret);
            input.setSelectionRange(position, position);
        });
    }

    // ---------------- Wildcard carousel ----------------
    // A horizontally scrolling strip with CSS scroll snapping; this reports the current page to .NET.

    const carousels = new WeakMap(); // element -> state

    function currentPage(el) {
        return el.clientWidth > 0 ? Math.round(el.scrollLeft / el.clientWidth) : 0;
    }

    function initCarousel(el, dotNet) {
        if (!el || carousels.has(el)) return;
        const state = { dotNet, last: currentPage(el), programmatic: false, timer: 0, page: 0 };

        const report = () => {
            const page = currentPage(el);
            state.page = page;
            if (page !== state.last) {
                state.last = page;
                dotNet.invokeMethodAsync('OnCarouselPageChanged', page).catch(() => { });
            }
        };

        state.onScroll = () => {
            if (!state.programmatic) report();
            // Fallback for browsers without 'scrollend'.
            clearTimeout(state.timer);
            state.timer = setTimeout(state.onScrollEnd, 250);
        };
        state.onScrollEnd = () => {
            clearTimeout(state.timer);
            state.programmatic = false;
            report();
        };
        // Keep the same page in view when the window is resized or the phone is rotated.
        state.onResize = () => {
            el.scrollTo({ left: state.page * el.clientWidth, behavior: 'instant' });
        };

        el.addEventListener('scroll', state.onScroll, { passive: true });
        el.addEventListener('scrollend', state.onScrollEnd);
        window.addEventListener('resize', state.onResize);
        carousels.set(el, state);
    }

    function scrollToPage(el, page) {
        if (!el) return;
        const state = carousels.get(el);
        if (state) {
            // Moving several pages at once: don't report the pages passed on the way.
            state.programmatic = true;
            state.last = page;
            state.page = page;
        }
        el.scrollTo({ left: page * el.clientWidth, behavior: 'smooth' });
    }

    function disposeCarousel(el) {
        const state = el && carousels.get(el);
        if (!state) return;
        clearTimeout(state.timer);
        el.removeEventListener('scroll', state.onScroll);
        el.removeEventListener('scrollend', state.onScrollEnd);
        window.removeEventListener('resize', state.onResize);
        carousels.delete(el);
    }

    // ---------------- Misc ----------------

    function focusAndSelect(input) {
        if (!input) return;
        input.focus();
        input.select();
    }

    window.barcodeLoc = {
        drawBarcode,
        forgetBarcode,
        digitsOnly,
        initCarousel,
        scrollToPage,
        disposeCarousel,
        focusAndSelect,
    };
})();
