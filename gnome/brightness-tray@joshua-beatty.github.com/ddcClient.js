import Gio from 'gi://Gio';

/**
 * Runs ddc-helper.py and exchanges JSON lines with it. Every request returns a promise
 * that resolves with the helper's reply, or rejects if the helper reports a failure
 * or has gone away.
 */
export class DdcClient {
    constructor(helperPath) {
        this._nextId = 1;
        this._waiting = new Map();
        this._closed = false;

        this._process = Gio.Subprocess.new(
            ['python3', helperPath],
            Gio.SubprocessFlags.STDIN_PIPE | Gio.SubprocessFlags.STDOUT_PIPE);
        this._stdin = new Gio.DataOutputStream({
            base_stream: this._process.get_stdin_pipe(),
            close_base_stream: true,
        });
        this._stdout = new Gio.DataInputStream({
            base_stream: this._process.get_stdout_pipe(),
            close_base_stream: true,
        });
        this._readNext();
    }

    /** Finds the monitors that answer over DDC/CI: {monitors: [...], denied: bool}. */
    list() {
        return this._request({cmd: 'list'});
    }

    async get(bus) {
        return (await this._request({cmd: 'get', bus})).value;
    }

    async set(bus, value) {
        await this._request({cmd: 'set', bus, value});
    }

    destroy() {
        if (this._closed)
            return;
        this._fail(new Error('DDC helper stopped'));
        // The helper exits when its stdin closes; force_exit covers a stuck one.
        try {
            this._stdin.close(null);
        } catch {
        }
        this._process.force_exit();
    }

    _request(message) {
        if (this._closed)
            return Promise.reject(new Error('DDC helper is not running'));

        const id = this._nextId++;
        return new Promise((resolve, reject) => {
            this._waiting.set(id, {resolve, reject});
            try {
                this._stdin.put_string(`${JSON.stringify({id, ...message})}\n`, null);
                this._stdin.flush(null);
            } catch (error) {
                this._waiting.delete(id);
                reject(error);
            }
        });
    }

    _readNext() {
        this._stdout.read_line_async(0, null, (stream, result) => {
            let line;
            try {
                [line] = stream.read_line_finish_utf8(result);
            } catch {
                line = null;
            }
            if (line === null) {
                this._fail(new Error('DDC helper exited'));
                return;
            }

            let reply = null;
            try {
                reply = JSON.parse(line);
            } catch {
            }
            const waiter = reply && this._waiting.get(reply.id);
            if (waiter) {
                this._waiting.delete(reply.id);
                if (reply.ok)
                    waiter.resolve(reply);
                else
                    waiter.reject(new Error(reply.error ?? 'DDC request failed'));
            }

            if (!this._closed)
                this._readNext();
        });
    }

    _fail(error) {
        this._closed = true;
        for (const waiter of this._waiting.values())
            waiter.reject(error);
        this._waiting.clear();
    }
}
