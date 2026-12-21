/* Service worker: shows order alerts (Web Push). It does not cache anything, so pages are always fresh. */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

self.addEventListener('push', function (event) {
    var data = {};
    try { data = event.data ? event.data.json() : {}; }
    catch (e) { data = { title: "Chicks N' Drip", body: event.data ? event.data.text() : '' }; }

    event.waitUntil(self.registration.showNotification(data.title || 'New online order', {
        body: data.body || '',
        icon: '/images/icon-192.png',
        badge: '/images/icon-192.png',
        tag: data.tag || 'online-order',
        renotify: true,
        requireInteraction: true,
        vibrate: [300, 150, 300, 150, 300],
        data: { url: data.url || '/Pos?tab=online' }
    }));
});

self.addEventListener('notificationclick', function (event) {
    event.notification.close();
    var url = (event.notification.data && event.notification.data.url) || '/Pos?tab=online';
    event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
        for (var i = 0; i < list.length; i++) {
            var client = list[i];
            if ('navigate' in client) {
                return client.navigate(url).then(function (w) { return w ? w.focus() : undefined; });
            }
            if ('focus' in client) return client.focus();
        }
        return self.clients.openWindow(url);
    }));
});

self.addEventListener('fetch', function () { /* network only */ });
