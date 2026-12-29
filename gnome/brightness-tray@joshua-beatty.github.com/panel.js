// The slider rules, with no GNOME Shell or I2C in them so they can be tested with plain
// gjs. This is the same behaviour as BrightnessTray.Core in the Windows app.
//
// A monitor here is any object with:
//   name: string
//   initial?: number                brightness already known, to show before any read
//   get(): Promise<number>          brightness 0 to 100, rejects if the monitor is silent
//   set(percent): Promise<void>     rejects if the write fails

// Some monitors keep reporting the old brightness for a second or two after a write
// (seen on a Samsung LS28AG700N), so a read that soon after one is not trusted.
const SETTLE_MS = 3000;

function clamp(value) {
    return Math.max(0, Math.min(100, Math.round(value)));
}

/** One slider: a monitor, or the "All monitors" slider. */
export class SliderModel {
    constructor(name) {
        this.name = name;
        this._value = 0;
        this._failed = false;
        // Set by the UI: called whenever value or failed changes, however it changed.
        this.onChanged = null;
        // Set by the panel: called only when the user moved the slider.
        this._userChanged = null;
    }

    get value() {
        return this._value;
    }

    /** True when the last read or write to the monitor failed. */
    get failed() {
        return this._failed;
    }

    /** Call when the user moves the slider. */
    setFromUser(value) {
        value = clamp(value);
        if (value === this._value)
            return;
        this._value = value;
        this.onChanged?.();
        this._userChanged?.(value);
    }

    /** Moves the thumb without telling the monitor. */
    _setSilently(value) {
        value = clamp(value);
        if (value === this._value)
            return;
        this._value = value;
        this.onChanged?.();
    }

    _setFailed(failed) {
        if (failed === this._failed)
            return;
        this._failed = failed;
        this.onChanged?.();
    }
}

/**
 * Sends brightness values to one monitor. DDC writes are slow, so while one is in
 * flight only the newest requested value is kept; older ones are dropped.
 */
export class BrightnessWriter {
    constructor(monitor, onResult = null, now = Date.now) {
        this._monitor = monitor;
        this._onResult = onResult;
        this._now = now;
        this._lastWrite = -Infinity;
        this._pending = null;
        this._running = false;
        this._idle = Promise.resolve();
    }

    /** True while a write is in flight or queued. */
    get busy() {
        return this._running;
    }

    /** True while the monitor may not yet report what was last written to it. */
    get settling() {
        return this._running || this._now() - this._lastWrite < SETTLE_MS;
    }

    /** Resolves when every value requested so far has been sent or dropped. */
    get idle() {
        return this._idle;
    }

    request(percent) {
        this._pending = clamp(percent);
        if (this._running)
            return;
        this._running = true;
        this._idle = this._drain();
    }

    async _drain() {
        while (this._pending !== null) {
            const value = this._pending;
            this._pending = null;
            let ok = true;
            try {
                await this._monitor.set(value);
            } catch {
                ok = false;
            }
            this._lastWrite = this._now();
            this._onResult?.(ok);
        }
        this._running = false;
    }
}

/**
 * The set of sliders for the current monitors: one per monitor, plus an "All monitors"
 * slider when there are two or more.
 */
export class BrightnessPanel {
    constructor(monitors, allName = 'All monitors', now = Date.now) {
        this._entries = monitors.map(monitor => {
            const slider = new SliderModel(monitor.name);
            if (monitor.initial !== undefined)
                slider._value = clamp(monitor.initial);
            const writer = new BrightnessWriter(monitor, ok => slider._setFailed(!ok), now);
            slider._userChanged = value => {
                writer.request(value);
                this._updateAllThumb();
            };
            return {monitor, slider, writer};
        });

        /** One slider per monitor, in the order given. */
        this.monitors = this._entries.map(e => e.slider);

        /** The slider that drives every monitor, or null with fewer than two monitors. */
        this.all = null;
        if (this._entries.length >= 2) {
            this.all = new SliderModel(allName);
            this.all._userChanged = value => {
                for (const entry of this._entries) {
                    entry.slider._setSilently(value);
                    entry.writer.request(value);
                }
            };
            this._updateAllThumb();
        }
    }

    get isEmpty() {
        return this._entries.length === 0;
    }

    /**
     * Re-reads brightness from every monitor. A monitor that is being written to, or
     * was a moment ago, is skipped: a refresh must not fight a drag, and the slider
     * already shows what was sent.
     */
    async refresh() {
        await Promise.all(this._entries.map(async entry => {
            if (entry.writer.settling)
                return;
            let value;
            try {
                value = await entry.monitor.get();
            } catch {
                entry.slider._setFailed(true);
                return;
            }
            // The user may have started dragging while the read was out.
            if (entry.writer.settling)
                return;
            entry.slider._setSilently(value);
            entry.slider._setFailed(false);
        }));
        this._updateAllThumb();
    }

    /** Resolves when all requested writes have gone out. */
    writesIdle() {
        return Promise.all(this._entries.map(e => e.writer.idle));
    }

    // The All thumb sits at the average of the monitors; moving it there writes nothing.
    _updateAllThumb() {
        if (!this.all)
            return;
        const sum = this._entries.reduce((total, e) => total + e.slider.value, 0);
        this.all._setSilently(sum / this._entries.length);
    }
}
