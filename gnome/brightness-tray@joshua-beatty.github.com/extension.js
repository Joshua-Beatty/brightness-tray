import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import St from 'gi://St';

import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PanelMenu from 'resource:///org/gnome/shell/ui/panelMenu.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';
import {Slider} from 'resource:///org/gnome/shell/ui/slider.js';

import {DdcClient} from './ddcClient.js';
import {BrightnessPanel} from './panel.js';

// Display events arrive in bursts; wait for them to settle before touching DDC.
const RESCAN_DELAY_MS = 1500;

/** The shell slider, stepping by 5 on the mouse wheel and by 1 on the arrow keys. */
const BrightnessSlider = GObject.registerClass(
class BrightnessSlider extends Slider {
    step(nSteps) {
        return this._applyDelta(nSteps * 0.05);
    }

    _moveLeft() {
        const rtl = this.get_text_direction() === Clutter.TextDirection.RTL;
        this._applyDelta(rtl ? 0.01 : -0.01);
    }

    _moveRight() {
        const rtl = this.get_text_direction() === Clutter.TextDirection.RTL;
        this._applyDelta(rtl ? -0.01 : 0.01);
    }
});

/** One row in the menu: name and number above a slider, bound to a SliderModel. */
const SliderItem = GObject.registerClass(
class SliderItem extends PopupMenu.PopupBaseMenuItem {
    _init(model) {
        super._init({activate: false, hover: false, can_focus: false});
        this.add_style_class_name('brightness-tray-item');
        this._model = model;
        this._syncing = false;

        const box = new St.BoxLayout({
            orientation: Clutter.Orientation.VERTICAL,
            x_expand: true,
        });
        this.add_child(box);

        const header = new St.BoxLayout({style_class: 'brightness-tray-header'});
        box.add_child(header);

        header.add_child(new St.Label({
            text: model.name,
            x_expand: true,
            y_align: Clutter.ActorAlign.CENTER,
        }));
        this._warning = new St.Icon({
            icon_name: 'dialog-warning-symbolic',
            style_class: 'popup-menu-icon brightness-tray-warning',
            visible: false,
        });
        header.add_child(this._warning);
        this._number = new St.Label({
            style_class: 'brightness-tray-number',
            y_align: Clutter.ActorAlign.CENTER,
        });
        header.add_child(this._number);

        this._slider = new BrightnessSlider(0);
        this._slider.accessible_name = model.name;
        box.add_child(this._slider);

        this._slider.connect('notify::value', () => {
            if (!this._syncing)
                this._model.setFromUser(this._slider.value * 100);
        });
        model.onChanged = () => this._sync();
        this.connect('destroy', () => (model.onChanged = null));
        this._sync();
    }

    _sync() {
        this._syncing = true;
        this._slider.value = this._model.value / 100;
        this._syncing = false;
        this._number.text = `${this._model.value}`;
        this._warning.visible = this._model.failed;
    }
});

