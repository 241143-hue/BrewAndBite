const ready = new WeakSet();
let mapsPromise;

function renderIcons() {
    window.lucide?.createIcons();
}

const validationQueue = new WeakMap();
let fieldNumber = 0;

function notifyError(message) {
    document.querySelector('[data-validation-toast]')?.remove();
    const toast = document.createElement('div');
    toast.className = 'feedback feedback-error';
    toast.setAttribute('role', 'alert');
    toast.dataset.toast = '';
    toast.dataset.validationToast = '';
    const icon = document.createElement('span');
    icon.className = 'feedback-symbol';
    icon.setAttribute('aria-hidden', 'true');
    icon.textContent = '!';
    const text = document.createElement('span');
    text.textContent = message;
    const dismiss = document.createElement('button');
    dismiss.type = 'button';
    dismiss.dataset.dismiss = '';
    dismiss.setAttribute('aria-label', 'Dismiss');
    dismiss.textContent = '×';
    toast.append(icon, text, dismiss);
    document.body.append(toast);
}

function showFieldError(field, message) {
    if (!field.id) field.id = 'form-input-' + (++fieldNumber);
    const id = field.id + '-error';
    let error = document.getElementById(id);
    const descriptions = (field.getAttribute('aria-describedby') || '').split(/\s+/).filter(part => part && part !== id);
    if (message) {
        if (!error) {
            error = document.createElement('span');
            error.id = id;
            error.className = 'field-error field-feedback';
            error.dataset.fieldError = '';
            const label = field.closest('label');
            if (label?.parentElement.matches('.form-grid')) {
                const group = document.createElement('div');
                label.before(group);
                group.append(label, error);
            } else {
                (label || field.closest("[data-password-control]") || field).after(error);
            }
        }
        error.textContent = message;
        field.setAttribute('aria-invalid', 'true');
        descriptions.push(id);
    } else {
        error?.remove();
        field.removeAttribute('aria-invalid');
    }
    if (descriptions.length) field.setAttribute('aria-describedby', descriptions.join(' '));
    else field.removeAttribute('aria-describedby');
}

const customFields = [
    '[data-trim-required]', 'input[type="text"][required]', 'input:not([type])[required]',
    'textarea[required]', '[data-validate-phone]', '[data-confirm-password]',
    '[data-coupon-code]', '[data-discount-value]', '[data-report-end]', '[data-product-image]'
].join(', ');

function phoneProblem(value, typing = false) {
    if (!/^\+?[(). 0-9-]*$/.test(value))
        return 'Use digits and ordinary phone separators. A plus sign can only go at the start.';
    const digits = value.replace(/[^0-9]/g, '');
    const international = value.startsWith('+');
    const pakistanNumber = international && digits.startsWith('92') ? digits.slice(2)
        : !international && digits.startsWith('0092') ? digits.slice(4) : '';
    if (!international && digits.startsWith('03') && (digits.length > 11 || (!typing && digits.length < 11)))
        return 'Enter exactly 11 digits for a Pakistani mobile number starting with 03.';
    if (pakistanNumber.startsWith('03') ||
        (pakistanNumber.startsWith('3') && (pakistanNumber.length > 10 || (!typing && pakistanNumber.length < 10))))
        return 'After Pakistan’s country code, enter 10 mobile digits starting with 3.';
    if (digits.length > 15 || (!typing && digits.length < 7)) return 'Enter a phone number with 7 to 15 digits.';
    return '';
}

function fieldProblem(field) {
    const value = field.value.trim();
    if (field.required && field.value && !value &&
        field.matches('[data-trim-required], input[type="text"]:not([data-password]):not([data-confirm-password]), input:not([type]), textarea, [data-validate-phone]'))
        return 'This field is required.';
    if (field.matches('[data-validate-phone]') && value) return phoneProblem(value);
    if (field.matches('[data-confirm-password]') && field.value &&
        field.value !== field.form.querySelector('[data-password]').value)
        return 'The passwords do not match.';
    if (field.matches('[data-coupon-code]') && /[^a-zA-Z0-9-]/.test(value))
        return 'Use only letters, numbers and hyphens in the coupon code.';
    if (field.matches('[data-discount-value]') && field.valueAsNumber > 100 &&
        field.form.querySelector('[data-discount-kind]').value === 'Percent')
        return 'Enter a percentage discount of 100 or less.';
    if (field.matches('[data-report-end]')) {
        const days = (field.valueAsNumber - field.form.querySelector('[data-report-start]').valueAsNumber) / 86400000;
        if (days < 0) return 'Choose an end date on or after the start date.';
        if (days > 3660) return 'Choose a date range of up to ten years.';
    }
    if (field.matches('[data-product-image]') && field.files.length) {
        const file = field.files[0];
        if (file.size > 2000000) return 'Choose a picture up to 2 MB.';
        const isSupported = file.type && file.type !== 'application/octet-stream'
            ? ['image/jpeg', 'image/png'].includes(file.type)
            : /\.(jpe?g|png)$/i.test(file.name);
        if (!file.size || !isSupported)
            return 'Upload a JPEG or PNG image.';
    }
    return '';
}

