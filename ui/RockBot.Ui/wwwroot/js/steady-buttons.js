// Fork addition (aliasmikesoft/mm-bot). A decision button (approve, reject, answer...) takes a
// click only if, when the press began, the button had stayed in one place for HOLD_MS and nothing
// else on the page had been pressed or changed for as long; and it is still in that place when the
// press ends. The page moves while text streams in, an image loads or a section folds, and a click
// must land on the button the reader saw there, not on one that has just arrived under the pointer.
// The keyboard is not held back: focus does not move with the page.
(function () {
    const HOLD_MS = 700;
    const NOTICE = 'That click was not counted: the page had just moved, been clicked or been returned to. Wait a second, then click again.';
    const NOTICE_MS = 4000;
    const SELECTOR = '.approval-actions button, [data-steady] button';
    const seen = new WeakMap(); // button -> { x, y, w, h, text, since }
    let last = -HOLD_MS;        // when anything on the page was last pressed or changed
    let notice = null;          // the line that says a click was not counted
    let hide = 0;
    let press = null;           // the press under way: { button (null: not a decision button), at, ok }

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

    // A live region of its own, outside what Blazor renders. It floats, so showing it moves nothing.
    function region() {
        if (!notice) {
            notice = document.createElement('div');
            notice.className = 'steady-notice';
            notice.setAttribute('role', 'status');
        }
        if (!notice.isConnected) document.body.appendChild(notice);
        return notice;
    }

    function tell() {
        region().textContent = NOTICE;
        window.clearTimeout(hide);
        hide = window.setTimeout(function () { notice.textContent = ''; }, NOTICE_MS);
    }

    function watch() {
        document.querySelectorAll(SELECTOR).forEach(note);
        window.requestAnimationFrame(watch);
    }

    // The button had stayed put, and the page quiet, for long enough at `time`. This page hears
    // nothing of what is pressed in a page embedded in it, so not straight after using one.
    function settled(button, time) {
        const active = document.activeElement;
        return time - note(button).since >= HOLD_MS && time - last >= HOLD_MS
            && !(active && active.tagName === 'IFRAME');
    }

    // Coming back from another tab or window counts as a press elsewhere.
    function back() { last = Math.max(last, performance.now()); }

    // timeStamp is when the reader acted; a busy page may handle the event much later.
    window.addEventListener('pointerdown', function (e) {
        const button = buttonOf(e);
        press = { button: button, at: button && note(button), ok: button !== null && settled(button, e.timeStamp) };
        last = e.timeStamp;
    }, true);
    window.addEventListener('change', function (e) { last = Math.max(last, e.timeStamp); }, true);
    window.addEventListener('focus', function (e) { if (e.target === window) back(); }, true); // not each field's
    window.addEventListener('visibilitychange', back, true);
    window.addEventListener('keydown', function () { press = null; }, true);
    window.addEventListener('pointercancel', function () { press = null; }, true); // a touch that became a scroll

    // On the window, capturing: before Blazor's own listener. The keyboard's click has detail 0
    // and no press before it. A click with a detail and no press comes from assistive technology
    // (Firefox's accessibility press); it is checked as it arrives.
    window.addEventListener('click', function (e) {
        const button = buttonOf(e);
        const begun = press;
        const quiet = button !== null && settled(button, e.timeStamp);
        press = null;
        last = Math.max(last, e.timeStamp);
        if (!button || (e.detail === 0 && !begun)) return;
        const counts = begun ? begun.ok && begun.button === button && note(button) === begun.at : quiet;
        if (!counts) {
            e.preventDefault();
            e.stopImmediatePropagation();
            tell();
        }
    }, true);

    region(); // there before its first message, or a screen reader may miss it
    window.requestAnimationFrame(watch);
})();
