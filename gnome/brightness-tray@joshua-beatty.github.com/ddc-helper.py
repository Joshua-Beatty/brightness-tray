#!/usr/bin/env python3
"""DDC/CI brightness over /dev/i2c-N, for the Brightness Tray GNOME extension.

GJS cannot issue the ioctl that selects an I2C slave address, so the extension keeps
one of these running and talks to it in JSON lines:

    {"id": 1, "cmd": "list"}                      -> {"id": 1, "ok": true, "monitors": [...]}
    {"id": 2, "cmd": "get", "bus": 5}             -> {"id": 2, "ok": true, "value": 40}
    {"id": 3, "cmd": "set", "bus": 5, "value": 40} -> {"id": 3, "ok": true}

Values are percentages from 0 to 100. The process exits when stdin closes.

Everything here runs strictly one I2C transfer at a time, across all buses and across
every copy of this helper. That is deliberate: amdgpu (seen on RX 7900 and RX 9070
cards) can hang the whole GPU when two of its I2C buses are used at once, see
https://github.com/rockowitz/ddcutil/issues/629. Do not add threads here.

It also works by hand:  ddc-helper.py list | get BUS | set BUS VALUE
"""

import fcntl
import glob
import json
import os
import sys
import time

I2C_SLAVE = 0x0703
DDC_ADDRESS = 0x37
HOST_ADDRESS = 0x51
VCP_BRIGHTNESS = 0x10

# Pauses the DDC/CI standard asks for: before reading a reply, and after any command.
REPLY_DELAY = 0.05
COMMAND_GAP = 0.05
ATTEMPTS = 3

DRM = "/sys/class/drm"
DEV = "/dev"


def lock_path():
    runtime = f"/run/user/{os.getuid()}"
    return os.path.join(runtime if os.path.isdir(runtime) else "/tmp", "brightness-tray-ddc.lock")


def i2c_transfer(number, packet, reply_length):
    """Writes one packet to the DDC address on a bus and reads the reply, if any."""
    fd = os.open(os.path.join(DEV, f"i2c-{number}"), os.O_RDWR)
    try:
        fcntl.ioctl(fd, I2C_SLAVE, DDC_ADDRESS)
        os.write(fd, packet)
        if not reply_length:
            return b""
        time.sleep(REPLY_DELAY)
        return os.read(fd, reply_length)
    finally:
        os.close(fd)


def exclusive_transfer(number, packet, reply_length):
    """
    Runs one transfer while holding a lock shared by every copy of this helper, and
    keeps holding it for the pause DDC/CI wants after a command, so that no two
    transfers ever overlap or run back to back, whichever process they come from.
    """
    lock = os.open(lock_path(), os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW, 0o600)
    try:
        fcntl.flock(lock, fcntl.LOCK_EX)
        try:
            return i2c_transfer(number, packet, reply_length)
        finally:
            time.sleep(COMMAND_GAP)
    finally:
        os.close(lock)


class DdcError(Exception):
    pass


class Bus:
    """One I2C bus with a monitor on it."""

    def __init__(self, number):
        self.number = number
        self.maximum = None

    def _transact(self, payload, reply_length):
        """Sends one DDC packet and returns the reply bytes, if one is expected."""
        packet = bytes([HOST_ADDRESS, 0x80 | len(payload)]) + payload
        checksum = DDC_ADDRESS << 1
        for byte in packet:
            checksum ^= byte
        return exclusive_transfer(self.number, packet + bytes([checksum]), reply_length)

    def _read_vcp(self):
        """Returns (current, maximum) for the brightness feature."""
        reply = self._transact(bytes([0x01, VCP_BRIGHTNESS]), 11)
        if len(reply) != 11:
            raise DdcError("short reply")
        checksum = 0x50
        for byte in reply[:10]:
            checksum ^= byte
        if checksum != reply[10]:
            raise DdcError("bad checksum")
        if reply[1] != 0x88 or reply[2] != 0x02 or reply[4] != VCP_BRIGHTNESS:
            raise DdcError("unexpected reply")
        if reply[3] != 0:
            raise DdcError("monitor does not support brightness")
        return (reply[8] << 8) | reply[9], (reply[6] << 8) | reply[7]

    def _retry(self, action):
        # DDC/CI drops the occasional command, so everything gets a few attempts.
        for attempt in range(1, ATTEMPTS + 1):
            try:
                return action()
            except PermissionError:
                raise
            except (OSError, DdcError):
                if attempt == ATTEMPTS:
                    raise

    def get(self):
        """Reads brightness and remembers the monitor's maximum. Returns a percentage."""
        current, maximum = self._retry(self._read_vcp)
        if maximum <= 0:
            raise DdcError("monitor reports no brightness range")
        self.maximum = maximum
        return round(min(current, maximum) * 100 / maximum)

    def set(self, percent):
        if self.maximum is None:
            self.get()
        raw = round(max(0, min(100, percent)) * self.maximum / 100)
        payload = bytes([0x03, VCP_BRIGHTNESS, raw >> 8, raw & 0xFF])
        self._retry(lambda: self._transact(payload, 0))


