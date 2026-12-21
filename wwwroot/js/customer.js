(function () {
    'use strict';

    var $ = function (id) { return document.getElementById(id); };
    var peso = function (n) { return '\u20B1' + Number(n).toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); };
    var money = function (n) { return Math.round(n * 100) / 100; };
    var icon = function (n) { return '<span class="material-symbols-outlined">' + n + '</span>'; };
    var esc = function (s) {
        return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    };
    var token = function () { return document.querySelector('input[name="__RequestVerificationToken"]').value; };

    function load(key, fallback) {
        try { var v = localStorage.getItem(key); return v ? JSON.parse(v) : fallback; } catch (e) { return fallback; }
    }
    function save(key, value) {
        try { localStorage.setItem(key, JSON.stringify(value)); } catch (e) { /* storage unavailable */ }
    }

    var state = {
        cats: [], prods: [], active: 0, cart: load('cnd_cart', {}),
        open: true, fee: 0, gcashNumber: '', gcashName: '',
        pay: 'Cash', cashChoice: 'exact', cashCustom: 0,
        busy: false, loaded: false
    };

    var find = function (id) { for (var i = 0; i < state.prods.length; i++) if (state.prods[i].id === id) return state.prods[i]; return null; };
    var cartKeys = function () { return Object.keys(state.cart); };

    // Products that share one stock (for example chicken) draw from the same pool, so what the other products in the
    // cart already take is subtracted first.
    function capFor(p) {
        var cap = 50;
        if (p.poolId) {
            var used = 0;
            cartKeys().forEach(function (k) {
                var o = find(+k);
                if (o && o.id !== p.id && o.poolId === p.poolId) used += state.cart[k] * o.poolUnits;
            });
            cap = Math.min(cap, Math.floor((p.poolQty - used) / Math.max(1, p.poolUnits)));
        } else {
            cap = Math.min(cap, p.stock);
        }
        return Math.max(0, cap);
    }

    var toastTimer;
    function toast(msg, kind) {
        var t = $('toast');
        t.className = 'toast show' + (kind ? ' ' + kind : '');
        t.textContent = msg;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { t.className = 'toast'; }, 3600);
    }

    // ---------------------------------------------------------------- menu (same data the cashier sees)
    function loadMenu() {
        return fetch(CUST.menuUrl, { credentials: 'same-origin', cache: 'no-store' })
            .then(function (r) { if (!r.ok) throw new Error('menu'); return r.json(); })
            .then(function (d) {
                state.cats = d.categories;
                state.prods = d.products;
                state.open = d.open;
                state.fee = d.deliveryFee || 0;
                state.gcashNumber = d.gcashNumber || '';
                state.gcashName = d.gcashName || '';
                state.loaded = true;
                if (state.active && !state.cats.some(function (c) { return c.id === state.active; })) state.active = 0;
                reconcileCart();
                render();
            })
            .catch(function () { if (!state.loaded) renderGrid(); });
    }

    function reconcileCart() {
        var changed = false;
        cartKeys().forEach(function (k) {
            var p = find(+k);
            if (!p || !p.available) { delete state.cart[k]; changed = true; }
        });
        // Shrink quantities that no longer fit the remaining stock.
        cartKeys().forEach(function (k) {
            var p = find(+k), cap = p ? capFor(p) : 0;
            if (p && state.cart[k] > cap) {
                if (cap <= 0) delete state.cart[k]; else state.cart[k] = cap;
                changed = true;
            }
        });
        if (changed) { save('cnd_cart', state.cart); toast('Some items in your order changed because stock is limited.', 'warn'); }
    }

    function render() {
        $('closedBanner').hidden = state.open;
        renderTabs(); renderGrid(); renderCart();
    }

    function tab(id, name) {
        return '<button type="button" class="tab' + (state.active === id ? ' active' : '') + '" data-cat="' + id + '">' + esc(name) + '</button>';
    }
    function renderTabs() {
        var h = tab(0, 'All');
        state.cats.forEach(function (c) { h += tab(c.id, c.name); });
        $('tabs').innerHTML = h;
    }

    function empty(ic, title, text) {
        return '<div class="empty-state">' + icon(ic) + '<h3>' + esc(title) + '</h3><p>' + esc(text) + '</p></div>';
    }

    function renderGrid() {
        var g = $('grid');
        if (!state.loaded) { g.innerHTML = empty('sync', 'Loading menu', 'One moment.'); return; }
        if (!state.prods.length) {
            g.innerHTML = empty('restaurant_menu', 'No menu items available yet', 'The shop has not added anything to the menu yet. Please check back soon.');
            return;
        }
        var list = state.prods.filter(function (p) { return !state.active || p.categoryId === state.active; });
        if (!list.length) { g.innerHTML = empty('search_off', 'Nothing in this category', 'Choose another tab to see more items.'); return; }
        g.innerHTML = list.map(card).join('');
    }

    function card(p) {
        var ok = p.available && state.open;
        var inCart = state.cart[p.id] || 0;
        var media = p.image ? '<img src="' + esc(p.image) + '" alt="" loading="lazy" />' : '<div class="fallback">' + esc(p.initials) + '</div>';
        return '<button type="button" class="product' + (p.available ? '' : ' blocked') + '" data-id="' + p.id + '"' + (ok ? '' : ' disabled') + '>' + media +
            (p.isTest ? '<span class="badge test card-test">TEST</span>' : '') +
            '<div class="p-body"><div class="p-name">' + esc(p.name) + '</div>' +
            (p.flavor ? '<div class="p-flavor">' + esc(p.flavor) + '</div>' : '') +
            (p.variantLabel ? '<div class="p-variant">' + esc(p.variantLabel) + '</div>' : '') +
            (p.subCategory ? '<div class="p-sub">' + esc(p.subCategory) + '</div>' : '') +
            '<div class="p-row"><span class="price">' + peso(p.price) + '</span>' +
            (p.available ? '' : '<span class="badge danger">Not available</span>') + '</div></div>' +
            (inCart ? '<span class="qty-pill">' + inCart + '</span>' : '') + '</button>';
    }

    // ---------------------------------------------------------------- cart
    function persist() { save('cnd_cart', state.cart); }
    function add(id) {
        var p = find(id);
        if (!p || !p.available || !state.open) return;
        var q = (state.cart[id] || 0) + 1;
        if (q > capFor(p)) { toast(capFor(p) >= 50 ? 'That is the most you can order of one item.' : 'Only ' + capFor(p) + ' left.', 'warn'); return; }
        state.cart[id] = q; persist(); renderGrid(); renderCart();
    }
    function change(id, d) {
        var q = (state.cart[id] || 0) + d;
        var p = find(id);
        if (q <= 0) delete state.cart[id];
        else if (!p || q > capFor(p)) { toast('Only ' + (p ? capFor(p) : 0) + ' left.', 'warn'); return; }
        else state.cart[id] = q;
        persist(); renderGrid(); renderCart();
    }
    function remove(id) { delete state.cart[id]; persist(); renderGrid(); renderCart(); }

    function totals() {
        var sub = 0;
        cartKeys().forEach(function (k) { var p = find(+k); if (p) sub += p.price * state.cart[k]; });
        sub = money(sub);
        var fee = sub > 0 ? money(state.fee) : 0;
        return { sub: sub, fee: fee, total: money(sub + fee) };
    }

    function cashAmount(total) {
        if (state.cashChoice === 'exact') return total;
        if (state.cashChoice === 'custom') return state.cashCustom;
        return Number(state.cashChoice);
    }

    function renderCart() {
        var keys = cartKeys();
        if (!keys.length) {
            $('cLines').innerHTML = '<div class="cart-empty">' + icon('shopping_cart') + '<div>Your order is empty. Tap a product to add it.</div></div>';
        } else {
            $('cLines').innerHTML = keys.map(function (k) {
                var p = find(+k), q = state.cart[k];
                if (!p) return '';
                return '<div class="line" data-id="' + p.id + '"><div><div class="l-name">' + esc(p.name) + '</div>' +
                    (p.flavor ? '<div class="l-flavor">' + esc(p.flavor) + '</div>' : '') +
                    (p.variantLabel ? '<div class="l-variant">' + esc(p.variantLabel) + '</div>' : '') +
                    '<div class="muted">' + peso(p.price) + ' each</div></div>' +
                    '<div class="l-total">' + peso(p.price * q) + '</div>' +
                    '<div class="ctrl"><button type="button" data-act="dec" aria-label="Decrease">' + icon('remove') + '</button>' +
                    '<span class="q">' + q + '</span>' +
                    '<button type="button" data-act="inc" aria-label="Increase">' + icon('add') + '</button>' +
                    '<button type="button" class="rm" data-act="rm" aria-label="Remove item">' + icon('delete') + '</button></div></div>';
            }).join('');
        }
        renderTotals();
    }

    function renderTotals() {
        var t = totals(), keys = cartKeys(), count = 0;
        keys.forEach(function (k) { count += state.cart[k]; });

        $('cSub').textContent = peso(t.sub);
        $('cFeeRow').hidden = !(t.fee > 0);
        $('cFee').textContent = peso(t.fee);
        $('cTotal').textContent = peso(t.total);

        $('cartBar').hidden = !keys.length;
        $('barCount').textContent = count;
        $('barTotal').textContent = peso(t.total);

        // cash choices
        var quick = document.querySelectorAll('.quick-c button');
        Array.prototype.forEach.call(quick, function (b) {
            var amt = b.getAttribute('data-amt');
            var isExact = amt === 'exact';
            b.disabled = !isExact && Number(amt) < t.total;
            b.classList.toggle('active', state.cashChoice === (isExact ? 'exact' : Number(amt)));
        });
        var paid = cashAmount(t.total), ch = $('cChange');
        if (!keys.length) { ch.textContent = peso(0); ch.className = ''; }
        else if (paid < t.total) { ch.textContent = 'Amount is less than your total'; ch.className = 'text-bad'; }
        else { ch.textContent = peso(paid - t.total); ch.className = ''; }

        $('placeBtn').disabled = state.busy || !keys.length || !state.open;
    }

    function showPay() {
        Array.prototype.forEach.call($('paySeg').children, function (b) {
            b.classList.toggle('active', b.getAttribute('data-pay') === state.pay);
        });
        $('cashBox').hidden = state.pay !== 'Cash';
        $('gcashBox').hidden = state.pay !== 'GCash';
        var t = totals();
        $('gcashInfo').innerHTML = state.gcashNumber
            ? 'Send <b>' + peso(t.total) + '</b> to GCash <b>' + esc(state.gcashNumber) + '</b>' + (state.gcashName ? ' (' + esc(state.gcashName) + ')' : '') + '. You can type the reference number below after you pay.'
            : 'The shop will confirm the GCash payment details with you after you place your order.';
    }

    // ---------------------------------------------------------------- sheet (cart + checkout)
    function openSheet() {
        if (!cartKeys().length) return;
        showPay(); renderTotals();
        $('sheet').classList.add('open');
        document.body.classList.add('sheet-open');
    }
    function closeSheet() {
        $('sheet').classList.remove('open');
        document.body.classList.remove('sheet-open');
    }

    function fieldError(id, msg) {
        toast(msg, 'error');
        var el = $(id);
        el.classList.add('input-validation-error');
        el.focus();
        setTimeout(function () { el.classList.remove('input-validation-error'); }, 2500);
    }

    // ---------------------------------------------------------------- place order
    function place() {
        if (state.busy) return;
        var t = totals();
        var name = $('cName').value.trim().replace(/\s+/g, ' ');
        var phone = $('cPhone').value.replace(/[\s\-()]/g, '');
        var address = $('cAddress').value.trim().replace(/\s+/g, ' ');

        if (!state.open) { toast('Online ordering is closed right now.', 'error'); return; }
        if (!cartKeys().length) { toast('Your order is empty.', 'error'); return; }
        if (name.length < 2) { fieldError('cName', 'Enter your name.'); return; }
        if (!/^\+?\d{10,13}$/.test(phone)) { fieldError('cPhone', 'Enter a valid mobile number, for example 09171234567.'); return; }
        if (address.length < 5) { fieldError('cAddress', 'Enter your delivery address (block and lot).'); return; }

        var paid = cashAmount(t.total);
        if (state.pay === 'Cash' && paid < t.total) { fieldError('cCash', 'The cash amount must cover your total of ' + peso(t.total) + '.'); return; }

        state.busy = true; renderTotals();
        $('placeBtn').textContent = 'Placing order...';

        fetch(CUST.placeUrl, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': token() },
            body: JSON.stringify({
                name: name,
                phone: phone,
                address: address,
                notes: $('cNotes').value.trim(),
                paymentMethod: state.pay,
                paymentReference: state.pay === 'GCash' ? $('cRef').value.trim() : null,
                cashAmount: state.pay === 'Cash' ? paid : t.total,
                items: cartKeys().map(function (k) { var s = find(+k); return { productId: s.productId, variantOptionId: s.variantId || null, quantity: state.cart[k] }; })
            })
        })
            .then(function (r) {
                if (r.status === 429) throw new Error('rate');
                if (!r.ok) throw new Error('http');
                return r.json();
            })
            .then(function (d) {
                if (!d.success) { toast(d.message, 'error'); loadMenu(); return; }
                save('cnd_profile', { name: name, phone: phone, address: address });
                save('cnd_last', { token: d.token, number: d.orderNumber });
                state.cart = {}; persist();
                window.location.href = CUST.trackBase + '/' + d.token;
            })
            .catch(function (e) {
                toast(e.message === 'rate'
                    ? 'Too many orders from this device. Please wait a few minutes and try again.'
                    : 'Could not place your order. Check your connection and try again.', 'error');
            })
            .then(function () {
                state.busy = false;
                $('placeBtn').innerHTML = icon('check') + 'Place order';
                renderTotals();
            });
    }

    // ---------------------------------------------------------------- events
    $('tabs').addEventListener('click', function (e) {
        var b = e.target.closest('.tab'); if (!b) return;
        state.active = +b.getAttribute('data-cat'); renderTabs(); renderGrid();
    });
    $('grid').addEventListener('click', function (e) {
        var b = e.target.closest('.product'); if (b && !b.disabled) add(+b.getAttribute('data-id'));
    });
    $('cLines').addEventListener('click', function (e) {
        var b = e.target.closest('button[data-act]'); if (!b) return;
        var id = +b.closest('.line').getAttribute('data-id'), act = b.getAttribute('data-act');
        if (act === 'inc') change(id, 1); else if (act === 'dec') change(id, -1); else remove(id);
        if (!cartKeys().length) closeSheet();
    });
    $('paySeg').addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b) return;
        state.pay = b.getAttribute('data-pay'); showPay(); renderTotals();
    });
    document.querySelector('.quick-c').addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b || b.disabled) return;
        var amt = b.getAttribute('data-amt');
        state.cashChoice = amt === 'exact' ? 'exact' : Number(amt);
        $('cCash').value = '';
        renderTotals();
    });
    $('cCash').addEventListener('input', function () {
        state.cashCustom = parseFloat(this.value) || 0;
        state.cashChoice = this.value === '' ? 'exact' : 'custom';
        renderTotals();
    });
    $('cartBar').addEventListener('click', openSheet);
    $('sheet').addEventListener('click', function (e) { if (e.target.closest('[data-close]')) closeSheet(); });
    $('placeBtn').addEventListener('click', place);

    // ---------------------------------------------------------------- start
    var profile = load('cnd_profile', null);
    if (profile) { $('cName').value = profile.name || ''; $('cPhone').value = profile.phone || ''; $('cAddress').value = profile.address || ''; }
    var last = load('cnd_last', null);
    if (last && last.token) { var link = $('trackLink'); link.href = CUST.trackBase + '/' + last.token; link.hidden = false; }

    renderCart();
    loadMenu();
    setInterval(function () { if (!document.hidden) loadMenu(); }, 20000);
})();
