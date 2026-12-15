// Run with node --test tests/Glimbar.Tests/OfflinePageScripts.test.mjs. No browser or npm packages.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { setImmediate } from 'node:timers/promises';
import { runInNewContext } from 'node:vm';

function script(file, name) {
	const source = readFileSync(new URL(`../../src/Glimbar.Core/${file}.cs`, import.meta.url), 'utf8');
	const body = source.split(`const string ${name} = """`)[1].split('""";')[0];
	return body.trim();
}

const shim = script('Clipboard/ExtensionWorkerPatcher', 'ShimSource');
const page = script('UiSupport/PhonePageResources', 'Script');
const a = 'https://one.invalid/';
const b = 'https://two.invalid/';

function extension(onCreate) {
	const calls = [], listeners = [], timers = new Set();
	const runtime = {};
	const tabs = {
		create(options, respond) {
			assert.equal(this, tabs);
			calls.push({ options, respond });
			onCreate?.(tabs, calls.length);
		},
		onCreated: { addListener(listener) { listeners.push(listener); } },
	};
	const context = {
		chrome: { tabs, runtime }, URL,
		setTimeout(fire, delay) { assert.equal(delay, 5000); timers.add(fire); return fire; },
		clearTimeout(fire) { timers.delete(fire); },
	};
	runInNewContext(shim, context);
	runInNewContext(shim, context);
	assert.equal(listeners.length, 1);
	return { tabs, calls, runtime, emit: listeners[0], timers };
}

test('missing native IDs serialize requests and ignore reversed or unrelated events', async () => {
	const { tabs, calls, emit, timers } = extension();
	const first = tabs.create({ url: a, windowId: 5 });
	const callbacks = [];
	assert.equal(tabs.create({ url: b }, tab => callbacks.push(tab)), undefined);
	assert.equal(calls.length, 1);
	calls[0].respond();
	emit({ id: 2, url: b, windowId: 5 });
	emit({ id: 3, url: a, windowId: 4 });
	emit({ id: 4, windowId: 5 });
	emit({ url: a, windowId: 5 });
	await setImmediate();
	assert.equal(calls.length, 1);
	emit({ id: 1, pendingUrl: a, windowId: 5 });
	assert.equal((await first).id, 1);
	await setImmediate();
	assert.equal(calls[1].options.url, b);
	emit({ id: 9, url: b });
	calls[1].respond();
	emit({ id: 10, url: b });
	await setImmediate();
	assert.deepEqual(callbacks.map(tab => tab.id), [9]);
	assert.equal(timers.size, 0);
});

test('reentrant creates keep the original options and wait for the current request', async () => {
	const options = { url: b, openerTabId: 7 };
	let nested;
	const { tabs, calls, emit } = extension((api, count) => {
		if (count === 1) nested = api.create(options);
	});
	const first = tabs.create({ url: a });
	options.url = a;
	assert.equal(calls.length, 1);
	calls[0].respond({ id: 10 });
	assert.equal((await first).id, 10);
	await setImmediate();
	assert.equal(calls[1].options.url, b);
	calls[1].respond();
	emit({ id: 11, url: b, openerTabId: 8 });
	emit({ id: 12, url: b, openerTabId: 7 });
	assert.equal((await nested).id, 12);
});

test('native ID wins over an earlier matching event for promises and callbacks', async () => {
	const { tabs, calls, emit, timers } = extension();
	const first = tabs.create({ url: a });
	emit({ id: 9, url: a });
	calls[0].respond({ id: 17 });
	assert.equal((await first).id, 17);
	const callbacks = [];
	tabs.create({}, tab => callbacks.push(tab.id));
	await setImmediate();
	emit({ id: 18, url: a });
	calls[1].respond({ id: 19 });
	await setImmediate();
	assert.deepEqual(callbacks, [19]);
	assert.equal(timers.size, 0);
});

test('a late event for an already returned ID cannot satisfy a second create of the same URL', async () => {
	const { tabs, calls, emit } = extension();
	const first = tabs.create({ url: a });
	const second = tabs.create({ url: a });
	calls[0].respond({ id: 20 });
	assert.equal((await first).id, 20);
	await setImmediate();
	calls[1].respond();
	emit({ id: 20, url: a });
	emit({ id: 21, url: a });
	assert.equal((await second).id, 21);
});

