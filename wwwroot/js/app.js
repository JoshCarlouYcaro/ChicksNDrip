(function () {
    'use strict';

    // Mobile admin menu.
    var toggle = document.getElementById('menuToggle');
    var sidebar = document.getElementById('sidebar');
    if (toggle && sidebar) {
        toggle.addEventListener('click', function () {
            var open = sidebar.classList.toggle('open');
            toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
        });
    }

    // Label every table cell with its column heading so tables become readable cards on phones.
    Array.prototype.forEach.call(document.querySelectorAll('table.table'), function (table) {
        var heads = Array.prototype.map.call(table.querySelectorAll('thead th'), function (th) { return th.textContent.trim(); });
        Array.prototype.forEach.call(table.querySelectorAll('tbody tr, tfoot tr'), function (tr) {
            var col = 0;
            Array.prototype.forEach.call(tr.children, function (td) {
                var label = heads[col];
                if (label) td.setAttribute('data-label', label);
                col += td.colSpan || 1;
            });
        });
    });
})();

// Shared "type REMOVE to delete" dialog. Any element with data-remove opens it.
(function () {
    'use strict';

    var modal = document.getElementById('removeModal');
    if (!modal) return;

    var form = document.getElementById('removeForm');
    var input = document.getElementById('removeConfirm');
    var submit = document.getElementById('removeSubmit');
    var LABELS = { SubCategory: 'Sub-category', OptionGroup: 'Size list', OptionGroupItem: 'Size', ProductOption: 'Size', StockPool: 'Shared stock', Order: 'Sales record', Product: 'Product', Category: 'Category', Expense: 'Expense', User: 'User account' };

    function open(button) {
        var kind = button.getAttribute('data-kind') || '';
        document.getElementById('removeKind').value = kind;
        document.getElementById('removeId').value = button.getAttribute('data-id') || '';
        document.getElementById('removeReturn').value = window.location.pathname + window.location.search;
        document.getElementById('removeKindLabel').textContent = LABELS[kind] || 'Record';
        document.getElementById('removeName').textContent = button.getAttribute('data-name') || '';
        document.getElementById('removeNote').textContent = button.getAttribute('data-note') || '';
        document.getElementById('removeTitle').textContent = 'Remove ' + (LABELS[kind] || 'record').toLowerCase();
        document.getElementById('removeReason').value = '';
        input.value = '';
        submit.disabled = true;
        modal.classList.add('open');
        window.setTimeout(function () { input.focus(); }, 40);
    }

    function close() { modal.classList.remove('open'); }

    document.addEventListener('click', function (e) {
        var trigger = e.target.closest('[data-remove]');
        if (trigger) { e.preventDefault(); open(trigger); return; }
        if (e.target === modal || e.target.closest('[data-remove-close]')) close();
    });

    // The button only unlocks when the text is exactly REMOVE (capital letters). The server checks it again.
    input.addEventListener('input', function () { submit.disabled = input.value !== 'REMOVE'; });

    form.addEventListener('submit', function (e) {
        if (input.value !== 'REMOVE') { e.preventDefault(); submit.disabled = true; return; }
        submit.disabled = true; // stop double submits
    });

    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') close(); });
})();
