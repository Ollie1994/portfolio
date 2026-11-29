// Starts Blazor, and shows the fallback in index.html when it cannot start (#120).
// Before, a failed start left the loading ring on screen for good, and Blazor showed
// its error bar for some failures and nothing for the rest (measured).
//
// Three ways a start fails, and how each is caught here (all measured, .NET 8):
//   - WebAssembly is blocked (iOS Lockdown Mode, Edge's strict security mode), or one
//     of the runtime's JavaScript modules fails to load: Blazor throws "Failed to
//     start platform". Blazor.start() cannot report it: it wraps the start in a
//     promise that never settles, so the error surfaces as an unhandled rejection.
//   - A download fails, likeliest on a phone connection. These go through
//     loadBootResource below, which tries each twice more: a dropped connection
//     usually works on the next try. One that still fails shows the fallback itself,
//     because when dotnet.native.wasm failed the start hung with no error at all.
//   - blazor.webassembly.js itself does not load, and there is nothing to start.
//
// The JavaScript modules are not retried: Blazor loads those itself, and takes only an
// address for them. A download that hangs rather than fails is not covered until the
// browser gives up on it.
(() => {
    const attempts = 3;
    const fallback = document.getElementById('fallback');
    const app = document.getElementById('app');

    const showFallback = () => {
        if (!fallback || !fallback.hidden) {
            return;
        }

        app?.setAttribute('hidden', '');
        fallback.hidden = false;

        // So a screen reader starts reading here, rather than the page staying silent.
        fallback.querySelector('h1')?.focus();
    };

    // Reloads the page as it is. Its href, empty in index.html, would go to the home
    // page (<base href="/">), and the current address would not reload one with a
    // #fragment: the browser only scrolls to it (#125 review).
    const reload = fallback?.querySelector('.fallback-reload');
    if (reload) {
        reload.href = location.href;
        reload.addEventListener('click', event => {
            event.preventDefault();
            location.reload();
        });
    }

    // role="alert" is read out reliably when its text changes, less so when a hidden
    // one is shown, which is all Blazor does to the error bar (VoiceOver with Safari is
    // the known gap; #125 review). So the text is put back each time the bar is shown.
    const bar = document.getElementById('blazor-error-ui');
    const barText = bar?.querySelector('.error-text');
    if (bar && barText) {
        const message = barText.textContent;
        new MutationObserver(() => {
            if (bar.style.display === 'block') {
                barText.textContent = '';
                setTimeout(() => { barText.textContent = message; }, 100);
            }
        }).observe(bar, { attributes: true, attributeFilter: ['style'] });
    }

    addEventListener('unhandledrejection', event => {
        const message = String(event.reason?.message ?? event.reason);
        if (message.startsWith('Failed to start platform')) {
            showFallback();
        }
    });

    if (typeof Blazor === 'undefined') {
        showFallback();
        return;
    }

    // As Blazor's own download does it (no-cache, with the file's integrity hash), but
    // tried again after a failure, waiting one second and then two.
    const download = async (uri, integrity) => {
        let last;
        for (let attempt = 1; attempt <= attempts; attempt++) {
            try {
                const response = await fetch(uri, { cache: 'no-cache', integrity });
                if (response.ok) {
                    return response;
                }

                last = response;
            } catch (error) {
                last = error;
            }

            if (attempt < attempts) {
                await new Promise(resolve => setTimeout(resolve, attempt * 1000));
            }
        }

        showFallback();
        if (last instanceof Response) {
            return last;
        }

        throw last;
    };

    Blazor.start({
        loadBootResource: (type, name, defaultUri, integrity) =>
            type === 'dotnetjs' ? defaultUri : download(defaultUri, integrity),
    }).then(() => {
        // A start that succeeded after all, once the fallback showed. Not seen on .NET 8,
        // where a download that gave up is not tried again (measured, #125 review), but
        // the app must never run hidden behind the fallback if a later runtime retries.
        if (fallback && !fallback.hidden) {
            fallback.hidden = true;
            app?.removeAttribute('hidden');
        }
    });
})();
