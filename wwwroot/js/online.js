(function () {
    'use strict';

    var CND = window.CND;
    var $ = function (id) { return document.getElementById(id); };
    var esc = CND.esc, peso = CND.peso, toast = CND.toast, token = CND.token;
    var baseTitle = document.title;

    var S = {
        mode: 'manual', view: 'active', counts: { waiting: 0, preparing: 0, onTheWay: 0 },
        maxSeen: null, lastBeep: 0, alertsOn: localStorage.getItem('cnd_alerts') === '1',
        audio: null, busy: {}, timer: null
    };

    // ---------------------------------------------------------------- sound
    function audio() {
        if (!S.audio) {
            var AC = window.AudioContext || window.webkitAudioContext;
            if (AC) S.audio = new AC();
        }
        if (S.audio && S.audio.state === 'suspended') S.audio.resume();
        return S.audio;
    }

    function beep() {
        var c = audio();
        S.lastBeep = Date.now();
        if (navigator.vibrate) navigator.vibrate([250, 120, 250, 120, 250]);
        if (!c) return;
        var t = c.currentTime;
        [0, 0.24, 0.48].forEach(function (d, i) {
            var o = c.createOscillator(), g = c.createGain();
            o.type = 'sine';
            o.frequency.value = i === 1 ? 1175 : 880;
            g.gain.setValueAtTime(0.0001, t + d);
            g.gain.exponentialRampToValueAtTime(0.45, t + d + 0.02);
            g.gain.exponentialRampToValueAtTime(0.0001, t + d + 0.22);
            o.connect(g); g.connect(c.destination);
            o.start(t + d); o.stop(t + d + 0.24);
        });
    }

    // Browsers only allow sound after the first tap, so unlock it on any interaction.
    document.addEventListener('click', function () { if (S.alertsOn) audio(); }, { once: true });

    // ---------------------------------------------------------------- mode (manual POS / online orders)
    function setMode(mode) {
        S.mode = mode;
        document.body.classList.toggle('mode-online', mode === 'online');
        $('viewManual').hidden = mode === 'online';
        $('viewOnline').hidden = mode !== 'online';
        Array.prototype.forEach.call($('modeTabs').children, function (b) {
            b.classList.toggle('active', b.getAttribute('data-mode') === mode);
        });
        $('alertBanner').hidden = S.alertsOn;
        if (mode === 'online') { $('newOrderBanner').hidden = true; poll(); }
        try { sessionStorage.setItem('cnd_mode', mode); } catch (e) { /* private mode */ }
    }

    // ---------------------------------------------------------------- polling
    function poll() {
        var view = S.mode === 'online' ? S.view : 'counts';
        return fetch(POS.onlineUrl + '?view=' + view, { credentials: 'same-origin', cache: 'no-store' })
            .then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); })
            .then(handle)
            .catch(function () { /* offline: try again on the next tick */ });
    }

    function handle(d) {
        S.counts = d.counts;
        var waiting = d.counts.waiting;

        $('cntWaiting').textContent = d.counts.waiting;
        $('cntPreparing').textContent = d.counts.preparing;
        $('cntOnTheWay').textContent = d.counts.onTheWay;
        $('onlineBadge').textContent = waiting;
        $('onlineBadge').hidden = waiting === 0;
        document.title = (waiting > 0 ? '(' + waiting + ') ' : '') + baseTitle;

        if (S.maxSeen === null) {
            S.maxSeen = d.latestId;
        } else if (d.latestId > S.maxSeen) {
            S.maxSeen = d.latestId;
            newOrder(waiting);
        }

        // Keep reminding while an order is still waiting.
        if (S.alertsOn && waiting > 0 && Date.now() - S.lastBeep > 20000) beep();

        if (S.mode === 'online' && d.orders) renderOrders(d.orders);
    }

    function newOrder(waiting) {
        if (S.alertsOn) beep();
        if (S.mode !== 'online') {
            $('newOrderText').textContent = waiting > 1 ? waiting + ' online orders are waiting' : 'New online order';
            $('newOrderBanner').hidden = false;
        }
    }

    // ---------------------------------------------------------------- order cards
    var STEPS = [
        { key: 'Waiting', label: 'Waiting' },
        { key: 'Preparing', label: 'Preparing' },
        { key: 'OnTheWay', label: 'On the way' },
        { key: 'Delivered', label: 'Delivered' }
    ];

    function ago(m) {
        if (m < 1) return 'just now';
        if (m < 60) return m + ' min ago';
        return Math.floor(m / 60) + 'h ' + (m % 60) + 'm ago';
    }

    function paymentText(o) {
        if (o.payment === 'Cash') {
            return 'Cash. Customer pays <b>' + peso(o.cash) + '</b>' + (o.change > 0 ? '. Bring change: <b>' + peso(o.change) + '</b>' : ' (exact amount)');
        }
        return 'GCash' + (o.reference ? '. Reference: <b>' + esc(o.reference) + '</b>' : '. No reference number given yet');
    }

    function orderCard(o) {
        var pending = o.orderStatus === 'Pending';
        var cur = -1;
        STEPS.forEach(function (s, i) { if (s.key === o.status) cur = i; });

        var items = o.items.map(function (i) {
            return '<li><span>' + i.qty + ' x ' + esc(i.name) + '</span><span>' + peso(i.total) + '</span></li>';
        }).join('');

        var steps = '';
        if (pending) {
            steps = '<div class="oc-steps">' + STEPS.map(function (s, i) {
                var cls = 'step-btn' + (i === cur ? ' current' : (i < cur ? ' done' : ''));
                return '<button type="button" class="' + cls + '" data-id="' + o.id + '" data-status="' + s.key + '">' + s.label + '</button>';
            }).join('') + '</div>' +
            '<button type="button" class="btn btn-sm btn-ghost-danger oc-cancel" data-id="' + o.id + '"><span class="material-symbols-outlined">cancel</span>Cancel order</button>';
        } else {
            var done = o.orderStatus === 'Completed' ? '<span class="badge ok">Delivered</span>'
                : o.orderStatus === 'Cancelled' ? '<span class="badge muted">Cancelled</span>'
                : '<span class="badge muted">Voided</span>';
            steps = '<div class="oc-final">' + done + '</div>';
        }

        var badge = o.status === 'Waiting' ? 'warn' : (o.status === 'OnTheWay' ? 'online' : 'ok');
        var label = o.status === 'OnTheWay' ? 'On the way' : (o.status === 'Waiting' ? 'Waiting for order' : o.status);

        return '<article class="oc' + (pending && o.status === 'Waiting' ? ' is-waiting' : '') + '">' +
            '<header class="oc-head"><div><strong>' + esc(o.number) + '</strong>' + (o.isTest ? ' <span class="badge test">TEST</span>' : '') +
            '<div class="muted">' + esc(o.time) + ' (' + ago(o.minutes) + ')</div></div>' +
            (pending ? '<span class="badge ' + badge + '">' + esc(label) + '</span>' : '') + '</header>' +
            '<div class="oc-cust"><div class="oc-name"><span class="material-symbols-outlined">person</span>' + esc(o.name) + '</div>' +
            '<a class="oc-phone" href="tel:' + esc(o.phone) + '"><span class="material-symbols-outlined">call</span>' + esc(o.phone) + '</a>' +
            '<div class="oc-addr"><span class="material-symbols-outlined">location_on</span>' + esc(o.address) + '</div>' +
            (o.notes ? '<div class="oc-notes"><span class="material-symbols-outlined">sticky_note_2</span>' + esc(o.notes) + '</div>' : '') + '</div>' +
            '<ul class="oc-items">' + items + '</ul>' +
            (o.fee > 0 ? '<div class="oc-line"><span>Delivery fee</span><span>' + peso(o.fee) + '</span></div>' : '') +
            '<div class="oc-line oc-total"><span>Total</span><span>' + peso(o.total) + '</span></div>' +
            '<div class="oc-pay">' + paymentText(o) + '</div>' + steps + '</article>';
    }

    function renderOrders(list) {
        var el = $('onlineList');
        if (!list.length) {
            el.innerHTML = '<div class="empty-state"><span class="material-symbols-outlined">' + (S.view === 'active' ? 'inbox' : 'history') + '</span>' +
                '<h3>' + (S.view === 'active' ? 'No online orders in progress' : 'Nothing finished yet today') + '</h3>' +
                '<p>' + (S.view === 'active' ? 'New orders from the customer page appear here automatically.' : 'Delivered and cancelled orders show here.') + '</p></div>';
            return;
        }
        el.innerHTML = list.map(orderCard).join('');
    }

    function setStatus(id, status) {
        if (S.busy[id]) return;
        if (status === 'Delivered' && !confirm('Mark this order as delivered? This records the sale.')) return;
        if (status === 'Cancelled' && !confirm('Cancel this order? The items are returned to stock.')) return;
        S.busy[id] = true;
        fetch(POS.statusUrl, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': token() },
            body: JSON.stringify({ orderId: id, status: status })
        })
            .then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); })
            .then(function (d) { if (!d.success) toast(d.message, 'error'); return poll(); })
            .catch(function () { toast('Could not update the order. Check the connection and try again.', 'error'); })
            .then(function () { S.busy[id] = false; });
    }

    // ---------------------------------------------------------------- alerts (sound + push notification)
    function canPush() { return 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window; }

    function b64ToBytes(base64) {
        var pad = '='.repeat((4 - base64.length % 4) % 4);
        var raw = atob((base64 + pad).replace(/-/g, '+').replace(/_/g, '/'));
        var out = new Uint8Array(raw.length);
        for (var i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
        return out;
    }

    function post(url, body) {
        return fetch(url, {
            method: 'POST', credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': token() },
            body: JSON.stringify(body)
        }).then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); });
    }

    function registerPush() {
        return navigator.serviceWorker.register('/sw.js')
            .then(function () { return navigator.serviceWorker.ready; })
            .then(function (reg) {
                return fetch(POS.pushKeyUrl, { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (k) {
                    if (!k.key) throw new Error('no key');
                    return reg.pushManager.getSubscription().then(function (existing) {
                        return existing || reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(k.key) });
                    });
                });
            })
            .then(function (sub) { return post(POS.subscribeUrl, sub.toJSON()); });
    }

    function paintAlertButton() {
        $('alertIcon').textContent = S.alertsOn ? 'notifications_active' : 'notifications_off';
        $('alertLabel').textContent = S.alertsOn ? 'Alerts on' : 'Alerts off';
        $('alertBtn').classList.toggle('alerts-on', S.alertsOn);
        $('alertBanner').hidden = S.alertsOn || S.mode !== 'online';
    }

    function enableAlerts() {
        audio(); // unlocks sound inside this tap
        S.alertsOn = true;
        localStorage.setItem('cnd_alerts', '1');
        paintAlertButton();
        beep();

        if (!canPush()) {
            toast('Sound and on-screen alerts are on. For phone notifications on iPhone/iPad, add this site to the Home Screen and open it from there.', 'warn');
            return;
        }
        Promise.resolve(Notification.requestPermission()).then(function (permission) {
            if (permission !== 'granted') {
                toast('Notifications are blocked. Allow them in the browser settings to be alerted when the app is closed.', 'warn');
                return;
            }
            return registerPush().then(function () { toast('Order alerts are on for this device.'); });
        }).catch(function () {
            toast('Could not turn on phone notifications. Sound alerts still work while this screen is open.', 'warn');
        });
    }

    function disableAlerts() {
        S.alertsOn = false;
        localStorage.setItem('cnd_alerts', '0');
        paintAlertButton();
        if (!canPush()) return;
        navigator.serviceWorker.getRegistration('/sw.js').then(function (reg) {
            if (!reg) return;
            return reg.pushManager.getSubscription().then(function (sub) {
                if (!sub) return;
                var endpoint = sub.endpoint;
                return sub.unsubscribe().then(function () { return post(POS.unsubscribeUrl, { endpoint: endpoint }); });
            });
        }).catch(function () { /* nothing to clean up */ });
    }

    function toggleAlerts() {
        if (S.alertsOn) { if (confirm('Turn off order alerts on this device?')) disableAlerts(); }
        else enableAlerts();
    }

    // ---------------------------------------------------------------- events
    $('modeTabs').addEventListener('click', function (e) {
        var b = e.target.closest('.mode-tab'); if (b) setMode(b.getAttribute('data-mode'));
    });
    $('onlineList').addEventListener('click', function (e) {
        var step = e.target.closest('.step-btn');
        if (step) { setStatus(+step.getAttribute('data-id'), step.getAttribute('data-status')); return; }
        var cancel = e.target.closest('.oc-cancel');
        if (cancel) setStatus(+cancel.getAttribute('data-id'), 'Cancelled');
    });
    document.querySelector('.online-bar .chips').addEventListener('click', function (e) {
        var b = e.target.closest('.chip'); if (!b) return;
        S.view = b.getAttribute('data-view');
        Array.prototype.forEach.call(b.parentNode.children, function (x) { x.classList.toggle('active', x === b); });
        $('onlineList').innerHTML = '';
        poll();
    });
    $('alertBtn').addEventListener('click', toggleAlerts);
    $('alertBannerBtn').addEventListener('click', enableAlerts);
    $('newOrderOpen').addEventListener('click', function () { setMode('online'); });
    $('newOrderClose').addEventListener('click', function () { $('newOrderBanner').hidden = true; });

    // ---------------------------------------------------------------- start
    paintAlertButton();
    var wantsOnline = false;
    try { wantsOnline = new URLSearchParams(location.search).get('tab') === 'online'; } catch (e) { /* old browser */ }
    if (wantsOnline) setMode('online');
    else poll();
    S.timer = setInterval(function () { if (!document.hidden) poll(); }, 5000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) poll(); });

    // Re-register quietly so a device that already allowed alerts stays subscribed.
    if (S.alertsOn && canPush() && Notification.permission === 'granted') registerPush().catch(function () { /* ignore */ });
})();
