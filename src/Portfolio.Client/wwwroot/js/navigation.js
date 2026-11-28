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
// Blazor does not say how a navigation happened, so this notes the popstate event the
// browser fires for a history step. Blazor handles that same event, and renders and
// calls afterNavigation inside it, before this listener has run (measured; capture did
// not change the order), so afterNavigation decides only once the event is over.
let isHistoryStep = false;
window.addEventListener('popstate', () => {
    isHistoryStep = true;

    // So the browser puts the page back at once rather than gliding there (app.css).
    // Removed once focus is placed, or after a second if no page follows.
    document.documentElement.classList.add('history-step');
    setTimeout(endHistoryStep, 1000);

    // A step between sections of one page (/ and /#contact) renders nothing new, so
    // afterNavigation is not called for it, and it is handled here. For any other step
    // afterNavigation has already been called and queued its own handling first, which
    // clears the flag, so this does nothing.
    setTimeout(() => {
        if (isHistoryStep && currentPage !== null && pageOf(location) === currentPage) {
            isHistoryStep = false;
            afterRestore(() => focusAfterHistoryStep(currentPage, false));
        }
    });
});

function endHistoryStep() {
    document.documentElement.classList.remove('history-step');
}

// The browser restores the scroll position once the page it returned to is laid out,
// which is after the next frame's animation callbacks: two frames on, it is in place.
function afterRestore(callback) {
    requestAnimationFrame(() => requestAnimationFrame(callback));
}

// The link each page was left by, keyed like currentPage, so Back can return focus to
// it. Kept for the visit only: a reload starts again, focus at the top.
const leftBy = new Map();

// componentPreviousPage is the page the calling NavigationFocus last handled, or null.
// It counts only when this module has seen no page: when an earlier import of it failed,
// the component still knows the visit did not start here.
export function afterNavigation(page, fragment, componentPreviousPage) {
    // Not on the first load: there, focus belongs at the top of the document, so the
    // first Tab reaches the skip link and the navigation. A #fragment is still scrolled to.
    const previousPage = currentPage ?? componentPreviousPage ?? null;
    const isNewPage = previousPage !== null && page !== previousPage;
    currentPage = page;

    // After the event that led here, so a popstate has been seen if there was one.
    setTimeout(() => {
        const historyStep = isHistoryStep && previousPage !== null;
        isHistoryStep = false;

        if (historyStep) {
            // The browser restores the scroll position itself; wait for it, then focus
            // what is on screen. Nothing is scrolled here.
            afterRestore(() => focusAfterHistoryStep(page, isNewPage));
        } else {
            showTarget(fragment, isNewPage);
        }
    });
}

// Back on a page left by a link: that link, if it is on screen, so the next Tab moves
// on from where the user was. Otherwise the heading of the section in view.
function focusAfterHistoryStep(page, isNewPage) {
    const href = isNewPage ? leftBy.get(page) : undefined;
    const link = href === undefined
        ? null
        : [...document.querySelectorAll('a[href]')].find(a => a.getAttribute('href') === href && isOnScreen(a));

    focusWithoutScrolling(link ?? headingInView());
    endHistoryStep();
}

// The first heading showing below the sticky header, or else the last one above it:
// the heading of the section being read.
function headingInView() {
    const headings = [...document.querySelectorAll('main h1, main h2, main h3')];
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
    const target = fragment ? document.getElementById(decodeFragment(fragment)) : null;

    if (target) {
        // scroll-behavior and scroll-padding-top in app.css apply: smooth unless the
        // user prefers reduced motion, and stopping below the sticky header.
        target.scrollIntoView();
        focusWithoutScrolling(target.matches('h1, h2, h3') ? target : target.querySelector('h1, h2, h3') ?? target);
    } else if (isNewPage) {
        focusWithoutScrolling(document.querySelector('h1'));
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
// without adding them to the Tab order.
function focusWithoutScrolling(element) {
    if (!element) {
        return;
    }

    if (!element.hasAttribute('tabindex')) {
        element.setAttribute('tabindex', '-1');
    }

    element.focus({ preventScroll: true });
}

// A link to a section of the page already showing - the skip link, or the nav on the
// home page - is handled entirely by Blazor's script: it cancels the click, updates
// the address and scrolls, without telling .NET, so NavigationFocus never hears about
// it. Seen here in the capture phase, before Blazor cancels it, and acted on once
// Blazor has updated the address. Runs once, when NavigationFocus first imports this.
// It also notes the link each page is left by, for Back.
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
    isHistoryStep = false;

    const url = new URL(link.href);
    const samePage = url.origin === location.origin && url.pathname === location.pathname && url.search === location.search;
    if (url.origin === location.origin && !samePage) {
        leftBy.set(pageOf(location), link.getAttribute('href'));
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
