// Fork addition (aliasmikesoft/mm-bot). A decision button (approve, reject, answer, remove...)
// ignores a pointer click until it has stayed in one place for HOLD_MS. The page moves while text
// streams in, an image loads or a section folds, and a click must land on the button the reader
// saw there, not on one that has just arrived under the pointer. The keyboard is not held back:
// focus does not move with the page.
(function () {
    const HOLD_MS = 700;
    const SELECTOR = '.approval-actions button';
    const seen = new WeakMap(); // button -> { x, y, w, h, text, since }

    // Notes where a button is; `since` is when it was first seen as it is now.
    function note(button, now) {
        const r = button.getBoundingClientRect();
        const text = button.textContent;
        const last = seen.get(button);
        if (last && last.x === r.x && last.y === r.y && last.w === r.width && last.h === r.height && last.text === text)
            return last;
        const current = { x: r.x, y: r.y, w: r.width, h: r.height, text: text, since: now };
        seen.set(button, current);
        return current;
    }

    function watch() {
        const now = performance.now();
        document.querySelectorAll(SELECTOR).forEach(function (b) { note(b, now); });
        window.requestAnimationFrame(watch);
    }

    // On the window, capturing: before Blazor's own listener. A keyboard click has detail 0.
    window.addEventListener('click', function (e) {
        const button = e.target && e.target.closest ? e.target.closest(SELECTOR) : null;
        if (!button || e.detail === 0) return;
        const now = performance.now();
        if (now - note(button, now).since < HOLD_MS) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }, true);

    window.requestAnimationFrame(watch);
})();