const Indicator = GObject.registerClass(
class Indicator extends PanelMenu.Button {
    _init(helperPath) {
        super._init(0.5, 'Brightness');

        this.add_child(new St.Icon({
            icon_name: 'display-brightness-symbolic',
            style_class: 'system-status-icon',
        }));
        this.menu.actor.add_style_class_name('brightness-tray-menu');

        this._client = new DdcClient(helperPath);
        this._panel = null;
        this._scanGeneration = 0;
        this._rescanTimeout = 0;

        this._sliders = new PopupMenu.PopupMenuSection();
        this.menu.addMenuItem(this._sliders);
        this.menu.addMenuItem(new PopupMenu.PopupSeparatorMenuItem());
        this.menu.addAction('Rescan monitors', () => this._rescan());

        // The monitor's own buttons may have changed things since the menu was last open.
        this.menu.connect('open-state-changed', (menu, open) => {
            if (open)
                this._panel?.refresh();
        });

        Main.layoutManager.connectObject(
            'monitors-changed', () => this._queueRescan(), this);

        // Monitors drop off the I2C bus across a suspend, so look again on resume.
        this._sleepSignal = Gio.DBus.system.signal_subscribe(
            'org.freedesktop.login1', 'org.freedesktop.login1.Manager', 'PrepareForSleep',
            '/org/freedesktop/login1', null, Gio.DBusSignalFlags.NONE,
            (connection, sender, path, iface, signal, parameters) => {
                const [sleeping] = parameters.deepUnpack();
                if (!sleeping)
                    this._queueRescan();
            });

        this._showMessage('Looking for monitors…');
        this._rescan();
    }

    _queueRescan() {
        if (this._rescanTimeout)
            GLib.source_remove(this._rescanTimeout);
        this._rescanTimeout = GLib.timeout_add(GLib.PRIORITY_DEFAULT, RESCAN_DELAY_MS, () => {
            this._rescanTimeout = 0;
            this._rescan();
            return GLib.SOURCE_REMOVE;
        });
    }

    /** Finds the working monitors again and rebuilds the sliders. */
    async _rescan() {
        const generation = ++this._scanGeneration;
        let found;
        try {
            found = await this._client.list();
        } catch (error) {
            if (generation !== this._scanGeneration)
                return;
            console.error(`Brightness Tray: ${error.message}`);
            this._panel = null;
            this._showMessage('The DDC helper could not be started.');
            return;
        }
        // A newer scan started meanwhile and will supply the sliders.
        if (generation !== this._scanGeneration)
            return;

        const monitors = this._describe(found.monitors).map(({bus, name, value}) => ({
            name,
            initial: value,
            get: () => this._client.get(bus),
            set: percent => this._client.set(bus, percent),
        }));
        this._panel = new BrightnessPanel(monitors);

        if (this._panel.isEmpty) {
            this._showMessage(found.denied
                ? 'No access to the monitors.\nRun install.sh from Brightness Tray to allow it.'
                : 'No DDC/CI monitors found');
            return;
        }

        this._sliders.removeAll();
        if (this._panel.all) {
            this._sliders.addMenuItem(new SliderItem(this._panel.all));
            this._sliders.addMenuItem(new PopupMenu.PopupSeparatorMenuItem());
        }
        for (const model of this._panel.monitors)
            this._sliders.addMenuItem(new SliderItem(model));
    }

    /** Orders monitors left to right and gives each a name to show. */
    _describe(monitors) {
        const manager = global.backend.get_monitor_manager();
        const position = monitor => {
            // The kernel says HDMI-A-1 where Mutter says HDMI-1.
            for (const connector of [monitor.connector, monitor.connector.replace('HDMI-A-', 'HDMI-')]) {
                const geometry = Main.layoutManager.monitors[manager.get_monitor_for_connector(connector)];
                if (geometry)
                    return [geometry.x, geometry.y];
            }
            return [Infinity, Infinity];
        };
        const compare = (a, b) => a === b ? 0 : a < b ? -1 : 1;

        const sorted = monitors
            .map(monitor => ({...monitor, position: position(monitor)}))
            .sort((a, b) => compare(a.position[0], b.position[0]) || compare(a.position[1], b.position[1]))
            .map((monitor, index) => ({...monitor, name: monitor.name || `Display ${index + 1}`}));

        // Two of the same model: tell them apart by connector.
        return sorted.map(monitor => ({
            ...monitor,
            name: sorted.some(other => other !== monitor && other.name === monitor.name)
                ? `${monitor.name} (${monitor.connector})`
                : monitor.name,
        }));
    }

    _showMessage(text) {
        this._sliders.removeAll();
        const item = new PopupMenu.PopupMenuItem(text, {reactive: false});
        item.label.clutter_text.line_wrap = true;
        this._sliders.addMenuItem(item);
    }

    destroy() {
        this._scanGeneration++;
        if (this._rescanTimeout) {
            GLib.source_remove(this._rescanTimeout);
            this._rescanTimeout = 0;
        }
        Gio.DBus.system.signal_unsubscribe(this._sleepSignal);
        Main.layoutManager.disconnectObject(this);
        this._client.destroy();
        this._panel = null;
        super.destroy();
    }
});

export default class BrightnessTrayExtension extends Extension {
    enable() {
        this._indicator = new Indicator(GLib.build_filenamev([this.path, 'ddc-helper.py']));
        Main.panel.addToStatusArea(this.uuid, this._indicator);
    }

    disable() {
        this._indicator?.destroy();
        this._indicator = null;
    }
}
