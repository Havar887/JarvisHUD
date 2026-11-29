import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import St from 'gi://St';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PanelMenu from 'resource:///org/gnome/shell/ui/panelMenu.js';

const EXPLAIN_SHORTCUT = '<Alt><Super>e';
const MAX_SELECTION_LENGTH = 3000;

export default class JarvisPanelExtension extends Extension {
    enable() {
        this._selectionLifetime = new Gio.Cancellable();
        this._sendingSelection = false;
        this._indicator = new PanelMenu.Button(0.0, 'JarvisHUD', true);
        this._indicator.add_child(new St.Icon({
            gicon: new Gio.FileIcon({file: this.dir.get_child('jarvis-icon.png')}),
            icon_size: 18,
            y_align: Clutter.ActorAlign.CENTER,
        }));

        const open = () => {
            try {
                this._launchJarvis();
            } catch (error) {
                Main.notify('JarvisHUD', error.message);
            }
            return Clutter.EVENT_STOP;
        };
        this._indicator.connect('button-press-event', (_actor, event) =>
            event.get_button() === Clutter.BUTTON_PRIMARY ? open() : Clutter.EVENT_PROPAGATE);
        this._indicator.connect('key-press-event', (_actor, event) =>
            [Clutter.KEY_Return, Clutter.KEY_KP_Enter, Clutter.KEY_space].includes(event.get_key_symbol()) ?
                open() : Clutter.EVENT_PROPAGATE);
        Main.panel.addToStatusArea(this.uuid, this._indicator, 0, 'right');

        this._shortcutConfig = Gio.File.new_for_path(GLib.build_filenamev([
            GLib.get_user_config_dir(), 'jarvishud', 'shortcuts.json',
        ]));
        try {
            GLib.mkdir_with_parents(this._shortcutConfig.get_parent().get_path(), 0o700);
            this._shortcutMonitor = this._shortcutConfig.get_parent().monitor_directory(Gio.FileMonitorFlags.WATCH_MOVES, null);
            this._shortcutMonitor.connect('changed', (_monitor, file, otherFile) => {
                if (file.equal(this._shortcutConfig) || otherFile?.equal(this._shortcutConfig))
                    this._updateShortcut();
            });
        } catch (error) {
            logError(error);
        }
        this._updateShortcut();
        this._shortcutSignal = global.display.connect('accelerator-activated', (_display, action) => {
            if (action === this._shortcut)
                this._explainSelection();
        });
    }

    disable() {
        this._selectionLifetime?.cancel();
        this._selectionLifetime = null;
        this._shortcutMonitor?.cancel();
        this._shortcutMonitor = null;
        this._requestedShortcut = null;
        if (this._shortcutSignal) {
            global.display.disconnect(this._shortcutSignal);
            this._shortcutSignal = null;
        }
        this._releaseShortcut();
        this._indicator?.destroy();
        this._indicator = null;
    }

    _releaseShortcut() {
        if (!this._shortcut)
            return;
        Main.wm.allowKeybinding(Meta.external_binding_name_for_action(this._shortcut), Shell.ActionMode.NONE);
        global.display.ungrab_accelerator(this._shortcut);
        this._shortcut = null;
        this._activeShortcut = null;
    }

    _updateShortcut() {
        let accelerator = EXPLAIN_SHORTCUT;
        try {
            const [, bytes] = this._shortcutConfig.load_contents(null);
            const saved = JSON.parse(new TextDecoder().decode(bytes)).Explain?.Accelerator;
            if (typeof saved === 'string' && /^(?:<Control>)?(?:<Alt>)?(?:<Shift>)?<Super>(?:[a-z0-9]|f(?:[1-9]|1[0-2]))$/.test(saved))
                accelerator = saved;
        } catch (error) {
            if (!error.matches?.(Gio.IOErrorEnum, Gio.IOErrorEnum.NOT_FOUND)) {
                logError(error);
                return;
            }
        }
        if (accelerator === this._requestedShortcut)
            return;
        this._requestedShortcut = accelerator;
        if (accelerator === this._activeShortcut)
            return;
        if (this._grabShortcut(accelerator))
            return;
        const previous = this._activeShortcut;
        if (!previous && accelerator !== EXPLAIN_SHORTCUT)
            this._grabShortcut(EXPLAIN_SHORTCUT);
        Main.notify('JarvisHUD', this._activeShortcut
            ? `Сочетание для объяснения занято. Действует ${this._activeShortcut.replaceAll('<', '').replaceAll('>', '+')}.`
            : 'Сочетание для объяснения занято. Выберите другое в настройках Джарвиса.');
    }