function checkField(field) {
    if (field.willValidate && field.matches(customFields)) field.setCustomValidity(fieldProblem(field));
}

document.addEventListener('invalid', event => {
    const field = event.target;
    const form = field.form;
    if (!form || field.type === 'hidden' || !field.getClientRects().length) return;
    event.preventDefault();
    showFieldError(field, field.validationMessage);
    if (validationQueue.has(form)) return;
    validationQueue.set(form, field);
    setTimeout(() => {
        const first = validationQueue.get(form);
        validationQueue.delete(form);
        if (!first?.isConnected || first.validity.valid) return;
        notifyError('Correct the highlighted fields and try again.');
        first.focus();
    }, 0);
}, true);

for (const type of ['input', 'change', 'focusout']) {
    document.addEventListener(type, event => {
        const field = event.target;
        if (!field.form || !field.willValidate) return;
        checkField(field);
        const dependent = field.matches('[data-password]') ? '[data-confirm-password]'
            : field.matches('[data-discount-kind]') ? '[data-discount-value]'
            : field.matches('[data-report-start]') ? '[data-report-end]' : '';
        const related = dependent ? field.form.querySelector(dependent) : null;
        const hadError = field.hasAttribute('aria-invalid') || related?.hasAttribute('aria-invalid');
        if (related) {
            checkField(related);
            if (related.hasAttribute('aria-invalid'))
                showFieldError(related, related.validity.valid ? '' : related.validationMessage);
        }
        if (field.hasAttribute('aria-invalid')) {
            showFieldError(field, field.validity.valid ? '' : field.validationMessage);
        }
        else if (field.value && !field.validity.valid && (type !== 'input' ||
            (field.matches('[data-validate-phone]') && phoneProblem(field.value.trim(), true))))
            showFieldError(field, field.validationMessage);
        if (hadError && !field.form.querySelector('[aria-invalid="true"]')) {
            document.querySelector('[data-validation-toast]')?.remove();
            if (field.form.id === 'checkout-form') document.querySelector('[data-toast].feedback-error')?.remove();
        }
    });
}
document.addEventListener('submit', event => {
    const form = event.target;
    form.querySelectorAll(customFields).forEach(checkField);
    if (!form.reportValidity()) {
        event.preventDefault();
        event.stopImmediatePropagation();
    }
}, true);

