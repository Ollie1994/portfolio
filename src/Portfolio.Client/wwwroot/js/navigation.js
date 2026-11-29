// Scroll and focus after navigation, replacing Blazor's FocusOnNavigate. That focuses
// the <h1> of a new page but does nothing about a #fragment on one: a link from a
// project page to /#contact landed at the top of the home page.
//
// NavigationFocus calls afterNavigation once a new page has rendered. Links within
// the page already showing are handled by the listener at the bottom.

// The page last shown: its address without the #fragment. Kept here, for the whole
// visit, rather than in NavigationFocus. The Router builds a new layout, and with it a
// new NavigationFocus, when it switches between a page and the not-found page, and the
// new component took that for the first load: focus was left on the page body going to
// or from "Page not found", including its "Back to the start" link.
let currentPage = null;

// Back and Forward (#97). The browser puts the page back where the user left it, so
// moving focus to the top <h1>, as for a new page, left focus far above what was on
// screen: a screen reader read the hero, and the next Tab jumped the view back up.
//
// Blazor does not say how a navigation happened, so this notes the popstate event the
// browser fires for a history step. Measured in Chrome: Blazor handles that same event,
// rendering and calling afterNavigation inside it, before this listener runs (capture
// did not change the order); and a step between sections of one page (/ and /#contact)
// made it render nothing, so afterNavigation was not called at all. So both the event
// and afterNavigation queue settle(), which runs once the event is over and handles
// whatever has arrived. Whichever is queued first does it all; the other finds nothing.
let stepPending = false;
let instantScrollTimer = 0;
// The address the last history step was handled for, so that if afterNavigation ever
// arrived after its step was handled, it does not scroll and move focus a second time.
let stepHandledFor = null;
let navigationPending = null;

window.addEventListener('popstate', () => {
    stepPending = true;

    // So the browser puts the page back at once rather than gliding there.
    startInstantScroll();

    setTimeout(settle);
});

// componentPreviousPage is the page the calling NavigationFocus last handled, or null.
// It counts only when this module has seen no page: when an earlier import of it failed,
// the component still knows the visit did not start here.
export function afterNavigation(page, fragment, componentPreviousPage) {
    // Not on the first load: there, focus belongs at the top of the document, so the
    // first Tab reaches the skip link and the navigation. A #fragment is still scrolled to.
    const previousPage = currentPage ?? componentPreviousPage ?? null;
    const isNewPage = previousPage !== null && page !== previousPage;
    currentPage = page;

    navigationPending = { fragment, isNewPage, firstLoad: previousPage === null };
    setTimeout(settle);
}

function settle() {
    const navigation = navigationPending;
    navigationPending = null;

    if (stepPending && currentPage !== null && !navigation?.firstLoad) {
        stepPending = false;
        stepHandledFor = location.href;

        // No navigation with it: a step within one page.
        const isNewPage = navigation?.isNewPage ?? false;
        const entry = historyEntry();

        // The browser restores the scroll position itself; wait for it, then focus
        // what is on screen. Nothing is scrolled here.
        afterRestore(() => focusAfterHistoryStep(entry, isNewPage));
    } else if (navigation !== null && location.href !== stepHandledFor) {
        // The new page is drawn and at its top; a #fragment on it glides into view as
        // links within a page do.
        endInstantScroll();
        showTarget(navigation.fragment, navigation.isNewPage);
    }
}

// app.css's html.instant-scroll turns smooth scrolling off. Smooth scrolling is for links
// within a page; applied to the browser's restore on Back and Forward, it glided there and
// focus was placed before it arrived (#97), and applied to Blazor's move to the top of a
// new page, every link to another page glided up from wherever the old one was (#111).
// Set for both, and removed once the page is in place, or after a second if no page
// follows. A second navigation replaces the first one's timer, which would end it early.
function startInstantScroll() {
    document.documentElement.classList.add('instant-scroll');
    // Read back at once, so the browser applies the class now. Blazor scrolls to the top
    // of the new page in the same task as the click, and Chrome's scrollTo then used the
    // style from before the class, still smooth (measured; Back was unaffected because
    // the browser's restore comes a frame later).
    getComputedStyle(document.documentElement).scrollBehavior;
    clearTimeout(instantScrollTimer);
    instantScrollTimer = setTimeout(endInstantScroll, 1000);
}

function endInstantScroll() {
    clearTimeout(instantScrollTimer);
    document.documentElement.classList.remove('instant-scroll');
}

// Waits for the browser's scroll restore to finish. In Chrome it lands in the layout
// after the next frame's animation callbacks; other engines may take longer, so this
// waits until the position has held for two frames, giving up after about half a
// second.
function afterRestore(callback) {
    let frames = 0;
    let steadyFrames = 0;
    let lastY = -1;

    const check = () => {
        frames++;
        steadyFrames = window.scrollY === lastY ? steadyFrames + 1 : 0;
        lastY = window.scrollY;

        if (steadyFrames >= 2 || frames >= 30) {
            callback();
        } else {
            requestAnimationFrame(check);
        }
    };

    requestAnimationFrame(check);
}