    _grabShortcut(accelerator) {
        const action = global.display.grab_accelerator(accelerator, Meta.KeyBindingFlags.NONE);
        if (action === Meta.KeyBindingAction.NONE)
            return false;
        this._releaseShortcut();
        this._shortcut = action;
        this._activeShortcut = accelerator;
        Main.wm.allowKeybinding(Meta.external_binding_name_for_action(action), Shell.ActionMode.NORMAL);
        return true;
    }

    _launchJarvis() {
        const application = Shell.AppSystem.get_default().lookup_app('jarvis.desktop');
        if (!application)
            throw new Error('Ярлык jarvis.desktop не найден.');
        application.get_app_info().launch([], global.create_app_launch_context(0, -1));
    }

    _explainSelection() {
        if (this._sendingSelection)
            return;
        this._sendingSelection = true;
        const lifetime = this._selectionLifetime;
        St.Clipboard.get_default().get_text(St.ClipboardType.PRIMARY, (_clipboard, text) => {
            if (lifetime.is_cancelled())
                return;
            const selection = text?.trimEnd();
            if (!selection?.trim()) {
                this._sendingSelection = false;
                Main.notify('JarvisHUD', 'Сначала выделите текст в другом приложении.');
                return;
            }
            let snippet = selection.slice(0, MAX_SELECTION_LENGTH);
            if (snippet.length < selection.length) {
                // Avoid cutting a UTF-16 surrogate pair at the boundary.
                snippet = snippet.slice(0, MAX_SELECTION_LENGTH - 1).replace(/[\uD800-\uDBFF]$/, '') + '…';
            }
            this._sendSelection(snippet, lifetime).catch(error => {
                if (!lifetime.is_cancelled())
                    Main.notify('JarvisHUD', error.message);
            }).finally(() => {
                if (!lifetime.is_cancelled())
                    this._sendingSelection = false;
            });
        });
    }

    async _sendSelection(selection, lifetime) {
        const address = Gio.UnixSocketAddress.new(GLib.build_filenamev([
            GLib.get_user_runtime_dir(), 'jarvishud-selection.sock',
        ]));
        const client = new Gio.SocketClient({timeout: 2, enable_proxy: false});
        const deadline = GLib.get_monotonic_time() + 30 * GLib.USEC_PER_SEC;
        let launched = false;
        let connection;
        while (!lifetime.is_cancelled()) {
            try {
                connection = await new Promise((resolve, reject) => {
                    client.connect_async(address, lifetime, (source, result) => {
                        try {
                            resolve(source.connect_finish(result));
                        } catch (error) {
                            reject(error);
                        }
                    });
                });
                break;
            } catch (error) {
                if (lifetime.is_cancelled())
                    return;
                if (!launched) {
                    this._launchJarvis();
                    launched = true;
                }
                if (GLib.get_monotonic_time() >= deadline)
                    throw new Error('Джарвис не принял выделенный текст. Проверьте, что запущена обновлённая версия.');
                await new Promise(resolve => GLib.timeout_add(GLib.PRIORITY_DEFAULT, 250, () => {
                    resolve();
                    return GLib.SOURCE_REMOVE;
                }));
            }
        }
        if (!connection)
            return;
        try {
            const bytes = new TextEncoder().encode(selection);
            const output = connection.get_output_stream();
            await new Promise((resolve, reject) => {
                output.write_all_async(bytes, GLib.PRIORITY_DEFAULT, lifetime, (stream, result) => {
                    try {
                        resolve(stream.write_all_finish(result));
                    } catch (error) {
                        reject(error);
                    }
                });
            });
        } finally {
            connection.close(null);
        }
    }
}
