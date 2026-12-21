(function () {
    'use strict';

    var DISCOUNT_RATE = 0.20;
    var CASH = 'Cash', GCASH = 'GCash', BANK = 'Online Bank';
    var state = {
        cats: [], prods: [], active: 0, cart: {},
        type: 'Dine-In', disc: 'None', pay: CASH, bank: '', fee: 0, cash: 0,
        busy: false, loaded: false, manage: false
    };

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
    var find = function (id) { for (var i = 0; i < state.prods.length; i++) if (state.prods[i].id === id) return state.prods[i]; return null; };
    var cartKeys = function () { return Object.keys(state.cart); };

    // How many of this product can be in the cart. Products that share one stock (for example chicken) draw from the
    // same pool, so what the other products in the cart already take is subtracted first.
    function capFor(p) {
        if (!p.poolId) return p.stock;
        var used = 0;
        cartKeys().forEach(function (k) {
            var o = find(+k);
            if (o && o.id !== p.id && o.poolId === p.poolId) used += state.cart[k] * o.poolUnits;
        });
        return Math.max(0, Math.floor((p.poolQty - used) / Math.max(1, p.poolUnits)));
    }

    var toastTimer;
    function toast(msg, kind) {
        var t = $('toast');
        t.className = 'toast show' + (kind ? ' ' + kind : '');
        t.textContent = msg;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { t.className = 'toast'; }, 3200);
    }

    // ---------------------------------------------------------------- menu
    function loadMenu() {
        return fetch(POS.menuUrl, { credentials: 'same-origin', cache: 'no-store' })
            .then(function (r) { if (!r.ok) throw new Error('menu'); return r.json(); })
            .then(function (d) {
                state.cats = d.categories;
                state.prods = d.products;
                state.loaded = true;
                if (state.active && !state.cats.some(function (c) { return c.id === state.active; })) state.active = 0;
                reconcileCart();
                render();
            })
            .catch(function () { if (!state.loaded) renderGrid(); });
    }

    // Keeps the cart valid after the Admin changes the menu or stock is used up elsewhere.
    function reconcileCart() {
        cartKeys().forEach(function (k) {
            var p = find(+k), q = state.cart[k];
            if (!p || !p.available || p.stock <= 0) { delete state.cart[k]; toast('An item in your order is no longer available.', 'warn'); }
            else if (q > capFor(p)) { state.cart[k] = capFor(p); toast('Quantity adjusted to remaining stock for ' + p.name + '.', 'warn'); }
        });
    }

    function render() { renderTabs(); renderGrid(); renderCart(); }

    function renderTabs() {
        var h = tab(0, 'All');
        state.cats.forEach(function (c) { h += tab(c.id, c.name); });
        $('tabs').innerHTML = h;
    }
    function tab(id, name) {
        return '<button type="button" class="tab' + (state.active === id ? ' active' : '') + '" data-cat="' + id + '">' + esc(name) + '</button>';
    }

    function empty(ic, title, text) {
        return '<div class="empty-state">' + icon(ic) + '<h3>' + esc(title) + '</h3><p>' + esc(text) + '</p></div>';
    }

    function renderGrid() {
        var g = $('grid');
        if (!state.loaded) { g.innerHTML = empty('sync', 'Loading menu', 'One moment.'); return; }
        if (!state.prods.length) {
            g.innerHTML = empty('restaurant_menu', 'No menu items available yet', 'Ask the Admin to add categories and products.');
            return;
        }
        var list = state.prods.filter(function (p) { return !state.active || p.categoryId === state.active; });
        if (!list.length) { g.innerHTML = empty('search_off', 'Nothing in this category', 'Choose another tab to see more items.'); return; }
        g.innerHTML = list.map(card).join('');
    }

    function card(p) {
        var unavailable = !p.available;
        var out = !unavailable && p.stock <= 0;
        var blocked = unavailable || out;
        var low = !blocked && p.stock <= p.lowStock, inCart = state.cart[p.id] || 0;
        var media = p.image ? '<img src="' + esc(p.image) + '" alt="" loading="lazy" />' : '<div class="fallback">' + esc(p.initials) + '</div>';
        var stock = unavailable ? '<span class="badge danger">Not available</span>'
            : out ? '<span class="badge danger">Out of stock</span>'
            : '<span class="badge ' + (low ? 'warn' : 'ok') + '">' + p.stock + ' left</span>';
        var hint = state.manage ? '<span class="manage-hint">' + (unavailable ? 'Tap: mark available' : 'Tap: mark not available') + '</span>' : '';
        return '<button type="button" class="product' + (blocked ? ' blocked' : '') + '" data-id="' + p.id + '"' + (blocked && !state.manage ? ' disabled' : '') + '>' + media +
            (p.isTest ? '<span class="badge test card-test">TEST</span>' : '') + hint +
            '<div class="p-body"><div class="p-name">' + esc(p.name) + '</div>' +
            (p.flavor ? '<div class="p-flavor">' + esc(p.flavor) + '</div>' : '') +
            (p.variantLabel ? '<div class="p-variant">' + esc(p.variantLabel) + '</div>' : '') +
            (p.subCategory ? '<div class="p-sub">' + esc(p.subCategory) + '</div>' : '') +
            '<div class="p-row"><span class="price">' + peso(p.price) + '</span>' + stock + '</div></div>' +
            (inCart && !state.manage ? '<span class="qty-pill">' + inCart + '</span>' : '') + '</button>';
    }

    // ---------------------------------------------------------------- cart
    function add(id) {
        var p = find(id);
        if (!p || !p.available || p.stock <= 0) return;
        var q = (state.cart[id] || 0) + 1;
        if (q > capFor(p)) { toast('Only ' + capFor(p) + ' left in stock.', 'warn'); return; }
        state.cart[id] = q;
        renderGrid(); renderCart();
    }
    function change(id, d) {
        var p = find(id), q = (state.cart[id] || 0) + d;
        if (!p) return;
        if (q <= 0) delete state.cart[id];
        else if (q > capFor(p)) { toast('Only ' + capFor(p) + ' left in stock.', 'warn'); return; }
        else state.cart[id] = q;
        renderGrid(); renderCart();
    }
    function remove(id) { delete state.cart[id]; renderGrid(); renderCart(); }

    function totals() {
        var sub = 0;
        cartKeys().forEach(function (k) { var p = find(+k); if (p) sub += p.price * state.cart[k]; });
        sub = money(sub);
        var disc = state.disc === 'None' ? 0 : money(sub * DISCOUNT_RATE);
        var fee = money(Math.max(0, state.fee || 0));
        return { sub: sub, disc: disc, fee: fee, total: money(sub - disc + fee) };
    }

    function renderCart() {
        var keys = cartKeys();
        if (!keys.length) {
            $('cartLines').innerHTML = '<div class="cart-empty">' + icon('shopping_cart') + '<div>No items yet. Tap a product to add it.</div></div>';
        } else {
            $('cartLines').innerHTML = keys.map(function (k) {
                var p = find(+k), q = state.cart[k];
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

    function canPay(t) {
        if (state.busy || !cartKeys().length || t.total <= 0) return false;
        if (state.pay === CASH) return state.cash >= t.total;
        if (state.pay === BANK) return state.bank.replace(/\s+/g, '').length > 0;
        return true;
    }

    function renderTotals() {
        var t = totals(), keys = cartKeys();
        $('tSub').textContent = peso(t.sub);
        $('tDisc').textContent = t.disc ? '-' + peso(t.disc) : peso(0);
        $('rowFee').hidden = !(t.fee > 0);
        $('tFee').textContent = peso(t.fee);
        $('tTotal').textContent = peso(t.total);

        var ch = $('tChange');
        if (!keys.length) { ch.textContent = '-'; ch.className = ''; }
        else if (state.cash < t.total) { ch.textContent = 'Short by ' + peso(t.total - state.cash); ch.className = 'text-bad'; }
        else { ch.textContent = peso(state.cash - t.total); ch.className = 'text-ok'; }

        $('payBtn').disabled = !canPay(t);

        var count = 0;
        keys.forEach(function (k) { count += state.cart[k]; });
        $('fabCount').textContent = count;
        $('fabTotal').textContent = peso(t.total);
    }

    function showPay() {
        Array.prototype.forEach.call($('paySeg').children, function (b) {
            b.classList.toggle('active', b.getAttribute('data-pay') === state.pay);
        });
        $('bankWrap').hidden = state.pay !== BANK;
        $('cashWrap').hidden = state.pay !== CASH;
        var note = $('noCashNote');
        note.hidden = state.pay === CASH;
        note.textContent = state.pay === GCASH
            ? 'Customer pays the exact total through GCash. No change.'
            : 'Customer pays the exact total by online bank transfer. Enter the bank name above.';
    }

    function resetOrder() {
        state.cart = {}; state.cash = 0; state.disc = 'None'; state.fee = 0; state.bank = ''; state.pay = CASH;
        $('cash').value = ''; $('disc').value = 'None'; $('fee').value = ''; $('bank').value = '';
        showPay();
        render();
    }

    // Phones and portrait tablets show the order in a slide-up drawer.
    function openCart() { $('cartPanel').classList.add('open'); document.body.classList.add('cart-open'); }
    function closeCart() { $('cartPanel').classList.remove('open'); document.body.classList.remove('cart-open'); }

    // ---------------------------------------------------------------- checkout
    function checkout() {
        if (state.busy) return;
        var t = totals();
        if (!canPay(t)) return;
        state.busy = true; renderTotals();
        var payload = {
            orderType: state.type,
            discountType: state.disc,
            paymentMethod: state.pay,
            bankName: state.pay === BANK ? state.bank.trim() : null,
            deliveryFee: t.fee,
            cashTendered: state.pay === CASH ? state.cash : t.total,
            items: cartKeys().map(function (k) { var s = find(+k); return { productId: s.productId, variantOptionId: s.variantId || null, quantity: state.cart[k] }; })
        };
        fetch(POS.checkoutUrl, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': token() },
            body: JSON.stringify(payload)
        })
            .then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); })
            .then(function (d) {
                if (!d.success) { toast(d.message, 'error'); loadMenu(); return; }
                closeCart();
                showReceipt(d.receipt);
                resetOrder();
                loadMenu();
            })
            .catch(function () { toast('Could not complete the order. Check the connection and try again.', 'error'); })
            .then(function () { state.busy = false; renderTotals(); });
    }

    function line(label, value, cls) {
        return '<div class="rl' + (cls ? ' ' + cls : '') + '"><span>' + label + '</span><span>' + value + '</span></div>';
    }

    function showReceipt(r) {
        var items = r.items.map(function (i) {
            return '<div class="ri"><div class="rl"><span>' + esc(i.name) + '</span><span>' + peso(i.total) + '</span></div><small>' + i.qty + ' x ' + peso(i.price) + '</small></div>';
        }).join('');
        var pay = esc(r.paymentMethod) + (r.bankName ? ' - ' + esc(r.bankName) : '');
        var html = '<div class="receipt">' +
            '<div class="c"><h3>Chicks N\' Drip</h3><div>Official receipt</div>' + (r.isTest ? '<div><b>TEST ORDER</b></div>' : '') + '</div><hr />' +
            line('Order', '<b>' + esc(r.orderNumber) + '</b>') +
            line('Date', esc(r.date)) +
            line('Cashier', esc(r.cashier)) +
            line('Type', esc(r.orderType)) + '<hr />' + items + '<hr />' +
            line('Subtotal', peso(r.subtotal)) +
            (r.discount > 0 ? line(esc(r.discountType) + ' discount (20%)', '-' + peso(r.discount)) : '') +
            (r.deliveryFee > 0 ? line('Delivery fee', peso(r.deliveryFee)) : '') +
            line('Total', peso(r.total), 'big') +
            line('Payment', pay);
        if (r.paymentMethod === CASH) html += line('Cash', peso(r.cash)) + line('Change', peso(r.change));
        html += '<hr /><div class="c">Thank you for dining with us.</div></div>';
        $('receiptBody').innerHTML = html;
        $('receiptModal').classList.add('open');
    }

    // ---------------------------------------------------------------- events
    $('tabs').addEventListener('click', function (e) {
        var b = e.target.closest('.tab'); if (!b) return;
        state.active = +b.getAttribute('data-cat'); renderTabs(); renderGrid();
    });
    $('grid').addEventListener('click', function (e) {
        var b = e.target.closest('.product'); if (!b) return;
        var id = +b.getAttribute('data-id');
        if (state.manage) toggleAvailability(id);
        else if (!b.disabled) add(id);
    });
    $('cartLines').addEventListener('click', function (e) {
        var b = e.target.closest('button[data-act]'); if (!b) return;
        var id = +b.closest('.line').getAttribute('data-id'), act = b.getAttribute('data-act');
        if (act === 'inc') change(id, 1); else if (act === 'dec') change(id, -1); else remove(id);
    });
    $('typeSeg').addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b) return;
        state.type = b.getAttribute('data-type');
        Array.prototype.forEach.call($('typeSeg').children, function (x) { x.classList.toggle('active', x === b); });
    });
    $('paySeg').addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b) return;
        state.pay = b.getAttribute('data-pay');
        showPay(); renderTotals();
    });
    $('disc').addEventListener('change', function () { state.disc = this.value; renderTotals(); });
    $('fee').addEventListener('input', function () { state.fee = parseFloat(this.value) || 0; renderTotals(); });
    $('bank').addEventListener('input', function () { state.bank = this.value; renderTotals(); });
    $('cash').addEventListener('input', function () { state.cash = parseFloat(this.value) || 0; renderTotals(); });
    document.querySelector('.quick').addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b) return;
        var amt = b.getAttribute('data-amt');
        state.cash = amt === 'exact' ? totals().total : +amt;
        $('cash').value = state.cash ? state.cash.toFixed(2) : '';
        renderTotals();
    });
    $('clearBtn').addEventListener('click', function () { if (cartKeys().length && confirm('Clear the current order?')) resetOrder(); });
    $('payBtn').addEventListener('click', checkout);
    $('printBtn').addEventListener('click', function () { window.print(); });
    $('closeReceipt').addEventListener('click', function () { $('receiptModal').classList.remove('open'); });
    $('cartFab').addEventListener('click', openCart);
    $('cartClose').addEventListener('click', closeCart);
    window.addEventListener('resize', function () { if (window.innerWidth > 900) closeCart(); });

    // ---------------------------------------------------------------- sold out mode
    function toggleAvailability(id) {
        fetch(POS.toggleUrl, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': token() },
            body: JSON.stringify({ productId: (find(id) || { productId: id }).productId })
        })
            .then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); })
            .then(function (d) {
                if (!d.success) { toast(d.message, 'error'); return; }
                toast(d.available ? 'Marked available.' : 'Marked Not available.');
                return loadMenu();
            })
            .catch(function () { toast('Could not update the item. Try again.', 'error'); });
    }

    $('manageBtn').addEventListener('click', function () {
        state.manage = !state.manage;
        document.body.classList.toggle('manage-mode', state.manage);
        $('manageNote').hidden = !state.manage;
        if (state.manage) closeCart();
        renderGrid();
    });

    // Shared with online.js
    window.CND = { toast: toast, token: token, esc: esc, peso: peso };

    showPay();
    renderCart();
    loadMenu();
    setInterval(function () { if (!document.hidden && !state.busy) loadMenu(); }, 15000);
    window.addEventListener('focus', function () { loadMenu(); });
})();
