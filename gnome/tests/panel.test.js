// Run with:  gjs -m gnome/tests/panel.test.js
import GLib from 'gi://GLib';
import System from 'system';

import {BrightnessPanel, BrightnessWriter} from '../brightness-tray@joshua-beatty.github.com/panel.js';

/** A monitor that records writes. Writes wait on `gate` when one is set. */
class FakeMonitor {
    constructor(name, value = 50) {
        this.name = name;
        this.value = value;
        this.writes = [];
        this.failReads = false;
        this.failWrites = false;
        this.gate = null;
    }

    async get() {
        if (this.failReads)
            throw new Error('no answer');
        return this.value;
    }

    async set(percent) {
        if (this.gate)
            await this.gate;
        if (this.failWrites)
            throw new Error('rejected');
        this.writes.push(percent);
        this.value = percent;
    }
}

function equal(actual, expected, what = 'value') {
    const a = JSON.stringify(actual);
    const e = JSON.stringify(expected);
    if (a !== e)
        throw new Error(`${what}: expected ${e}, got ${a}`);
}

const tests = {
    async 'no monitors gives an empty panel'() {
        const panel = new BrightnessPanel([]);
        equal(panel.isEmpty, true);
        equal(panel.monitors.length, 0);
        equal(panel.all, null);
    },

    async 'one monitor gets one slider and no All slider'() {
        const panel = new BrightnessPanel([new FakeMonitor('A')]);
        equal(panel.isEmpty, false);
        equal(panel.monitors.map(s => s.name), ['A']);
        equal(panel.all, null);
    },

    async 'several monitors get a slider each plus All'() {
        for (const count of [2, 3]) {
            const monitors = Array.from({length: count}, (_, i) => new FakeMonitor(`M${i}`));
            const panel = new BrightnessPanel(monitors);
            equal(panel.monitors.length, count);
            equal(panel.all?.name, 'All monitors');
        }
    },

    async 'refresh reads each monitor and puts All at the average without writing'() {
        const a = new FakeMonitor('A', 20);
        const b = new FakeMonitor('B', 71);
        const panel = new BrightnessPanel([a, b]);
        await panel.refresh();
        equal(panel.monitors.map(s => s.value), [20, 71]);
        equal(panel.all.value, 46, 'average of 20 and 71, rounded');
        equal([a.writes, b.writes], [[], []], 'writes');
    },

    async 'moving All sets every monitor to the same value'() {
        const a = new FakeMonitor('A', 20);
        const b = new FakeMonitor('B', 70);
        const panel = new BrightnessPanel([a, b]);
        await panel.refresh();
        panel.all.setFromUser(35);
        await panel.writesIdle();
        equal([a.writes, b.writes], [[35], [35]], 'writes');
        equal(panel.monitors.map(s => s.value), [35, 35]);
    },

    async 'moving one monitor writes only that monitor and moves the All thumb'() {
        const a = new FakeMonitor('A', 20);
        const b = new FakeMonitor('B', 70);
        const panel = new BrightnessPanel([a, b]);
        await panel.refresh();
        panel.monitors[0].setFromUser(40);
        await panel.writesIdle();
        equal([a.writes, b.writes], [[40], []], 'writes');
        equal(panel.all.value, 55);
    },

    async 'a monitor that stops answering is marked failed until it answers again'() {
        const a = new FakeMonitor('A', 20);
        const panel = new BrightnessPanel([a]);
        a.failReads = true;
        await panel.refresh();
        equal(panel.monitors[0].failed, true);
        a.failReads = false;
        await panel.refresh();
        equal(panel.monitors[0].failed, false);
    },

    async 'a failed write marks the slider failed, and the next good one clears it'() {
        const a = new FakeMonitor('A', 20);
        const panel = new BrightnessPanel([a]);
        a.failWrites = true;
        panel.monitors[0].setFromUser(30);
        await panel.writesIdle();
        equal(panel.monitors[0].failed, true);
        a.failWrites = false;
        panel.monitors[0].setFromUser(31);
        await panel.writesIdle();
        equal(panel.monitors[0].failed, false);
    },

    async 'slider changes call onChanged'() {
        const a = new FakeMonitor('A', 20);
        const b = new FakeMonitor('B', 20);
        const panel = new BrightnessPanel([a, b]);
        let one = 0, all = 0;
        panel.monitors[0].onChanged = () => one++;
        panel.all.onChanged = () => all++;
        panel.monitors[0].setFromUser(40);
        equal([one, all], [1, 1]);
        panel.monitors[0].setFromUser(40);
        equal([one, all], [1, 1], 'unchanged value');
        await panel.writesIdle();
    },

    async 'refresh skips a monitor with a write in flight'() {
        const a = new FakeMonitor('A', 20);
        const panel = new BrightnessPanel([a]);
        let open;
        a.gate = new Promise(resolve => (open = resolve));
        panel.monitors[0].setFromUser(80);
        await panel.refresh();
        equal(panel.monitors[0].value, 80, 'thumb stays where the user put it');
        open();
        await panel.writesIdle();
        equal(a.writes, [80]);
    },

    async 'refresh does not trust a read made just after a write'() {
        const a = new FakeMonitor('A', 20);
        let clock = 1000;
        const panel = new BrightnessPanel([a], 'All monitors', () => clock);
        panel.monitors[0].setFromUser(80);
        await panel.writesIdle();
        a.value = 20; // the monitor still reports the old value
        clock += 1000;
        await panel.refresh();
        equal(panel.monitors[0].value, 80, 'one second after the write');
        clock += 3000;
        await panel.refresh();
        equal(panel.monitors[0].value, 20, 'once the monitor has settled');
    },

    async 'writer sends a requested value'() {
        const a = new FakeMonitor('A');
        const writer = new BrightnessWriter(a);
        writer.request(42);
        equal(writer.busy, true);
        await writer.idle;
        equal(a.writes, [42]);
        equal(writer.busy, false);
    },

    async 'writer keeps only the newest value while a write is in flight'() {
        const a = new FakeMonitor('A');
        let open;
        a.gate = new Promise(resolve => (open = resolve));
        const writer = new BrightnessWriter(a);
        writer.request(10);
        for (const value of [20, 30, 40, 50])
            writer.request(value);
        open();
        await writer.idle;
        equal(a.writes, [10, 50]);
    },

    async 'writer reports each result'() {
        const a = new FakeMonitor('A');
        const results = [];
        const writer = new BrightnessWriter(a, ok => results.push(ok));
        a.failWrites = true;
        writer.request(10);
        await writer.idle;
        a.failWrites = false;
        writer.request(20);
        await writer.idle;
        equal(results, [false, true]);
    },

    async 'writer clamps values to 0 through 100'() {
        const a = new FakeMonitor('A');
        const writer = new BrightnessWriter(a);
        writer.request(-5);
        await writer.idle;
        writer.request(250);
        await writer.idle;
        equal(a.writes, [0, 100]);
    },
};

const loop = new GLib.MainLoop(null, false);
let failures = 0;
(async () => {
    for (const [name, test] of Object.entries(tests)) {
        try {
            await test();
            print(`ok    ${name}`);
        } catch (error) {
            failures++;
            print(`FAIL  ${name}\n      ${error.message}`);
        }
    }
    print(`\n${Object.keys(tests).length - failures} passed, ${failures} failed`);
    loop.quit();
})();
loop.run();
System.exit(failures ? 1 : 0);
