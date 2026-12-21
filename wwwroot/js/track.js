(function () {
    'use strict';

    var $ = function (id) { return document.getElementById(id); };
    var peso = function (n) { return '\u20B1' + Number(n).toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); };
    var esc = function (s) {
        return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    };

    var INDEX = { Waiting: 0, Preparing: 1, OnTheWay: 2, Delivered: 3 };
    var MESSAGES = {
        Waiting: 'We received your order. Waiting for the shop to confirm it.',
        Preparing: 'Your food is being prepared.',
        OnTheWay: 'Your order is on the way. Please keep your phone nearby.',
        Delivered: 'Delivered. Enjoy your meal!',
        Cancelled: 'This order was cancelled. Please contact the shop if you have questions.'
    };
    var baseTitle = document.title;
    var timer = null;
    var lastStatus = null;

    function render(d) {
        $('orderId').textContent = d.number;
        $('placedAt').textContent = 'Placed ' + d.placedAt;
        $('statusMsg').textContent = MESSAGES[d.status] || '';

        var cur = INDEX[d.status];
        var steps = $('steps');
        steps.classList.toggle('cancelled', d.status === 'Cancelled');
        Array.prototype.forEach.call(steps.children, function (el) {
            var i = INDEX[el.getAttribute('data-step')];
            el.classList.remove('done', 'current');
            if (cur === undefined) return;
            if (cur === 3 || i < cur) el.classList.add('done');
            else if (i === cur) el.classList.add('current');
        });

        var note = $('finalNote');
        if (d.status === 'Delivered' || d.status === 'Cancelled') {
            note.hidden = false;
            note.className = 'final-note ' + (d.status === 'Delivered' ? 'ok' : 'bad');
            note.innerHTML = '<span class="material-symbols-outlined">' + (d.status === 'Delivered' ? 'check_circle' : 'cancel') + '</span>' +
                (d.status === 'Delivered' ? 'Delivered at ' : 'Cancelled at ') + esc(d.updatedAt);
        } else {
            note.hidden = true;
        }

        $('tItems').innerHTML = d.items.map(function (i) {
            return '<div class="t-item"><span>' + i.qty + ' x ' + esc(i.name) + '</span><span>' + peso(i.total) + '</span></div>';
        }).join('');
        $('tSub').textContent = peso(d.subtotal);
        $('tFeeRow').hidden = !(d.fee > 0);
        $('tFee').textContent = peso(d.fee);
        $('tTotal').textContent = peso(d.total);

        var pay = d.payment === 'Cash'
            ? 'Cash on delivery. You will pay ' + peso(d.cash) + (d.change > 0 ? ' (change ' + peso(d.change) + ')' : ' (exact amount)')
            : 'GCash' + (d.reference ? ', reference ' + esc(d.reference) : '');
        $('tMeta').innerHTML =
            '<div><span class="material-symbols-outlined">person</span>' + esc(d.name) + '</div>' +
            '<div><span class="material-symbols-outlined">location_on</span>' + esc(d.address) + '</div>' +
            (d.notes ? '<div><span class="material-symbols-outlined">sticky_note_2</span>' + esc(d.notes) + '</div>' : '') +
            '<div><span class="material-symbols-outlined">payments</span>' + pay + '</div>';

        if (lastStatus !== null && lastStatus !== d.status) {
            if (navigator.vibrate) navigator.vibrate([200, 100, 200]);
            document.title = (MESSAGES[d.status] ? '\u25CF ' : '') + baseTitle;
        }
        lastStatus = d.status;

        // Nothing more will change once the order is finished.
        if ((d.status === 'Delivered' || d.status === 'Cancelled') && timer) { clearInterval(timer); timer = null; }
    }

    function refresh() {
        fetch(TRACK.statusUrl, { cache: 'no-store' })
            .then(function (r) {
                if (r.status === 404) throw new Error('missing');
                if (!r.ok) throw new Error('http');
                return r.json();
            })
            .then(render)
            .catch(function (e) {
                if (e.message === 'missing') {
                    $('statusMsg').textContent = 'We could not find this order. Check the link you were given.';
                    if (timer) { clearInterval(timer); timer = null; }
                }
            });
    }

    refresh();
    timer = setInterval(function () { if (!document.hidden) refresh(); }, 5000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) refresh(); });
})();
