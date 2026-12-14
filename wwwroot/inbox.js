const find = id => document.getElementById(id);
const form = find('access');
const info = find('info');
const statusFilter = find('status');
const dates = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
let operator = null;
let refreshSequence = 0;

function lock() {
    operator = null;
    refreshSequence++;
    find('inbox').hidden = true;
    find('lock').hidden = true;
    form.hidden = false;
    form.reset();
    find('receipts').replaceChildren();
}

async function request(path, method = 'GET') {
    const current = operator;
    const response = await fetch(path, { method, headers: { 'X-Inbox-Key': current.key } });
    if (current !== operator) return null;
    if (response.status === 401) {
        lock();
        throw new Error('The operator key was not accepted.');
    }
    if (!response.ok) throw new Error('The request could not be completed.');
    return response;
}

async function review(id, button) {
    info.textContent = '';
    button.disabled = true;
    try {
        const response = await request('/api/inbox/' + encodeURIComponent(id) + '/review', 'POST');
        if (!response) return;
        await refresh();
        info.textContent = 'Delivery marked reviewed.';
    } catch (error) {
        info.textContent = error.message;
    } finally {
        button.disabled = false;
    }
}

async function refresh() {
    const sequence = ++refreshSequence;
    const params = new URLSearchParams({ take: '100' });
    if (statusFilter.value) params.set('reviewed', statusFilter.value);
    const response = await request('/api/inbox?' + params);
    if (!response) return;
    const rows = await response.json();
    if (sequence !== refreshSequence) return;
    const target = find('receipts');
    target.replaceChildren();
    for (const receipt of rows) {
        const row = target.insertRow();
        row.insertCell().textContent = receipt.deliveryId;
        row.insertCell().textContent = receipt.eventType;
        row.insertCell().textContent = dates.format(new Date(receipt.receivedAt));
        const badge = document.createElement('span');
        badge.className = 'badge';
        badge.textContent = receipt.reviewedAt ? 'Reviewed' : 'Awaiting review';
        row.insertCell().append(badge);
        const actions = row.insertCell();
        if (!receipt.reviewedAt) {
            const button = document.createElement('button');
            button.textContent = 'Mark reviewed';
            button.addEventListener('click', () => review(receipt.deliveryId, button));
            actions.append(button);
        }
    }
    if (!rows.length) {
        const cell = target.insertRow().insertCell();
        cell.colSpan = 5;
        cell.textContent = 'No deliveries match this filter.';
    }
    find('count').textContent = 'Showing ' + rows.length + ' most recent matching deliveries';
}

form.addEventListener('submit', async event => {
    event.preventDefault();
    const button = form.querySelector('button');
    button.disabled = true;
    const current = { key: new FormData(form).get('key') };
    operator = current;
    info.textContent = '';
    try {
        await refresh();
        if (operator !== current) return;
        form.reset();
        form.hidden = true;
        find('inbox').hidden = false;
        find('lock').hidden = false;
    } catch (error) {
        lock();
        info.textContent = error.message;
    } finally {
        button.disabled = false;
    }
});
find('lock').addEventListener('click', () => {
    lock();
    info.textContent = 'Inbox locked.';
});
for (const [element, event] of [[statusFilter, 'change'], [find('refresh'), 'click']]) {
    element.addEventListener(event, () => refresh().catch(error => { info.textContent = error.message; }));
}

fetch('/api/status', { cache: 'no-store' }).then(async response => {
    if (response.status === 503) {
        const { message } = await response.json();
        info.textContent = message;
        form.hidden = true;
    }
}).catch(() => {
    info.textContent = 'The inbox could not check its setup. Refresh to try again.';
});
