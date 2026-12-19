// TapSync home page. Inside the app, searches and shortcut buttons are sent to TapSync
// through WebView2's postMessage; opened in an ordinary browser, it still works on its own.
(function () {
    "use strict";

    const host = window.chrome && window.chrome.webview;
    const params = new URLSearchParams(location.search);
    const engine = params.get("engine") || "Google";

    document.getElementById("year").textContent = new Date().getFullYear();

    // Shop address comes from TapSync Settings. Only http(s) addresses are used.
    const shop = (() => {
        try {
            const url = new URL(params.get("shop") || "https://localhost:7177/");
            return url.protocol === "https:" || url.protocol === "http:" ? url.href : null;
        } catch { return null; }
    })();
    document.querySelectorAll("a.shop-link").forEach(link => {
        if (shop) link.href = shop; else link.removeAttribute("href");
    });
    const shopHint = document.getElementById("shopHint");
    if (shopHint && host && shop && new URL(shop).hostname === "localhost") {
        shopHint.textContent = "The shop runs on this computer for now. Start it with: dotnet run --project TapSync.Shop";
    }

    if (!host) {
        document.querySelectorAll(".in-app").forEach(el => el.remove());
    }

    const box = document.getElementById("searchBox");
    box.placeholder = `Search ${engine} or type a URL`;
    document.getElementById("searchHint").textContent = host
        ? `Tip: press Ctrl+T for a new tab. You can change the search engine in TapSync Settings.`
        : "";

    document.getElementById("searchForm").addEventListener("submit", e => {
        e.preventDefault();
        const query = box.value.trim();
        if (!query) { box.focus(); return; }

        if (host) {
            host.postMessage({ type: "search", query });
        } else {
            location.href = "https://www.bing.com/search?q=" + encodeURIComponent(query);
        }
    });

    document.querySelectorAll("[data-page]").forEach(button => {
        button.addEventListener("click", () => {
            host && host.postMessage({ type: "open-page", page: button.dataset.page });
        });
    });

    // No autofocus here: TapSync focuses its address bar for new tabs, and a focused box in the
    // page makes the browser scroll down to it when the window is activated.
})();