_buses = {}


def bus(number):
    if number not in _buses:
        _buses[number] = Bus(number)
    return _buses[number]


def edid_name(edid):
    """The monitor name from an EDID's display descriptors, or None."""
    if len(edid) < 128:
        return None
    for offset in (54, 72, 90, 108):
        block = edid[offset:offset + 18]
        if block[0:3] == b"\x00\x00\x00" and block[3] == 0xFC:
            name = block[5:18].split(b"\n")[0].decode("cp437", "replace").strip()
            if name:
                return name
    return None


def connector_bus(path):
    """The I2C bus number that carries DDC/CI for a DRM connector, or None."""
    # DisplayPort carries DDC/CI over its AUX channel, which shows up as an i2c-N child
    # of the connector. Where there is one, it is the only bus to use: on amdgpu the
    # connector's "ddc" link names a second bus that never answers, and poking it is
    # exactly the sort of extra traffic this helper avoids.
    candidates = sorted(os.path.basename(p) for p in glob.glob(os.path.join(path, "i2c-*")))
    if not candidates:
        ddc = os.path.join(path, "ddc")
        if os.path.islink(ddc):
            candidates.append(os.path.basename(os.readlink(ddc)))
    for candidate in candidates:
        number = candidate.removeprefix("i2c-")
        if number.isdigit() and os.path.exists(os.path.join(DEV, f"i2c-{number}")):
            return int(number)
    return None


def connected():
    """Connected DRM connectors as (connector name, bus number, EDID name)."""
    found = []
    for path in sorted(glob.glob(os.path.join(DRM, "card*-*"))):
        try:
            with open(os.path.join(path, "status")) as status:
                if status.read().strip() != "connected":
                    continue
            with open(os.path.join(path, "edid"), "rb") as edid:
                name = edid_name(edid.read())
        except OSError:
            continue
        number = connector_bus(path)
        if number is None:
            continue
        # card1-HDMI-A-1 -> HDMI-A-1
        connector = os.path.basename(path).split("-", 1)[1]
        found.append((connector, number, name))
    return found


def list_monitors():
    """Every connected monitor that answers a DDC/CI brightness read, one at a time."""
    monitors = []
    denied = False
    for connector, number, name in connected():
        try:
            value = bus(number).get()
        except PermissionError:
            denied = True
            continue
        except (OSError, DdcError):
            continue
        monitors.append({"connector": connector, "bus": number, "name": name, "value": value})
    # denied: a monitor was skipped only because /dev/i2c-N is not accessible.
    return {"monitors": monitors, "denied": denied}


def handle(request):
    command = request.get("cmd")
    if command == "list":
        return list_monitors()
    if command == "get":
        return {"value": bus(int(request["bus"])).get()}
    if command == "set":
        bus(int(request["bus"])).set(int(request["value"]))
        return {}
    raise ValueError(f"unknown command {command!r}")


def serve(lines=None, out=None):
    lines = sys.stdin if lines is None else lines
    out = sys.stdout if out is None else out
    for line in lines:
        line = line.strip()
        if not line:
            continue
        try:
            request = json.loads(line)
        except ValueError:
            continue
        reply = {"id": request.get("id")}
        try:
            reply.update(handle(request))
            reply["ok"] = True
        except Exception as error:  # the extension only needs to know it failed
            reply["ok"] = False
            reply["error"] = f"{type(error).__name__}: {error}"
        out.write(json.dumps(reply) + "\n")
        out.flush()


def main(argv):
    if not argv:
        serve()
        return 0
    try:
        if argv[0] == "list" and len(argv) == 1:
            result = list_monitors()
            for monitor in result["monitors"]:
                print(f"i2c-{monitor['bus']}  {monitor['connector']:<10} "
                      f"{monitor['value']:>3}%  {monitor['name'] or '(no name)'}")
            if result["denied"]:
                print("No permission for /dev/i2c-*; run install.sh to add the udev rule.",
                      file=sys.stderr)
                return 1
            return 0
        if argv[0] == "get" and len(argv) == 2:
            print(bus(int(argv[1])).get())
            return 0
        if argv[0] == "set" and len(argv) == 3:
            bus(int(argv[1])).set(int(argv[2]))
            return 0
    except (OSError, DdcError) as error:
        print(f"{type(error).__name__}: {error}", file=sys.stderr)
        return 1
    print(__doc__, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