document.addEventListener('submit', async event => {
    const form = event.target;
    const surface = form.closest('[data-cart-surface]');
    if (!surface || event.defaultPrevented) return;
    if (surface.getAttribute('aria-busy') === 'true') {
        event.preventDefault();
        return;
    }
    const submitter = event.submitter;
    if (!form.matches('[data-cart-form]') || !submitter) return;
    event.preventDefault();

    const body = new URLSearchParams(new FormData(form, submitter));
    const url = location.pathname + location.search;
    const productRegion = form.closest('.menu-product-actions');
    const restoreFocus = document.activeElement === submitter;
    surface.setAttribute('aria-busy', 'true');
    try {
        const response = await fetch(form.action, { method: 'POST', body });
        if (!surface.isConnected || location.pathname + location.search !== url) return;
        if (!response.ok) throw new Error('Cart update failed');
        const destination = new URL(response.url);
        if (destination.pathname === '/account') {
            location.assign('/account?returnUrl=' + encodeURIComponent(url));
            return;
        }
        const updated = new DOMParser().parseFromString(await response.text(), 'text/html');
        if (!surface.isConnected || location.pathname + location.search !== url) return;
        const updatedSurface = updated.querySelector('[data-cart-surface]');
        if (destination.pathname !== location.pathname || !updatedSurface ||
            (location.pathname === '/checkout' && !updatedSurface.querySelector('[data-cart-region="checkout-summary"]'))) {
            location.assign(destination);
            return;
        }

        const regions = new Map([...updatedSurface.querySelectorAll('[data-cart-region]')]
            .map(region => [region.dataset.cartRegion, region]));
        const draft = surface.querySelector('[data-cart-draft]')?.value;
        for (const region of surface.querySelectorAll('[data-cart-region]')) {
            if (region.matches('.menu-product-actions') && region !== productRegion) continue;
            const replacement = regions.get(region.dataset.cartRegion);
            if (replacement) region.replaceWith(replacement);
        }
        const couponInput = surface.querySelector('[data-cart-draft]');
        if (couponInput && draft !== undefined) couponInput.value = draft;
        const feedback = updated.querySelector('[data-toast]');
        if (feedback) {
            document.querySelectorAll('[data-toast]').forEach(toast => toast.remove());
            document.body.append(feedback);
        }
        if (restoreFocus && document.activeElement === document.body) {
            const control = submitter.dataset.cartControl === 'add' ? 'increase' : submitter.dataset.cartControl;
            const replacement = [...surface.querySelectorAll('[data-cart-form]')].find(item => item.action === form.action);
            (replacement?.querySelector(`[data-cart-control="${control}"]:enabled`) ||
                replacement?.querySelector('button:enabled') ||
                surface.querySelector('.cart-line h3 a, .empty a'))?.focus({ preventScroll: true });
        }
        renderIcons();
    } catch {
        if (surface.isConnected) notifyError('The cart could not refresh. Reload this page to check your quantities.');
    } finally {
        surface.removeAttribute('aria-busy');
    }
});

const authErrors = {
    'auth/invalid-credential': 'Check your email address and password.',
    'auth/invalid-login-credentials': 'Check your email address and password.',
    'auth/wrong-password': 'Check your email address and password.',
    'auth/user-not-found': 'Check your email address and password.',
    'auth/invalid-email': 'Enter a valid email address.',
    'auth/email-already-in-use': 'This email already has an account. Sign in or reset the password.',
    'auth/weak-password': 'Choose a stronger password.',
    'auth/password-does-not-meet-requirements': 'Your password does not meet the Firebase password requirements.',
    'auth/user-disabled': 'This account has been disabled.',
    'auth/too-many-requests': 'Too many attempts. Try again shortly.',
    'auth/popup-closed-by-user': 'The Google sign-in window was closed.',
    'auth/popup-blocked': 'Allow pop-ups for this site to continue with Google.',
    'auth/configuration-not-found': 'This sign-in method is currently unavailable.',
    'auth/operation-not-allowed': 'This sign-in method is currently unavailable.',
    'auth/network-request-failed': 'Check your connection and try again.'
};
let authSdk;
class AccountRequestError extends Error {
    constructor(message, code) {
        super(message);
        this.code = code;
    }
}

function loadAuth(form) {
    if (authSdk) return authSdk;
    const version = '12.6.0';
    authSdk = Promise.all([
        import(`https://www.gstatic.com/firebasejs/${version}/firebase-app.js`),
        import(`https://www.gstatic.com/firebasejs/${version}/firebase-auth.js`)
    ]).then(async ([app, auth]) => {
        const instance = app.initializeApp({
            apiKey: form.dataset.api, authDomain: form.dataset.domain,
            projectId: form.dataset.project, appId: form.dataset.app
        });
        const client = auth.getAuth(instance);
        if (form.dataset.emulator) auth.connectAuthEmulator(client, form.dataset.emulator, { disableWarnings: true });
        await auth.setPersistence(client, auth.inMemoryPersistence);
        await auth.signOut(client);
        return { auth, client };
    });
    return authSdk;
}

