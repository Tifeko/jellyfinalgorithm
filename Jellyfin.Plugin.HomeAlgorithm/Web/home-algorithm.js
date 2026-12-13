/*
 * Home Algorithm: replaces the jellyfin-web home page with personalised rows from /HomeAlgorithm/Home.
 * Fails open: if anything goes wrong, the normal home page is shown again.
 */
(function () {
    'use strict';

    if (window.__homeAlgorithmLoaded) {
        return;
    }
    window.__homeAlgorithmLoaded = true;

    var STALE_MS = 60 * 1000;
    var ROOT_CLASS = 'homeAlgorithm';
    var HIDDEN_CLASS = 'homeAlgorithm-hideDefault';
    var CLASSIC_KEY = 'homeAlgorithm.classic';

    var state = { data: null, userId: null, loadedAt: 0, loading: null };

    // ---- styles ----
    (function addStyles() {
        var link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = new URL('../HomeAlgorithm/ClientStyle', document.baseURI).href;
        document.head.appendChild(link);
    })();

    function api() {
        var c = window.ApiClient;
        return c && c.getCurrentUserId && c.getCurrentUserId() ? c : null;
    }

    function isHomeRoute() {
        var h = (location.hash || '').toLowerCase();
        return h === '' || h === '#/' || h.indexOf('#/home') === 0;
    }

    function visibleHomeContainer() {
        var all = document.querySelectorAll('.homeSectionsContainer');
        for (var i = 0; i < all.length; i++) {
            var page = all[i].closest('.page');
            var tab = all[i].closest('.tabContent');
            if ((!page || !page.classList.contains('hide')) && (!tab || tab.classList.contains('is-active'))) {
                return all[i];
            }
        }
        return null;
    }

    function classicMode() {
        try { return localStorage.getItem(CLASSIC_KEY) === '1'; } catch (e) { return false; }
    }

    function setClassic(on) {
        try { localStorage.setItem(CLASSIC_KEY, on ? '1' : '0'); } catch (e) { /* ignore */ }
        tick(true);
    }

    // ---- data ----
    function load(client, force) {
        var userId = client.getCurrentUserId();
        var fresh = state.data && state.userId === userId && Date.now() - state.loadedAt < STALE_MS;
        if (fresh && !force) {
            return Promise.resolve(state.data);
        }
        if (state.loading) {
            return state.loading;
        }
        state.loading = client.getJSON(client.getUrl('HomeAlgorithm/Home', { userId: userId, refresh: force ? true : undefined }))
            .then(function (data) {
                state.data = data;
                state.userId = userId;
                state.loadedAt = Date.now();
                return data;
            })
            .finally(function () { state.loading = null; });
        return state.loading;
    }

    // ---- rendering ----
    function el(tag, cls, text) {
        var e = document.createElement(tag);
        if (cls) { e.className = cls; }
        if (text != null) { e.textContent = text; }
        return e;
    }

    function imageFor(client, item, landscape) {
        var opts = function (tag, type) {
            return { type: type, tag: tag, maxWidth: landscape ? 480 : 300, quality: 90 };
        };
        var tags = item.ImageTags || {};
        if (landscape) {
            if (item.Type === 'Episode' && tags.Primary) { return client.getImageUrl(item.Id, opts(tags.Primary, 'Primary')); }
            if (tags.Thumb) { return client.getImageUrl(item.Id, opts(tags.Thumb, 'Thumb')); }
            if (item.BackdropImageTags && item.BackdropImageTags.length) { return client.getImageUrl(item.Id, opts(item.BackdropImageTags[0], 'Backdrop')); }
            if (item.ParentThumbItemId && item.ParentThumbImageTag) { return client.getImageUrl(item.ParentThumbItemId, opts(item.ParentThumbImageTag, 'Thumb')); }
            if (item.ParentBackdropItemId && item.ParentBackdropImageTags && item.ParentBackdropImageTags.length) {
                return client.getImageUrl(item.ParentBackdropItemId, opts(item.ParentBackdropImageTags[0], 'Backdrop'));
            }
        }
        if (tags.Primary) { return client.getImageUrl(item.Id, opts(tags.Primary, 'Primary')); }
        if (item.SeriesId && item.SeriesPrimaryImageTag) { return client.getImageUrl(item.SeriesId, opts(item.SeriesPrimaryImageTag, 'Primary')); }
        return null;
    }

    function captions(item) {
        if (item.Type === 'Episode') {
            var ep = (item.ParentIndexNumber != null && item.IndexNumber != null)
                ? 'S' + item.ParentIndexNumber + ':E' + item.IndexNumber + ' · ' : '';
            return [item.SeriesName || item.Name, ep + item.Name];
        }
        var sub = item.ProductionYear ? String(item.ProductionYear) : '';
        if (item.Type === 'Series' && item.ProductionYear) {
            sub = item.ProductionYear + (item.Status === 'Continuing' ? '–present' : (item.EndDate ? '–' + new Date(item.EndDate).getFullYear() : ''));
        }
        return [item.Name, sub];
    }

    function card(client, item, landscape) {
        var a = el('a', 'ha-card' + (landscape ? ' ha-card-landscape' : ''));
        a.href = '#/details?id=' + encodeURIComponent(item.Id) + '&serverId=' + encodeURIComponent(item.ServerId || client.serverId());
        a.title = item.Name || '';

        var img = el('div', 'ha-card-image');
        var src = imageFor(client, item, landscape);
        if (src) {
            var i = el('img');
            i.loading = 'lazy';
            i.alt = '';
            i.src = src;
            i.onerror = function () { i.remove(); img.classList.add('ha-noimage'); };
            img.appendChild(i);
        } else {
            img.classList.add('ha-noimage');
        }
        img.appendChild(el('span', 'ha-card-fallback', item.Name || ''));

        var ud = item.UserData || {};
        if (ud.PlayedPercentage > 0 && ud.PlayedPercentage < 100) {
            var bar = el('div', 'ha-progress');
            var fill = el('div', 'ha-progress-fill');
            fill.style.width = Math.max(2, ud.PlayedPercentage) + '%';
            bar.appendChild(fill);
            img.appendChild(bar);
        }
        if (ud.IsFavorite) {
            img.appendChild(el('span', 'ha-fav material-icons', 'favorite'));
        }
        a.appendChild(img);

        var c = captions(item);
        a.appendChild(el('div', 'ha-card-title', c[0]));
        if (c[1]) { a.appendChild(el('div', 'ha-card-sub', c[1])); }
        return a;
    }

    function row(client, section) {
        var landscape = section.Type === 'Continue';
        var wrap = el('div', 'verticalSection ha-section');
        wrap.dataset.section = section.Id;

        var head = el('div', 'sectionTitleContainer sectionTitleContainer-cards padded-left');
        head.appendChild(el('h2', 'sectionTitle sectionTitle-cards', section.Title));
        wrap.appendChild(head);

        var viewport = el('div', 'ha-row-viewport');
        var track = el('div', 'ha-row padded-left padded-right');
        section.Items.forEach(function (item) { track.appendChild(card(client, item, landscape)); });
        viewport.appendChild(track);

        ['left', 'right'].forEach(function (dir) {
            var b = el('button', 'ha-scroll ha-scroll-' + dir + ' material-icons', dir === 'left' ? 'chevron_left' : 'chevron_right');
            b.type = 'button';
            b.setAttribute('aria-label', dir === 'left' ? 'Scroll left' : 'Scroll right');
            b.addEventListener('click', function () {
                track.scrollBy({ left: (dir === 'left' ? -1 : 1) * track.clientWidth * 0.85, behavior: 'smooth' });
            });
            viewport.appendChild(b);
        });
        wrap.appendChild(viewport);

        // Only offer the arrows that can actually scroll somewhere.
        function updateArrows() {
            var max = track.scrollWidth - track.clientWidth;
            viewport.classList.toggle('ha-can-left', track.scrollLeft > 4);
            viewport.classList.toggle('ha-can-right', track.scrollLeft < max - 4);
        }
        track.addEventListener('scroll', updateArrows, { passive: true });
        viewport.addEventListener('pointerenter', updateArrows);
        return wrap;
    }

    function skeleton() {
        var frag = document.createDocumentFragment();
        for (var r = 0; r < 3; r++) {
            var wrap = el('div', 'verticalSection ha-section ha-skeleton');
            wrap.appendChild(el('div', 'ha-skeleton-title padded-left'));
            var track = el('div', 'ha-row padded-left padded-right');
            for (var i = 0; i < 8; i++) {
                var c = el('div', 'ha-card' + (r === 0 ? ' ha-card-landscape' : ''));
                c.appendChild(el('div', 'ha-card-image'));
                track.appendChild(c);
            }
            wrap.appendChild(track);
            frag.appendChild(wrap);
        }
        return frag;
    }

    function footer() {
        var f = el('div', 'ha-footer padded-left padded-right');
        var b = el('button', 'ha-link', classicMode() ? 'Use personalised home' : 'Show classic home');
        b.type = 'button';
        b.addEventListener('click', function () { setClassic(!classicMode()); });
        f.appendChild(b);
        return f;
    }

    function render(root, client, data) {
        root.textContent = '';
        var sections = (data && data.Sections) || [];
        if (!sections.length) {
            var empty = el('div', 'ha-empty padded-left padded-right');
            empty.appendChild(el('h2', 'sectionTitle', 'Nothing to recommend yet'));
            empty.appendChild(el('p', null, 'Watch a few things and this page will fill up with picks for you.'));
            root.appendChild(empty);
        }
        sections.forEach(function (s) {
            if (s.Items && s.Items.length) { root.appendChild(row(client, s)); }
        });
        root.appendChild(footer());
    }

    // ---- lifecycle ----
    function restoreDefault(container) {
        container.classList.remove(HIDDEN_CLASS);
        var root = container.parentNode && container.parentNode.querySelector(':scope > .' + ROOT_CLASS);
        if (root) { root.remove(); }
    }

    function tick(force) {
        var client = api();
        if (!client || !isHomeRoute()) { return; }
        var container = visibleHomeContainer();
        if (!container) { return; }

        if (classicMode()) {
            restoreDefault(container);
            if (!container.parentNode.querySelector(':scope > .ha-classic-footer')) {
                var f = footer();
                f.classList.add('ha-classic-footer');
                container.parentNode.insertBefore(f, container.nextSibling);
            }
            return;
        }
        var classicFooter = container.parentNode.querySelector(':scope > .ha-classic-footer');
        if (classicFooter) { classicFooter.remove(); }

        var root = container.parentNode.querySelector(':scope > .' + ROOT_CLASS);
        var userId = client.getCurrentUserId();
        var stale = !state.data || state.userId !== userId || Date.now() - state.loadedAt > STALE_MS;
        if (root && !stale && !force && root.dataset.renderedAt === String(state.loadedAt)) {
            container.classList.add(HIDDEN_CLASS);
            return;
        }

        if (!root) {
            root = el('div', ROOT_CLASS);
            container.parentNode.insertBefore(root, container);
            root.appendChild(skeleton());
        }
        container.classList.add(HIDDEN_CLASS);
        if (root.dataset.pending === '1') { return; }
        root.dataset.pending = '1';

        load(client, force === true && stale)
            .then(function (data) {
                render(root, client, data);
                root.dataset.renderedAt = String(state.loadedAt);
            })
            .catch(function (err) {
                console.warn('[HomeAlgorithm] falling back to the default home page', err);
                restoreDefault(container);
            })
            .finally(function () { delete root.dataset.pending; });
    }

    var queued = false;
    function schedule() {
        if (queued) { return; }
        queued = true;
        requestAnimationFrame(function () {
            queued = false;
            // The router may use pushState, which fires no event; DOM changes bring us here instead.
            var home = isHomeRoute();
            if (home && !wasHome) { state.loadedAt = 0; }
            wasHome = home;
            tick(false);
        });
    }

    // Coming back to the home page (e.g. after watching something) always refetches.
    // The server keeps its own cache, so this is cheap when nothing changed.
    var wasHome = false;
    function onRoute() {
        var home = isHomeRoute();
        if (home && !wasHome) { state.loadedAt = 0; }
        wasHome = home;
        schedule();
    }

    window.addEventListener('hashchange', onRoute);
    window.addEventListener('popstate', onRoute);
    document.addEventListener('viewshow', schedule, true);
    new MutationObserver(schedule).observe(document.documentElement, { childList: true, subtree: true });
    setInterval(function () { tick(false); }, 30 * 1000);
    schedule();
})();
