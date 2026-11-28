// Closes the mobile menu when the user moves on without choosing a link (#94). The
// open panel lies over the top of the page, so with keyboard focus moved past it, the
// next link (a project page's "All projects") was focused underneath it, out of sight.
//
// NavMenu owns the open state and aria-expanded; this only tells it when to close.
// Blazor's focusout event does not say where focus went, which is the whole question
// here, so the listening is done in JS.

export function closeWhenLeft(toggle, nav, menu) {
    const isOpen = () => toggle.getAttribute('aria-expanded') === 'true';
    const isInside = node => node instanceof Node && (toggle.contains(node) || nav.contains(node));
    const close = () => {
        if (isOpen()) {
            menu.invokeMethodAsync('Close');
        }
    };

    // Tab or Shift+Tab out of the menu, either way. Moving between the toggle and the
    // links keeps it open. With no relatedTarget, focus left the page itself (another
    // window or tab): the menu is left as it was for when the user comes back.
    const onFocusOut = event => {
        if (event.relatedTarget && !isInside(event.relatedTarget)) {
            close();
        }
    };

    // A tap or click anywhere else. pointerdown rather than click: iOS Safari sends no
    // click for a tap on something that is not clickable, such as plain text. It also
    // fires when a finger starts to scroll the page, which closes the menu too, on
    // purpose: the user has moved on to the content, which the open panel would cover
    // at the top, the same reason Tab closes it.
    const onPointerDown = event => {
        if (!isInside(event.target)) {
            close();
        }
    };

    toggle.addEventListener('focusout', onFocusOut);
    nav.addEventListener('focusout', onFocusOut);
    document.addEventListener('pointerdown', onPointerDown);

    // The Router replaces the layout, and this menu with it, when it switches between a
    // page and the not-found page, so each menu removes its own listeners.
    return {
        dispose() {
            toggle.removeEventListener('focusout', onFocusOut);
            nav.removeEventListener('focusout', onFocusOut);
            document.removeEventListener('pointerdown', onPointerDown);
        }
    };
}