function setupAuth(form) {
    const message = form.querySelector('[data-auth-message]');
    const buttons = [...form.querySelectorAll('button')];
    const email = form.querySelector('[data-email]');
    const password = form.querySelector('[data-password]');
    const fullName = form.querySelector('[data-full-name]');
    const phone = form.querySelector('[data-phone]');
    const verifyButton = form.querySelector('[data-auth-action="verify"]');
    if (verifyButton) email.addEventListener('input', () => verifyButton.hidden = true);

    function show(text, error = false) {
        message.textContent = text;
        message.classList.toggle('field-error', error);
    }

    const sdk = loadAuth(form);
    sdk.catch(() => show('Account services could not be loaded. Try refreshing this page.', true));

    async function post(user, details) {
        const body = new URLSearchParams({
            ...details,
            token: await user.getIdToken(true),
            __RequestVerificationToken: form.elements.__RequestVerificationToken.value
        });
        const response = await fetch(form.action, { method: 'POST', body, credentials: 'same-origin' });
        const data = await response.json().catch(() => ({}));
        if (!response.ok) {
            const text = response.status === 429 ? 'Too many attempts. Try again shortly.'
                : data.message || 'Your request could not be completed. Try again.';
            throw new AccountRequestError(text, data.code);
        }
        return data;
    }

    async function register(auth, client, address) {
        let result;
        try {
            result = await auth.createUserWithEmailAndPassword(client, address, password.value);
        } catch (error) {
            if (error.code !== 'auth/email-already-in-use') throw error;
            // A previous attempt can create the Firebase identity before the profile is saved.
            result = await auth.signInWithEmailAndPassword(client, address, password.value);
            if (result.user.emailVerified)
                throw new AccountRequestError('This account is already verified. Sign in to continue.');
        }

        await post(result.user, { fullName: fullName.value.trim(), phone: phone.value.trim() });
        const next = new URL('/account', location.origin);
        next.searchParams.set('registered', 'true');
        if (form.elements.returnUrl.value) next.searchParams.set('returnUrl', form.elements.returnUrl.value);
        return next.href;
    }

    async function perform(action) {
        if (action !== 'google' && !email.reportValidity()) return;
        if ((action === 'login' || action === 'verify') && !password.reportValidity()) return;

        buttons.forEach(button => button.disabled = true);
        form.setAttribute('aria-busy', 'true');
        show('Working…');
        let firebase;
        let destination;
        try {
            firebase = await sdk;
            const { auth, client } = firebase;
            const address = email.value.trim();
            if (action === 'reset') {
                try { await auth.sendPasswordResetEmail(client, address); }
                catch (error) { if (error.code !== 'auth/user-not-found') throw error; }
                show('If this email has an account, a reset link will arrive shortly.');
                return;
            }
            if (action === 'register') {
                destination = await register(auth, client, address);
            } else {
                const result = action === 'google'
                    ? await auth.signInWithPopup(client, new auth.GoogleAuthProvider())
                    : await auth.signInWithEmailAndPassword(client, address, password.value);
                if (action === 'verify') {
                    if (result.user.emailVerified) {
                        show('Your email is already verified. Select Sign in to continue.');
                    } else {
                        await auth.sendEmailVerification(result.user);
                        show('Verification email sent. Check your inbox, then sign in.');
                    }
                    return;
                }
                const data = await post(result.user, { returnUrl: form.elements.returnUrl.value });
                destination = data.redirect;
            }
        } catch (error) {
            if (error instanceof AccountRequestError && error.code === 'email_verification_required' && verifyButton) {
                verifyButton.hidden = false;
                show(error.message + ' Select Resend verification email to get a link.', true);
                notifyError(error.message);
                return;
            }
            const problem = authErrors[error.code] || (error instanceof AccountRequestError
                ? error.message : 'That action could not be completed. Try again shortly.');
            const emailCodes = ['auth/invalid-email', 'auth/email-already-in-use', 'auth/user-disabled'];
            const passwordCodes = ['auth/weak-password', 'auth/password-does-not-meet-requirements',
                'auth/invalid-credential', 'auth/invalid-login-credentials', 'auth/wrong-password', 'auth/user-not-found'];
            const field = emailCodes.includes(error.code) ? email : passwordCodes.includes(error.code) ? password : null;
            if (field) showFieldError(field, problem);
            show('');
            notifyError(field ? 'Correct the highlighted field and try again.' : problem);
        } finally {
            if (firebase) await firebase.auth.signOut(firebase.client).catch(() => {});
            form.removeAttribute('aria-busy');
            buttons.forEach(button => button.disabled = false);
        }
        if (destination) location.assign(destination);
    }

    form.addEventListener('submit', event => { event.preventDefault(); perform(form.dataset.auth); });
    form.querySelectorAll('[data-auth-action]').forEach(button =>
        button.addEventListener('click', () => perform(button.dataset.authAction)));
    buttons.forEach(button => button.disabled = false);
}

