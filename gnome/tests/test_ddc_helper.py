"""Tests for ddc-helper.py against a simulated I2C bus. Nothing here touches /dev/i2c-*.

Run with:  python3 -m unittest discover gnome/tests
"""

import fcntl
import importlib.util
import io
import json
import os
import subprocess
import sys
import tempfile
import time
import unittest

HELPER = os.path.join(os.path.dirname(__file__), "..",
                      "brightness-tray@joshua-beatty.github.com", "ddc-helper.py")


def load_helper():
    spec = importlib.util.spec_from_file_location("ddc_helper", HELPER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def reply_for(current, maximum, result=0):
    body = bytes([0x6E, 0x88, 0x02, result, 0x10, 0x00,
                  maximum >> 8, maximum & 0xFF, current >> 8, current & 0xFF])
    checksum = 0x50
    for byte in body:
        checksum ^= byte
    return body + bytes([checksum])


def edid_named(name):
    edid = bytearray(128)
    edid[54:59] = b"\x00\x00\x00\xfc\x00"
    edid[59:72] = (name.encode() + b"\n").ljust(13, b" ")
    return bytes(edid)


class FakeI2c:
    """Stands in for i2c_transfer: monitors keyed by bus number, with a transfer log."""

    def __init__(self, helper):
        self.helper = helper
        self.monitors = {}      # bus -> {"value": raw, "max": raw}
        self.log = []           # (bus, packet, started, finished)
        self.errors = {}        # bus -> list of exceptions or bytes to hand out first
        self.lock_was_held = []

    def __call__(self, number, packet, reply_length):
        started = time.monotonic()
        # The lock must be held by the caller for the whole transfer.
        probe = os.open(self.helper.lock_path(), os.O_RDWR)
        try:
            fcntl.flock(probe, fcntl.LOCK_EX | fcntl.LOCK_NB)
            self.lock_was_held.append(False)
        except BlockingIOError:
            self.lock_was_held.append(True)
        finally:
            os.close(probe)
        try:
            queued = self.errors.get(number)
            if queued:
                item = queued.pop(0)
                if isinstance(item, Exception):
                    raise item
                return item
            if number not in self.monitors:
                raise OSError(5, "Input/output error")
            monitor = self.monitors[number]
            if packet[1] == 0x82:
                return reply_for(monitor["value"], monitor["max"])
            if packet[1] == 0x84:
                monitor["value"] = (packet[4] << 8) | packet[5]
                return b""
            raise AssertionError(f"unexpected packet {packet.hex()}")
        finally:
            self.log.append((number, bytes(packet), started, time.monotonic()))


class HelperTest(unittest.TestCase):
    def setUp(self):
        self.helper = load_helper()
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.helper.DRM = os.path.join(self.tmp.name, "drm")
        self.helper.DEV = os.path.join(self.tmp.name, "dev")
        os.makedirs(self.helper.DRM)
        os.makedirs(self.helper.DEV)
        lock = os.path.join(self.tmp.name, "lock")
        self.helper.lock_path = lambda: lock
        self.i2c = FakeI2c(self.helper)
        self.helper.i2c_transfer = self.i2c

    def connector(self, name, status="connected", ddc=None, aux=None, edid=b""):
        path = os.path.join(self.helper.DRM, name)
        os.makedirs(path)
        with open(os.path.join(path, "status"), "w") as f:
            f.write(status + "\n")
        with open(os.path.join(path, "edid"), "wb") as f:
            f.write(edid)
        for number in (ddc, aux):
            if number is not None:
                open(os.path.join(self.helper.DEV, f"i2c-{number}"), "w").close()
        if ddc is not None:
            os.symlink(f"../../i2c-{ddc}", os.path.join(path, "ddc"))
        if aux is not None:
            os.makedirs(os.path.join(path, f"i2c-{aux}"))

    def two_monitors(self):
        """The layout of an amdgpu card: DisplayPort on two buses, HDMI on one."""
        self.connector("card1-DP-3", ddc=5, aux=9, edid=edid_named("LG HDR 4K"))
        self.connector("card1-HDMI-A-1", ddc=6, edid=edid_named("LS28AG700N"))
        self.connector("card1-DP-1", status="disconnected", ddc=3, aux=7)
        self.i2c.monitors = {9: {"value": 40, "max": 100}, 6: {"value": 128, "max": 255}}

    def serve(self, *requests):
        out = io.StringIO()
        self.helper.serve([json.dumps(r) + "\n" for r in requests], out)
        return [json.loads(line) for line in out.getvalue().splitlines()]

    def test_list_finds_monitors_that_answer(self):
        self.two_monitors()
        [reply] = self.serve({"id": 1, "cmd": "list"})
        self.assertEqual(reply, {"id": 1, "ok": True, "denied": False, "monitors": [
            {"connector": "DP-3", "bus": 9, "name": "LG HDR 4K", "value": 40},
            {"connector": "HDMI-A-1", "bus": 6, "name": "LS28AG700N", "value": 50},
        ]})

    def test_displayport_uses_only_its_aux_bus(self):
        self.two_monitors()
        self.serve({"id": 1, "cmd": "list"})
        self.assertEqual(sorted({entry[0] for entry in self.i2c.log}), [6, 9])

    def test_disconnected_connectors_are_never_touched(self):
        self.two_monitors()
        self.serve({"id": 1, "cmd": "list"})
        self.assertNotIn(3, {entry[0] for entry in self.i2c.log})
        self.assertNotIn(7, {entry[0] for entry in self.i2c.log})

    def test_monitor_that_does_not_answer_is_left_out(self):
        self.two_monitors()
        del self.i2c.monitors[6]
        [reply] = self.serve({"id": 1, "cmd": "list"})
        self.assertEqual([m["connector"] for m in reply["monitors"]], ["DP-3"])
        self.assertFalse(reply["denied"])

    def test_permission_denied_is_reported_and_not_retried(self):
        self.two_monitors()
        self.i2c.errors = {9: [PermissionError(13, "denied")], 6: [PermissionError(13, "denied")]}
        [reply] = self.serve({"id": 1, "cmd": "list"})
        self.assertEqual(reply["monitors"], [])
        self.assertTrue(reply["denied"])
        self.assertEqual(len(self.i2c.log), 2)

    def test_get_and_set_scale_to_the_monitor_maximum(self):
        self.two_monitors()
        replies = self.serve({"id": 1, "cmd": "set", "bus": 6, "value": 20},
                             {"id": 2, "cmd": "get", "bus": 6})
        self.assertEqual(replies, [{"id": 1, "ok": True}, {"id": 2, "ok": True, "value": 20}])
        self.assertEqual(self.i2c.monitors[6]["value"], 51)

    def test_packets_match_the_ddc_ci_standard(self):
        self.two_monitors()
        self.serve({"id": 1, "cmd": "set", "bus": 9, "value": 40})
        packets = [entry[1].hex() for entry in self.i2c.log]
        # Get VCP 0x10, then Set VCP 0x10 = 0x0028, each ending in its checksum.
        self.assertEqual(packets, ["518201" + "10" + "ac", "518403" + "10" + "0028" + "80"])

    def test_bad_reply_is_retried(self):
        self.two_monitors()
        corrupt = bytearray(reply_for(40, 100))
        corrupt[10] ^= 0xFF
        self.i2c.errors = {9: [bytes(corrupt), OSError(5, "EIO")]}
        [reply] = self.serve({"id": 1, "cmd": "get", "bus": 9})
        self.assertEqual(reply, {"id": 1, "ok": True, "value": 40})

    def test_failure_after_all_attempts_is_reported(self):
        self.two_monitors()
        [reply] = self.serve({"id": 1, "cmd": "get", "bus": 4})
        self.assertFalse(reply["ok"])
        self.assertEqual(len(self.i2c.log), self.helper.ATTEMPTS)

    def test_unsupported_brightness_is_an_error(self):
        self.two_monitors()
        self.i2c.errors = {9: [reply_for(0, 0, result=1)] * 3}
        [reply] = self.serve({"id": 1, "cmd": "get", "bus": 9})
        self.assertFalse(reply["ok"])

    def test_transfers_never_overlap_and_keep_a_gap(self):
        self.two_monitors()
        requests = [{"id": 1, "cmd": "list"}]
        for i in range(4):
            requests.append({"id": 10 + i, "cmd": "set", "bus": 9, "value": 30 + i})
            requests.append({"id": 20 + i, "cmd": "set", "bus": 6, "value": 30 + i})
        self.serve(*requests)
        self.assertGreater(len(self.i2c.log), 9)
        for (_, _, _, finished), (_, _, started, _) in zip(self.i2c.log, self.i2c.log[1:]):
            self.assertGreaterEqual(started - finished, self.helper.COMMAND_GAP * 0.95)

    def test_every_transfer_holds_the_shared_lock(self):
        self.two_monitors()
        self.serve({"id": 1, "cmd": "list"}, {"id": 2, "cmd": "set", "bus": 6, "value": 10})
        self.assertTrue(self.i2c.lock_was_held)
        self.assertTrue(all(self.i2c.lock_was_held))

    def test_another_process_holding_the_lock_blocks_transfers(self):
        self.two_monitors()
        holder = subprocess.Popen(
            [sys.executable, "-c",
             "import fcntl,os,sys,time\n"
             "fd=os.open(sys.argv[1],os.O_RDWR|os.O_CREAT,0o600)\n"
             "fcntl.flock(fd,fcntl.LOCK_EX)\nprint('held',flush=True)\ntime.sleep(0.4)\n",
             self.helper.lock_path()], stdout=subprocess.PIPE)
        self.addCleanup(holder.wait)
        self.addCleanup(holder.stdout.close)
        holder.stdout.readline()
        asked = time.monotonic()
        self.serve({"id": 1, "cmd": "get", "bus": 9})
        self.assertGreaterEqual(self.i2c.log[0][2] - asked, 0.3)

    def test_source_has_no_threads(self):
        with open(HELPER) as source:
            text = source.read()
        self.assertNotIn("import threading", text)
        self.assertNotIn("concurrent.futures", text)


if __name__ == "__main__":
    unittest.main()
