// Fork addition (aliasmikesoft/mm-bot). A decision button (approve, reject, answer...) takes a
// click only if, when the press began, the button had stayed in one place for HOLD_MS and nothing
// else on the page had been pressed or changed for as long; and it is still in that place when the
// press ends. The page moves while text streams in, an image loads or a section folds, and a click
// must land on the button the reader saw there, not on one that has just arrived under the pointer.
// The keyboard is not held back: focus does not move with the page.
(function () {
    const HOLD_MS = 700;
    const SELECTOR = '.approval-actions button, [data-steady] button';
    const seen = new WeakMap(); // button -> { x, y, w, h, text, since }
    let last = -HOLD_MS;        // when anything on the page was last pressed or changed
    let press = null;           // the press under way on a decision button: { button, ok }

    // Notes where a button is; `since` is when it was first seen as it is now.
    function note(button) {
        const r = button.getBoundingClientRect();
        const text = button.textContent;
        const was = seen.get(button);
        if (was && was.x === r.x && was.y === r.y && was.w === r.width && was.h === r.height && was.text === text)
            return was;
        const is = { x: r.x, y: r.y, w: r.width, h: r.height, text: text, since: performance.now() };
        seen.set(button, is);
        return is;
    }

    function buttonOf(e) {
        return e.target && e.target.closest ? e.target.closest(SELECTOR) : null;
    }

    function watch() {
        document.querySelectorAll(SELECTOR).forEach(note);
        window.requestAnimationFrame(watch);
    }

    // timeStamp is when the reader acted; a busy page may handle the event much later.
    window.addEventListener('pointerdown', function (e) {
        const button = buttonOf(e);
        press = button && {
            button: button,
            at: note(button),
            ok: e.timeStamp - note(button).since >= HOLD_MS && e.timeStamp - last >= HOLD_MS
        };
        last = e.timeStamp;
    }, true);
    window.addEventListener('change', function (e) { last = Math.max(last, e.timeStamp); }, true);
    window.addEventListener('keydown', function () { press = null; }, true);

    // On the window, capturing: before Blazor's own listener. The keyboard's click has detail 0
    // and no press before it.
    window.addEventListener('click', function (e) {
        const button = buttonOf(e);
        const begun = press;
        press = null;
        if (!button || (e.detail === 0 && !begun)) return;
        if (!begun || !begun.ok || begun.button !== button || note(button) !== begun.at) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }, true);

    window.requestAnimationFrame(watch);
})();