function loadMaps(key) {
    if (!mapsPromise) {
        mapsPromise = new Promise((resolve, reject) => {
            const script = document.createElement('script');
            const timeout = setTimeout(() => reject(new Error('timeout')), 12000);
            window.brewMapsReady = () => { clearTimeout(timeout); resolve(window.google.maps); };
            window.gm_authFailure = () => {
                clearTimeout(timeout);
                reject(new Error('authentication'));
                document.dispatchEvent(new Event('brew:maps-failed'));
            };
            script.onerror = () => { clearTimeout(timeout); reject(new Error('network')); };
            script.async = true;
            const query = new URLSearchParams({ key, loading: 'async', callback: 'brewMapsReady', v: 'weekly' });
            script.src = `https://maps.googleapis.com/maps/api/js?${query}`;
            document.head.append(script);
        });
    }
    return mapsPromise;
}

let leafletPromise;
function loadLeaflet() {
    if (window.L) return Promise.resolve(window.L);
    if (!leafletPromise) {
        leafletPromise = new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = '/vendor/leaflet/leaflet.js';
            script.onload = () => window.L ? resolve(window.L) : reject(new Error('Map library unavailable'));
            script.onerror = () => { script.remove(); reject(new Error('Map library unavailable')); };
            document.head.append(script);
        }).catch(error => { leafletPromise = null; throw error; });
    }
    return leafletPromise;
}

