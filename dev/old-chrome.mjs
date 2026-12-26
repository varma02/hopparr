// Drives a Chrome that is too old for Playwright, through its DevTools protocol, as dev/tv-check.sh starts it.
import { writeFileSync } from 'node:fs';

export const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

const KEYS = { ArrowDown: 40, ArrowUp: 38, ArrowLeft: 37, ArrowRight: 39, Enter: 13, Back: 461 };

/** Undefined when Chrome does not answer: now and then, Chrome 53 is stuck from its start on. */
export async function connect(port) {
    for (let i = 0; i < 4; i++) {
        const page = await Promise.race([attach(port).catch(() => {}), sleep(5000)]);
        if (page && await Promise.race([page.evaluate(() => true), sleep(3000)])) return page;
        page?.close();
    }
    return undefined;
}

async function attach(port) {
    let target;
    for (let i = 0; i < 8 && !target; i++) {
        target = await fetch(`http://127.0.0.1:${port}/json`, { signal: AbortSignal.timeout(2000) }).then(r => r.json()).then(all => all.find(t => t.type === 'page')).catch(() => {});
        if (!target) await sleep(500);
    }
    if (!target) return undefined;
    const socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = reject; });
    const waiting = new Map(), errors = [], requests = [];
    socket.onmessage = ({ data }) => {
        const { id, method, params, result, error } = JSON.parse(data);
        if (id) waiting.get(id)(error ? Promise.reject(new Error(error.message)) : result);
        if (method === 'Runtime.exceptionThrown') errors.push(`${params.exceptionDetails.text} ${params.exceptionDetails.exception?.description ?? ''} ${params.exceptionDetails.url ?? ''}`);
        if (method === 'Network.requestWillBeSent') requests.push(`${params.request.method} ${params.request.url}`);
    };
    const send = (method, params = {}) => new Promise(resolve => {
        waiting.set(waiting.size + 1, resolve);
        socket.send(JSON.stringify({ id: waiting.size, method, params }));
    });
    /** Runs a function in the page. It is sent as text, so it must not use anything that Chrome 53 lacks. */
    const evaluate = (work, ...values) => run(`(${work})(${values.map(value => JSON.stringify(value)).join()})`);
    const run = async expression => {
        const { result, exceptionDetails } = await send('Runtime.evaluate', { expression, returnByValue: true });
        if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
        return result.value;
    };
    /** For a function that returns a promise. Chrome 53 can wait for one itself, but then now and then never answers. */
    const resolve = async (work, ...values) => {
        await run(`window.resolved = undefined; (${work})(${values.map(value => JSON.stringify(value)).join()}).then(value => { window.resolved = { value }; }); 0`);
        await until(() => window.resolved);
        return evaluate(() => window.resolved.value);
    };
    const until = async (work, ...values) => {
        for (const end = Date.now() + 10_000; Date.now() < end; await sleep(100)) {
            if (await run(`!!(${work})(${values.map(value => JSON.stringify(value)).join()})`)) return true;
        }
        return false;
    };
    const press = async (key, times = 1) => {
        for (let i = 0; i < times; i++) {
            const pressed = { key, code: key, windowsVirtualKeyCode: KEYS[key], nativeVirtualKeyCode: KEYS[key] };
            await send('Input.dispatchKeyEvent', { type: 'rawKeyDown', ...pressed });
            if (key === 'Enter') await send('Input.dispatchKeyEvent', { type: 'char', ...pressed, text: '\r' });
            await send('Input.dispatchKeyEvent', { type: 'keyUp', ...pressed });
            await sleep(150);
        }
    };
    const type = async (text, pause = 50) => {
        for (const letter of text) {
            await send('Input.dispatchKeyEvent', { type: 'char', text: letter });
            await sleep(pause);
        }
    };
    const shot = async file => writeFileSync(file, Buffer.from((await send('Page.captureScreenshot')).data, 'base64'));
    for (const domain of ['Runtime', 'Page', 'Network']) void send(`${domain}.enable`);
    return { send, evaluate, resolve, until, press, type, shot, errors, requests, open: url => send('Page.navigate', { url }), close: () => socket.close() };
}
