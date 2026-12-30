#!/usr/bin/env python3
"""Runs one of the test scripts next to this file on a dedicated server, with no player and no window.

  python3 run.py <folder of the game's server> <data folder> <script.txt> [port]

Put TemporalScars.zip in <data folder>/Mods first. Use a data folder that is only for tests: the script
builds a cage around a heart and changes the time. Lines are console commands; "wait N" waits N seconds and
"until TEXT" waits until the server has said TEXT.
"""
import os
import subprocess
import sys
import threading
import time


def main():
    game, data, script = (os.path.abspath(p) for p in sys.argv[1:4])
    port = sys.argv[4] if len(sys.argv) > 4 else "42500"
    # On Linux the native libraries are in Lib.
    env = dict(os.environ, LD_LIBRARY_PATH=os.path.join(game, "Lib"))
    server = subprocess.Popen(["dotnet", "VintagestoryServer.dll", "--dataPath", data, "--port", port], cwd=game, env=env,
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1)
    ready = threading.Event()
    said = []

    def read():
        for line in server.stdout:
            if ready.is_set() or "Error" in line or "Exception" in line:
                print(line.rstrip(), flush=True)
            said.append(line)
            if "Dedicated Server now running" in line:
                ready.set()

    threading.Thread(target=read, daemon=True).start()
    try:
        if not ready.wait(180):
            sys.exit("The server did not start")
        for line in map(str.strip, open(script)):
            if not line or line.startswith("#"):
                continue
            if line.startswith("wait "):
                time.sleep(float(line[5:]))
                continue
            if line.startswith("until "):
                end = time.time() + 170
                while not any(line[6:] in s for s in said):
                    if time.time() > end:
                        sys.exit("The server never said: " + line[6:])
                    time.sleep(0.2)
                continue
            server.stdin.write(line + "\n")
            server.stdin.flush()
            time.sleep(0.5)
        server.stdin.write("/stop\n")
        server.stdin.flush()
        server.wait(60)
    finally:
        if server.poll() is None:
            server.kill()


if __name__ == "__main__":
    main()