function setupDelivery(box) {
    const form = box.closest('form');
    const type = form.elements.fulfillment;
    const address = form.elements.address;
    const latitude = form.elements.latitude;
    const longitude = form.elements.longitude;
    const panel = box.querySelector('[data-map]');
    const preview = box.querySelector('[data-pin-preview]');
    const centerButton = box.querySelector('[data-use-map-center]');
    const status = box.querySelector('[data-map-status]');
    const clear = box.querySelector('[data-clear-location]');
    const pointLabel = box.querySelector('[data-coordinates]');
    const externalMap = box.querySelector('[data-open-map]');
    let map, pin, geocoder, markerType, basicMap, basicPin;
    let manuallyPinned = false;
    let locationVersion = 0;

    function toggle() {
        box.hidden = type.value !== 'Delivery';
        const hint = form.querySelector('.checkout-delivery-hint');
        if (hint) hint.hidden = !box.hidden;
        address.required = !box.hidden;
        if (box.hidden) {
            address.setCustomValidity('');
            showFieldError(address, '');
        }
    }

    function show(text, error = false) {
        status.textContent = text;
        status.classList.toggle('field-error', error);
        if (error) notifyError(text);
    }

    function updateMapLink() {
        const query = latitude.value && longitude.value ? latitude.value + ',' + longitude.value : address.value.trim();
        externalMap.href = query ? 'https://www.google.com/maps/search/?api=1&query=' + encodeURIComponent(query) : 'https://www.google.com/maps';
    }

    function coordinates(point) {
        const lat = typeof point.lat === 'function' ? point.lat() : point.lat;
        const lng = typeof point.lng === 'function' ? point.lng() : point.lng;
        latitude.value = Number(lat).toFixed(6);
        longitude.value = Number(lng).toFixed(6);
        updateMapLink();
        clear.hidden = false;
        pointLabel.hidden = false;
        pointLabel.textContent = `Latitude ${latitude.value} · Longitude ${longitude.value}`;
        return { lat: Number(latitude.value), lng: Number(longitude.value) };
    }

    async function openPinMap(point, version) {
        try {
            const leaflet = await loadLeaflet();
            if (version !== locationVersion || box.hidden) return;
            panel.hidden = true;
            preview.hidden = false;
            centerButton.hidden = false;
            if (!basicMap) {
                basicMap = leaflet.map(preview, { worldCopyJump: true, scrollWheelZoom: false });
                const tiles = leaflet.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
                    maxZoom: 19,
                    attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>'
                });
                tiles.on('tileerror', () => {
                    preview.dataset.tilesUnavailable = 'true';
                });
                tiles.on('tileload', () => delete preview.dataset.tilesUnavailable);
                tiles.addTo(basicMap);
                basicMap.on('click', event => selectPin(event.latlng));
                basicMap.setView([20, 0], 2);
            }
            basicMap.invalidateSize({ pan: false });
            if (point) {
                basicMap.setView([point.lat, point.lng], 16);
                placeBasicMarker(point);
            }

            function placeBasicMarker(position) {
                if (basicPin) {
                    basicPin.setLatLng(position);
                    return;
                }
                basicPin = leaflet.marker(position, {
                    draggable: true, title: 'Delivery pin', alt: 'Delivery pin',
                    icon: leaflet.divIcon({ className: 'delivery-pin-marker', iconSize: [24, 30], iconAnchor: [12, 28] })
                }).addTo(basicMap);
                basicPin.on('dragend', () => selectPin(basicPin.getLatLng()));
            }

            function selectPin(position) {
                ++locationVersion;
                manuallyPinned = true;
                if (pin) pin.map = null;
                const selected = { lat: Math.max(-90, Math.min(90, position.lat)), lng: basicMap.wrapLatLng(position).lng };
                placeBasicMarker(coordinates(selected));
                show('Delivery pin saved. Make sure it matches your written address.');
            }

            centerButton.onclick = () => selectPin(basicMap.getCenter());
        } catch {
            if (version === locationVersion) show('The map could not be loaded. Use your written delivery address.', true);
        }
    }

    async function services() {
        const maps = await loadMaps(box.dataset.mapsKey);
        if (!geocoder) {
            const results = await Promise.all([maps.importLibrary('maps'), maps.importLibrary('marker'), maps.importLibrary('geocoding')]);
            markerType = results[1].AdvancedMarkerElement;
            geocoder = new results[2].Geocoder();
            return results[0].Map;
        }
        return (await maps.importLibrary('maps')).Map;
    }

    async function reverse(point, version) {
        try {
            const reply = await geocoder.geocode({ location: point });
            if (version !== locationVersion) return;
            const first = reply.results[0];
            if (first) {
                address.value = first.formatted_address;
                address.setCustomValidity('');
                showFieldError(address, '');
                updateMapLink();
                show('Location pinned. Confirm the address or drag the pin to adjust it.');
            } else show('Location pinned. Enter the street address manually.');
        } catch {
            if (version === locationVersion) show('Location pinned. Enter the street address manually.');
        }
    }

    async function renderPoint(point, resolveAddress, version) {
        const saved = coordinates(point);
        manuallyPinned = false;
        if (!box.dataset.mapsKey) {
            show('Coordinates saved. Check the pin against your delivery address.');
            await openPinMap(saved, version);
            return;
        }
        try {
            const Map = await services();
            if (version !== locationVersion) return;
            preview.hidden = true;
            centerButton.hidden = true;
            panel.hidden = false;
            if (!map) {
                map = new Map(panel, { center: saved, zoom: 16, mapId: box.dataset.mapId || 'DEMO_MAP_ID' });
                pin = new markerType({ map, position: saved, gmpDraggable: true, title: 'Delivery location' });
                pin.addListener('dragend', () => reverse(coordinates(pin.position), ++locationVersion));
            } else {
                pin.map = map;
                pin.position = saved;
                map.setCenter(saved);
            }
            if (resolveAddress) await reverse(saved, version);
            else show('Address found. Drag the pin to adjust the delivery location.');
        } catch {
            if (version === locationVersion) {
                show('Google Maps could not load. Use the delivery pin map and written address.');
                await openPinMap(saved, version);
            }
        }
    }

    box.querySelector('[data-pick-pin]').addEventListener('click', async () => {
        const version = ++locationVersion;
        const point = latitude.value && longitude.value ? { lat: Number(latitude.value), lng: Number(longitude.value) } : null;
        show('Click on the map or use its center to set your delivery pin.');
        await openPinMap(point, version);
    });
    box.querySelector('[data-locate]').addEventListener('click', () => {
        if (!navigator.geolocation) { show('Location is unavailable here. Enter your address manually.', true); return; }
        const version = ++locationVersion;
        show('Requesting your location…');
        navigator.geolocation.getCurrentPosition(
            ({ coords }) => { if (version === locationVersion) renderPoint({ lat: coords.latitude, lng: coords.longitude }, true, version); },
            error => {
                if (version !== locationVersion) return;
                show(error.code === 1 ? 'Location permission was denied. Enter your address manually.'
                    : error.code === 3 ? 'Location timed out. Try again or enter your address manually.'
                    : 'Your location could not be found. Enter your address manually.', true);
            },
            { enableHighAccuracy: true, timeout: 10000, maximumAge: 30000 });
    });

    box.querySelector('[data-find-address]')?.addEventListener('click', async () => {
        if (!address.value.trim()) {
            showFieldError(address, 'Enter an address to search.');
            show('Enter an address to search.', true);
            address.focus();
            return;
        }
        const version = ++locationVersion;
        show('Finding your address…');
        try {
            await services();
            const reply = await geocoder.geocode({ address: address.value.trim() });
            if (version !== locationVersion) return;
            const match = reply.results[0];
            if (!match) { show('No address found. Check the address or continue with manual entry.', true); return; }
            await renderPoint(match.geometry.location, false, version);
        } catch {
            if (version === locationVersion) show('The address could not be found on the map. You can still enter it manually.', true);
        }
    });

    function dropPin() {
        ++locationVersion;
        latitude.value = longitude.value = '';
        clear.hidden = true;
        pointLabel.hidden = true;
        if (pin) pin.map = null;
        if (basicPin) { basicPin.remove(); basicPin = null; }
        manuallyPinned = false;
        updateMapLink();
    }
    clear.addEventListener('click', () => {
        dropPin();
        show('Location pin cleared. Your written address will be used.');
    });
    address.addEventListener('input', () => {
        if (manuallyPinned) {
            ++locationVersion;
            updateMapLink();
            show('Delivery pin kept. Make sure it matches your written address.');
        } else {
            const hadPin = latitude.value !== '';
            dropPin();
            if (hadPin) show('Address changed. Find the updated address on the map or continue with manual entry.');
        }
    });
    document.addEventListener('brew:maps-failed', () => {
        panel.hidden = true;
        show('Google Maps could not load. Choose a pin on the map or enter your delivery address.', true);
    }, { once: true });
    type.addEventListener('change', toggle);
    if (latitude.value && longitude.value) coordinates({ lat: Number(latitude.value), lng: Number(longitude.value) });
    updateMapLink();
    toggle();
}

