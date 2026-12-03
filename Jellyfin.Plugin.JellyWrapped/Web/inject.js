// Injected into the Jellyfin web client (through the File Transformation plugin):
// adds a "My Wrapped" entry to the side menu and, during the period set by the admin, a banner on the home page.
(function () {
    'use strict';

    // The script can be added by File Transformation and by JavaScript Injector: only run once.
    if (window.__jellyWrappedInjected) {
        return;
    }

    window.__jellyWrappedInjected = true;

    const script = document.currentScript;
    const appRoot = new URL('.', script ? script.src : location.href).href;
    const base = new URL(appRoot).pathname.replace(/\/JellyWrapped\/App\/$/i, '');
    const appUrl = `${base}/JellyWrapped/App/`;

    // Translation function, set once the strings are loaded.
    let t = null;
    // Year announced by the home banner, or null when it is hidden.
    let bannerYear = null;
    // Year announced by the one-time home popup, or null when it is disabled.
    let popupYear = null;

    function currentUserId() {
        try {
            return window.ApiClient?.getCurrentUserId() || null;
        } catch {
            return null;
        }
    }

    function loadTranslations() {
        return new Promise((resolve, reject) => {
            if (window.JellyWrappedI18n) {
                resolve();
                return;
            }

            const tag = document.createElement('script');
            tag.src = `${appRoot}i18n.js`;
            tag.onload = resolve;
            tag.onerror = reject;
            document.head.appendChild(tag);
        }).then(() => window.JellyWrappedI18n.load(currentUserId()));
    }

    function addMenuLink() {
        const container = document.querySelector('.mainDrawer .mainDrawer-scrollContainer');
        if (!container || container.querySelector('.jellywrapped-menu')) {
            return;
        }

        const section = document.createElement('div');
        section.className = 'jellywrapped-menu';
        section.innerHTML = `
            <a is="emby-linkbutton" class="navMenuOption lnkMediaFolder emby-button" href="${appUrl}">
                <span class="material-icons navMenuOptionIcon auto_awesome" aria-hidden="true"></span>
                <span class="navMenuOptionText"></span>
            </a>`;
        section.querySelector('.navMenuOptionText').textContent = t('inject.menu');

        // Right after the "Home" entry when we can find it, else at the top.
        const home = container.querySelector('.lnkMediaFolder[href*="home"]');
        if (home && home.parentElement) {
            home.parentElement.insertBefore(section, home.nextSibling);
        } else {
            container.insertBefore(section, container.firstChild);
        }
    }

    function addHomeBanner() {
        if (!bannerYear) {
            return;
        }

        const bannerKey = `jellywrapped-banner-dismissed-${bannerYear}`;
        try {
            if (localStorage.getItem(bannerKey)) {
                return;
            }
        } catch {
            // Storage unavailable: show the banner anyway.
        }

        const home = document.querySelector('#indexPage:not(.hide) .homeSectionsContainer, .homePage:not(.hide) .sections');
        if (!home || home.querySelector('.jellywrapped-banner')) {
            return;
        }

        const banner = document.createElement('div');
        banner.className = 'jellywrapped-banner';
        banner.style.cssText = 'display:flex;align-items:center;gap:16px;margin:1em 3.3%;padding:18px 22px;border-radius:14px;'
            + 'background:linear-gradient(120deg,#aa5cc3,#00a4dc);color:#fff;box-shadow:0 10px 30px rgba(0,0,0,.35)';
        banner.innerHTML = `
            <span style="font-size:2.2em" aria-hidden="true">🎁</span>
            <div style="flex:1;min-width:0">
                <div style="font-weight:800;font-size:1.2em">${t('inject.bannerTitle', { year: String(bannerYear) })}</div>
                <div style="opacity:.9">${t('inject.bannerText')}</div>
            </div>
            <a href="${appUrl}" style="background:#fff;color:#111;font-weight:700;padding:.6em 1.2em;border-radius:999px;text-decoration:none">${t('inject.bannerButton')}</a>
            <button type="button" aria-label="${t('inject.bannerHide')}" style="background:none;border:0;color:#fff;font-size:1.4em;cursor:pointer">✕</button>`;
        banner.querySelector('button').addEventListener('click', () => {
            banner.remove();
            try {
                localStorage.setItem(bannerKey, '1');
            } catch {
                // Ignore.
            }
        });
        home.insertBefore(banner, home.firstChild);
    }

    // Shown once per user and per year, the first time the home page is opened during the Wrapped season.
    function showPopup() {
        if (!popupYear || document.querySelector('.jellywrapped-popup')) {
            return;
        }

        const userId = currentUserId();
        if (!userId || !document.querySelector('#indexPage:not(.hide), .homePage:not(.hide)')) {
            return;
        }

        const popupKey = `jellywrapped-popup-${userId}-${popupYear}`;
        try {
            if (localStorage.getItem(popupKey)) {
                return;
            }

            localStorage.setItem(popupKey, '1');
        } catch {
            return;
        }

        if (!document.getElementById('jellywrapped-popup-style')) {
            const style = document.createElement('style');
            style.id = 'jellywrapped-popup-style';
            style.textContent = `
                .jellywrapped-popup{position:fixed;inset:0;z-index:99999;display:grid;place-items:center;padding:16px;
                    background:rgba(5,4,12,.72);backdrop-filter:blur(8px);animation:jwFade .35s ease both}
                .jellywrapped-popup .jw-card{position:relative;overflow:hidden;width:min(420px,100%);padding:34px 28px 26px;border-radius:24px;
                    text-align:center;color:#fff;background:linear-gradient(150deg,#3a0ca3,#aa5cc3 55%,#00a4dc);
                    box-shadow:0 30px 90px rgba(0,0,0,.6);animation:jwPop .6s cubic-bezier(.2,1.3,.3,1) both}
                .jellywrapped-popup .jw-card::before{content:"";position:absolute;inset:-40%;
                    background:conic-gradient(from 0deg,transparent,rgba(255,255,255,.18),transparent 30%);animation:jwSpin 6s linear infinite}
                .jellywrapped-popup .jw-card>*{position:relative}
                .jellywrapped-popup .jw-gift{font-size:4.2em;line-height:1;display:inline-block;animation:jwWobble 2.6s ease-in-out .6s infinite}
                .jellywrapped-popup .jw-kicker{margin-top:.6em;font-size:.78em;font-weight:800;letter-spacing:.16em;text-transform:uppercase;color:#ffd84d}
                .jellywrapped-popup h2{margin:.3em 0 .3em;font-size:1.9em;line-height:1.05;letter-spacing:-.03em}
                .jellywrapped-popup p{margin:0 0 1.4em;opacity:.9;line-height:1.45}
                .jellywrapped-popup .jw-actions{display:flex;flex-direction:column;gap:10px}
                .jellywrapped-popup a,.jellywrapped-popup button{font:inherit;font-weight:800;border:0;border-radius:999px;padding:.85em 1.4em;cursor:pointer;text-decoration:none}
                .jellywrapped-popup a{background:#fff;color:#111}
                .jellywrapped-popup button{background:rgba(255,255,255,.16);color:#fff}
                @keyframes jwFade{from{opacity:0}}
                @keyframes jwPop{from{opacity:0;transform:scale(.7) translateY(30px)}}
                @keyframes jwSpin{to{transform:rotate(360deg)}}
                @keyframes jwWobble{0%,70%,100%{transform:none}76%{transform:rotate(-12deg) scale(1.1)}86%{transform:rotate(9deg) scale(1.1)}93%{transform:rotate(-4deg)}}
                @media (prefers-reduced-motion:reduce){.jellywrapped-popup,.jellywrapped-popup *,.jellywrapped-popup .jw-card::before{animation:none!important}}`;
            document.head.appendChild(style);
        }

        const popup = document.createElement('div');
        popup.className = 'jellywrapped-popup';
        popup.setAttribute('role', 'dialog');
        popup.setAttribute('aria-modal', 'true');
        popup.innerHTML = `
            <div class="jw-card">
                <div class="jw-gift" aria-hidden="true">\u{1F381}</div>
                <div class="jw-kicker">Jellyfin Wrapped ${popupYear}</div>
                <h2></h2>
                <p></p>
                <div class="jw-actions">
                    <a href="${appUrl}"></a>
                    <button type="button"></button>
                </div>
            </div>`;
        popup.querySelector('h2').textContent = t('inject.popupTitle', { year: String(popupYear) });
        popup.querySelector('p').textContent = t('inject.popupText');
        popup.querySelector('a').textContent = t('inject.popupButton');
        popup.querySelector('button').textContent = t('inject.popupLater');
        const close = () => popup.remove();
        popup.querySelector('button').addEventListener('click', close);
        popup.addEventListener('click', (e) => {
            if (e.target === popup) {
                close();
            }
        });
        document.addEventListener('keydown', function onKey(e) {
            if (e.key === 'Escape') {
                close();
                document.removeEventListener('keydown', onKey);
            }
        });
        document.body.appendChild(popup);
        popup.querySelector('a').focus();
    }

    let scheduled = false;
    function refresh() {
        if (scheduled || !t) {
            return;
        }

        scheduled = true;
        requestAnimationFrame(() => {
            scheduled = false;
            addMenuLink();
            addHomeBanner();
            showPopup();
        });
    }

    // The period during which the banner is shown is set by the admin in the plugin settings.
    const banner = fetch(`${base}/JellyWrapped/Banner`)
        .then((r) => (r.ok ? r.json() : null))
        .then((data) => {
            bannerYear = data && data.Year;
            popupYear = data && data.Popup;
        })
        .catch(() => {});

    Promise.all([loadTranslations(), banner])
        .then(([i18n]) => {
            t = i18n.t;
            new MutationObserver(refresh).observe(document.documentElement, { childList: true, subtree: true });
            refresh();
        })
        .catch(() => {});
})();