// The link each history entry was left by, so Back to it can return focus there. Kept
// for the visit only: a reload starts again, focus at the top.
const leftBy = new Map();

// One key per history entry, not per page: a page visited twice was left by different
// links. Blazor numbers its entries in history.state._index (seen in .NET 8; not a
// public contract), so the page address alone is the fallback if that ever goes.
function historyEntry() {
    return `${pageOf(location)} ${history.state?._index ?? ''}`;
}

// Back on an entry left by a link: that link, if it is on screen, so the next Tab moves
// on from where the user was. Otherwise the first heading on screen.
function focusAfterHistoryStep(entry, isNewPage) {
    const href = isNewPage ? leftBy.get(entry) : undefined;
    const link = href === undefined
        ? null
        : [...document.querySelectorAll('a[href]')].find(a => a.getAttribute('href') === href && isOnScreen(a));

    focusWithoutScrolling(link ?? headingInView());
    endInstantScroll();
}

// The first heading showing below the sticky header, in #app (see showTarget); with
// none showing, the last one above it. Not the heading of the section the top of the
// screen is in when that heading has scrolled out of view: focus has to be somewhere
// the user can see, even if links above the first visible heading are then behind it in
// the Tab order.
function headingInView() {
    const headings = [...document.querySelectorAll('#app main h1, #app main h2, #app main h3')];
    return headings.find(isOnScreen)
        ?? headings.filter(h => h.getBoundingClientRect().bottom <= headerBottom()).at(-1)
        ?? headings[0]
        ?? null;
}

function isOnScreen(element) {
    const box = element.getBoundingClientRect();
    return box.bottom > headerBottom() && box.top < window.innerHeight;
}

function headerBottom() {
    return document.querySelector('.site-header')?.getBoundingClientRect().bottom ?? 0;
}

function pageOf(address) {
    return address.origin + address.pathname + address.search;
}

function showTarget(fragment, isNewPage) {
    // Within #app, where Blazor renders: index.html's fallback (#120) is outside it,
    // hidden, with a heading of its own.
    const found = fragment ? document.getElementById(decodeFragment(fragment)) : null;
    const target = found?.closest('#app') ? found : null;

    if (target) {
        // scroll-behavior and scroll-padding-top in app.css apply: smooth unless the
        // user prefers reduced motion, and stopping below the sticky header.
        target.scrollIntoView();
        focusWithoutScrolling(target.matches('h1, h2, h3') ? target : target.querySelector('h1, h2, h3') ?? target);
    } else if (isNewPage) {
        focusWithoutScrolling(document.querySelector('#app h1'));
    }
}

// The address can hold anything, and a malformed escape such as #%FF makes
// decodeURIComponent throw. Such a fragment matches no id either way.
function decodeFragment(fragment) {
    try {
        return decodeURIComponent(fragment);
    } catch {
        return fragment;
    }
}

// Moving focus is what makes the next Tab continue from here rather than from the
// link that was used, and what tells a screen reader where the user has landed.
// Headings and sections are not focusable; tabindex -1 lets a script focus them
// without adding them to the Tab order. Never on something focusable already: on a
// link it would take the link out of the Tab order, for as long as it is on the page.
function focusWithoutScrolling(element) {
    if (!element) {
        return;
    }

    if (!element.matches('a[href], button, input, select, textarea, [tabindex]')) {
        element.setAttribute('tabindex', '-1');
    }

    element.focus({ preventScroll: true });
}

// A link to a section of the page already showing - the skip link, or the nav on the
// home page - is handled entirely by Blazor's script: it cancels the click, updates
// the address and scrolls, without telling .NET, so NavigationFocus never hears about
// it. Seen here in the capture phase, before Blazor cancels it, and acted on once
// Blazor has updated the address. Runs once, when NavigationFocus first imports this.
// It also notes the link each history entry is left by, for Back.
document.addEventListener('click', event => {
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
        return;
    }

    // Blazor leaves these to the browser too: they open elsewhere or download.
    const target = link.getAttribute('target');
    if ((target && target !== '_self') || link.hasAttribute('download')) {
        return;
    }

    // A click starts a navigation of its own, never a history step, whatever popstate
    // came before without a page following it.
    stepPending = false;
    stepHandledFor = null;

    const url = new URL(link.href);
    const samePage = url.origin === location.origin && url.pathname === location.pathname && url.search === location.search;
    if (url.origin === location.origin && !samePage) {
        leftBy.set(historyEntry(), link.getAttribute('href'));
        startInstantScroll();
    }

    if (!url.hash || !samePage) {
        return;
    }

    setTimeout(() => {
        if (location.hash === url.hash) {
            showTarget(url.hash.slice(1), false);
        }
    });
}, true);