function bind() {
    renderIcons();
    document.querySelectorAll('[data-toggle-password]').forEach(button => button.disabled = false);
    for (const [selector, setup] of [['[data-auth]', setupAuth], ['[data-delivery]', setupDelivery]]) {
        document.querySelectorAll(selector).forEach(element => {
            if (ready.has(element)) return;
            ready.add(element);
            setup(element);
        });
    }
}

document.addEventListener('click', event => {
    const toggle = event.target.closest('[data-toggle-password]');
    if (toggle) {
        const field = document.getElementById(toggle.getAttribute('aria-controls'));
        if (!field) return;
        const revealed = field.type === 'password';
        const label = field.hasAttribute('data-confirm-password') ? 'confirm password' : 'password';
        field.type = revealed ? 'text' : 'password';
        toggle.setAttribute('aria-pressed', String(revealed));
        toggle.setAttribute('aria-label', (revealed ? 'Hide ' : 'Show ') + label);
        toggle.querySelector('[data-password-hidden]').hidden = revealed;
        toggle.querySelector('[data-password-visible]').hidden = !revealed;
        return;
    }
    if (event.target.closest('[data-print]')) window.print();
    event.target.closest('[data-dismiss]')?.closest('[data-toast]')?.remove();
});
document.addEventListener('submit', event => {
    const form = event.target;
    const confirmation = form.dataset.confirm ||
        (form.hasAttribute('data-status-form') && form.elements.status.value === 'Cancelled' ? 'Cancel this order and release its stock?' : '');
    if (confirmation && !window.confirm(confirmation)) event.preventDefault();
    if (form.id === 'checkout-form' && !event.defaultPrevented) {
        const button = form.querySelector('button[type=submit]');
        if (button) { button.disabled = true; button.textContent = 'Placing order…'; }
    }
});
window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    const button = document.querySelector('#checkout-form button[type=submit]');
    if (button) { button.disabled = false; button.textContent = 'Place order'; }
});
document.addEventListener('DOMContentLoaded', bind);
window.Blazor?.addEventListener('enhancedload', bind);
if (document.readyState !== 'loading') bind();