test('ambiguous matches and timeouts never pick an arbitrary tab or block the queue', async () => {
	const { tabs, calls, emit, timers } = extension();
	const first = tabs.create({ url: a });
	emit({ id: 1, url: a });
	emit({ id: 2, url: a });
	calls[0].respond();
	assert.equal(await first, undefined);
	const callbacks = [];
	tabs.create({}, value => callbacks.push(value));
	const last = tabs.create({ url: b });
	await setImmediate();
	emit({ id: 3 });
	assert.equal(timers.size, 1);
	[...timers][0]();
	await setImmediate();
	calls[1].respond({ id: 4 });
	calls[2].respond();
	emit({ id: 5, url: a });
	emit({ id: 6, url: b });
	assert.equal((await last).id, 6);
	assert.deepEqual(callbacks, [undefined]);
	assert.equal(timers.size, 0);
});

test('native errors override early events and subsequent calls still work', async () => {
	const { tabs, calls, runtime, emit, timers } = extension();
	const failed = tabs.create({ url: a });
	const next = tabs.create({ url: b });
	emit({ id: 1, url: a });
	runtime.lastError = { message: 'failed' };
	calls[0].respond();
	delete runtime.lastError;
	await assert.rejects(failed, /failed/);
	await setImmediate();
	calls[1].respond({ id: 2 });
	assert.equal((await next).id, 2);
	assert.equal(timers.size, 0);
});

test('phone polls keep unchanged rows, copy the selected full text and clear disabled sharing', async () => {
	const copies = [], urls = [];
	let click, ask, response, selection;
	function element() {
		return {
			children: [], classList: { add() {}, remove() {} }, setAttribute() {},
			appendChild(child) { this.children.push(child); child.parentNode = this; },
			remove() { this.parentNode.children = this.parentNode.children.filter(c => c !== this); },
			querySelector(selector) { return this.children.find(c => '.' + c.className === selector); },
			closest(selector) { return '.' + this.className === selector ? this : null; },
			focus() {}, select() {}, blur() {},
			setSelectionRange(start, end) { selection = this.value.slice(start, end); },
		};
	}
	const box = element();
	box.getAttribute = () => '1';
	box.querySelectorAll = () => box.children;
	const document = {
		documentElement: {}, getElementById: id => id === 'clips' ? box : null,
		addEventListener(type, handler) { if (type === 'click') click = handler; },
		createElement: element, querySelectorAll: () => [],
		execCommand(command) { assert.equal(command, 'copy'); copies.push(selection); return true; },
	};
	async function fetch(url) { urls.push(url); return response; }
	runInNewContext(page, { document, window: { fetch, JSON }, navigator: {}, fetch,
		setTimeout(fn, ms) { if (ms !== 1600) ask = fn; } });
	async function poll(version, clips, status = 200) {
		response = { status, ok: status === 200, headers: { get: () => version }, json: async () => clips };
		const fire = ask;
		ask = undefined;
		fire();
		await setImmediate();
	}
	const prefix = '文'.repeat(19_999);
	await poll('2', [prefix + '甲', prefix + '乙']);
	assert.equal(urls[0], 'clips?since=1');
	const second = box.children[1];
	assert.equal(second.children[0].textContent, prefix.slice(0, 320) + '…');
	await poll('2', null);
	assert.equal(box.children[1], second);
	click({ target: second.querySelector('.copy') });
	await poll('3', [prefix + '丙']);
	click({ target: box.children[0].querySelector('.copy') });
	assert.deepEqual(copies, [prefix + '乙', prefix + '丙']);
	await poll('4', []);
	assert.equal(box.children.length, 0);
	assert.equal(box.hidden, true);
	await poll('5', ['new']);
	assert.equal(box.hidden, false);
	await poll(null, null, 404);
	assert.equal(box.children.length, 0);
	assert.equal(ask, undefined);
	assert.deepEqual(urls.slice(1), ['clips?since=2', 'clips?since=2', 'clips?since=3', 'clips?since=4', 'clips?since=5']);
});
