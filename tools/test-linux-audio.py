"""Exercise the Linux helper in an isolated CI PulseAudio server, without a microphone."""
import array
import json
import math
import os
import select
import subprocess as sp
import sys
import tempfile
import time
from contextlib import ExitStack


def pactl(*args):
    return sp.check_output(["pactl", *args], text=True, timeout=8).strip()


def finish(child):
    if child.poll() is None:
        child.kill()
    child.wait(timeout=4)


def main(helper):
    if os.environ.get("GITHUB_ACTIONS") != "true":
        sys.exit("Only run on a disposable GitHub Actions audio server.")
    sinks = ["ds_main", "ds_left", "ds_right"]
    with ExitStack() as stack:
        for name in sinks:
            module = pactl("load-module", "module-null-sink", "sink_name=" + name,
                           "rate=48000", "channels=2")
            stack.callback(pactl, "unload-module", module)
        pactl("set-default-sink", sinks[0])
        devices = json.loads(sp.check_output([helper, "list"], timeout=6))
        assert [d["Id"] for d in devices if d["IsDefault"]] == sinks[:1]
        route = sp.Popen([helper, "route", *sinks], stdin=sp.PIPE, stdout=sp.PIPE)
        stack.callback(finish, route)
        assert select.select([route.stdout], [], [], 6)[0]
        assert route.stdout.readline() == b"READY\n"
        readers = []
        for name in sinks[1:]:
            channel = stack.enter_context(tempfile.TemporaryFile())
            child = sp.Popen(["parec", "--raw", "-d", name + ".monitor", "--format=s16le",
                              "--rate=48000", "--channels=1", "--latency-msec=40"], stdout=channel)
            stack.callback(finish, child)
            readers.append((child, channel))
        time.sleep(0.35)
        probe = array.array("h", (int(2500 * math.sin(2 * math.pi * 500 * i / 48000))
                                  for i in range(48000)))
        player = sp.Popen(["pacat", "--playback", "-d", sinks[0], "--raw", "--rate=48000",
                           "--channels=1", "--format=s16le"], stdin=sp.PIPE)
        stack.callback(finish, player)
        player.stdin.write(probe.tobytes())
        player.stdin.close()
        player.wait(timeout=6)
        assert player.returncode == 0
        time.sleep(0.3)
        for child, channel in readers:
            child.terminate()
            child.wait(timeout=4)
            channel.seek(0)
            audio = array.array("h", channel.read())
            assert max(map(abs, audio), default=0) > 300, "Silent secondary monitor"
        route.stdin.close()
        assert route.wait(timeout=4) == 0
        assert pactl("get-default-sink") == sinks[0]
        print("Both virtual monitors received a signal. Helper exited and default was unchanged.")


if __name__ == "__main__":
    main(sys.argv[1])
