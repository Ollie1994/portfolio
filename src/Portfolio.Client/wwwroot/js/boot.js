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

    const showFallback = () => {
        const fallback = document.getElementById('fallback');
        if (!fallback || !fallback.hidden) {
            return;
        }

        document.getElementById('app')?.setAttribute('hidden', '');

        // <base href="/"> resolves the link's empty href to the home page.
        const reload = fallback.querySelector('.fallback-reload');
        if (reload) {
            reload.href = location.href;
        }

        fallback.hidden = false;

        // So a screen reader starts reading here, rather than the page staying silent.
        fallback.querySelector('h1')?.focus();
    };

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
    });
})();
