#!/usr/bin/env python3
"""Drive a development build of YARG through its remote control (Assets/Script/Dev/DevRemote.cs).

Works on Windows, macOS and Linux with Python 3.8 or later and nothing else installed.

  dev-remote.py start <game> [--size 1600x900] [--data <folder>] [-- <more game arguments>]
      Launch a development build with the remote turned on and wait until it answers. <game> is the
      executable (YARG.exe, YARG, or YARG.app on macOS). --data keeps the game's data in another folder
      (-persistent-data-path), so tests never touch real profiles, scores or settings.
  dev-remote.py do "<command>" ...
      Run remote commands in order and print one result line for each. Exits with 1 if any failed.
  dev-remote.py stop
      Close the game started with "start".

Options before the subcommand:
  --dir <folder>      Folder the game and this script exchange files in (default: YARG_REMOTE_DIR, or
                      yarg-dev-remote in the temp folder). Also holds the game's log, player.log.
  --timeout <seconds> How long "do" waits for all its commands (default: YARG_REMOTE_TIMEOUT, or 60).
                      Raise it for commands that wait for a song, e.g. "waitfor scene=Score".

The commands are listed in DevRemote.cs. For example:
  dev-remote.py start Builds/Dev-StandaloneWindows64/YARG.exe --data test-data
  dev-remote.py do "waitfor scene=MenuScene" "menu GameModes" "wait 1" "shot gamemodes.png"
  dev-remote.py stop
"""

import argparse
import os
import signal
import subprocess
import sys
import tempfile
import time

POLL_SECONDS = 0.1


def remote_dir(args):
    folder = args.dir or os.environ.get("YARG_REMOTE_DIR") or os.path.join(tempfile.gettempdir(), "yarg-dev-remote")
    os.makedirs(folder, exist_ok=True)
    return os.path.abspath(folder)


def pid_path(folder):
    return os.path.join(folder, "game.pid")


def read_pid(folder):
    try:
        with open(pid_path(folder)) as file:
            return int(file.read().strip())
    except (OSError, ValueError):
        return None


def is_running(pid):
    if pid is None:
        return False

    if os.name == "nt":
        import ctypes

        kernel32 = ctypes.windll.kernel32
        handle = kernel32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            return False
        try:
            code = ctypes.c_ulong()
            kernel32.GetExitCodeProcess(handle, ctypes.byref(code))
            return code.value == 259  # STILL_ACTIVE
        finally:
            kernel32.CloseHandle(handle)

    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    except PermissionError:
        return True

    # A finished child of this script stays a zombie until reaped
    try:
        finished, _ = os.waitpid(pid, os.WNOHANG)
        return finished == 0
    except ChildProcessError:
        return True


def executable_path(game):
    # A macOS app bundle is a folder; the program is inside it
    if game.endswith(".app") and os.path.isdir(game):
        programs = os.path.join(game, "Contents", "MacOS")
        names = os.listdir(programs)
        if len(names) != 1:
            sys.exit(f"error: expected one program in {programs}, found {names}")
        return os.path.join(programs, names[0])
    return game


def absolute_paths(command):
    # The game resolves a relative screenshot path against its own working folder, not the caller's
    name, _, argument = command.strip().partition(" ")
    argument = argument.strip().strip('"')
    if name.lower() == "shot" and argument and not os.path.isabs(argument):
        return f"shot {os.path.abspath(argument)}"
    return command


def run(folder, commands, timeout):
    """Sends commands to the game and returns its result lines, or None if it never answered."""
    command_path = os.path.join(folder, "cmd.txt")
    result_path = os.path.join(folder, "result.txt")
    if os.path.exists(result_path):
        os.remove(result_path)

    # Written under another name first so the game never reads half a file
    temporary_path = command_path + ".tmp"
    with open(temporary_path, "w", encoding="utf-8", newline="\n") as file:
        file.write("\n".join(absolute_paths(command) for command in commands) + "\n")
    os.replace(temporary_path, command_path)

    pid = read_pid(folder)
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if os.path.exists(result_path):
            with open(result_path, encoding="utf-8") as file:
                return file.read().splitlines()
        if pid is not None and not is_running(pid):
            print("error: the game is not running", file=sys.stderr)
            return None
        time.sleep(POLL_SECONDS)

    print(f"error: no answer from the game after {timeout:g}s", file=sys.stderr)
    return None


def command_start(args, folder):
    if is_running(read_pid(folder)):
        sys.exit("error: the game is already running; stop it first")

    game = executable_path(args.game)
    if not os.path.isfile(game):
        sys.exit(f"error: no game at {game}")

    for name in ("cmd.txt", "result.txt"):
        path = os.path.join(folder, name)
        if os.path.exists(path):
            os.remove(path)

    game_args = [os.path.abspath(game), "-dev-remote", folder]
    if args.data:
        game_args += ["-persistent-data-path", os.path.abspath(args.data)]
    if "-logFile" not in args.game_args:
        game_args += ["-logFile", os.path.join(folder, "player.log")]
    game_args += args.game_args

    # Detached, so the game outlives this script
    options = {"stdin": subprocess.DEVNULL, "stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    if os.name == "nt":
        options["creationflags"] = subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP
    else:
        options["start_new_session"] = True
    process = subprocess.Popen(game_args, **options)

    with open(pid_path(folder), "w") as file:
        file.write(str(process.pid))

    commands = ["waitfor scene=MenuScene"]
    if args.size:
        # The game applies its saved resolution as the menu loads, so set the size after that, twice
        width, _, height = args.size.lower().partition("x")
        commands += [f"window {width} {height}", "wait 2", f"window {width} {height}", "wait 1"]
    commands.append("state")

    # The first launch can take a while: the game scans the song folders before the menu opens
    results = run(folder, commands, max(args.timeout, 120))
    if results is None:
        sys.exit(1)
    print("\n".join(results))
    print(f"started (pid {process.pid}); remote folder {folder}")


def command_do(args, folder):
    if not args.commands:
        sys.exit("error: give at least one command")

    results = run(folder, args.commands, args.timeout)
    if results is None:
        sys.exit(1)
    print("\n".join(results))
    if any(" => error" in line for line in results):
        sys.exit(1)


def command_stop(args, folder):
    pid = read_pid(folder)
    if not is_running(pid):
        print("the game is not running")
    else:
        # The game saves on the way out on Linux and macOS; on Windows this ends it at once
        os.kill(pid, signal.SIGTERM)
        deadline = time.monotonic() + 10
        while is_running(pid) and time.monotonic() < deadline:
            time.sleep(POLL_SECONDS)
        if is_running(pid):
            sys.exit(f"error: the game (pid {pid}) is still running")
        print("stopped")

    if os.path.exists(pid_path(folder)):
        os.remove(pid_path(folder))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dir", help=argparse.SUPPRESS)
    parser.add_argument("--timeout", type=float, default=float(os.environ.get("YARG_REMOTE_TIMEOUT", 60)),
        help=argparse.SUPPRESS)
    subcommands = parser.add_subparsers(dest="subcommand", required=True)

    start = subcommands.add_parser("start")
    start.add_argument("game")
    start.add_argument("--size", help="window size, e.g. 1600x900")
    start.add_argument("--data", help="folder for the game's data")

    do = subcommands.add_parser("do")
    do.add_argument("commands", nargs="*")

    subcommands.add_parser("stop")

    # Everything after "--" goes to the game as it is
    argv = sys.argv[1:]
    game_args = []
    if "--" in argv:
        split = argv.index("--")
        argv, game_args = argv[:split], argv[split + 1:]

    args = parser.parse_args(argv)
    args.game_args = game_args
    folder = remote_dir(args)
    {"start": command_start, "do": command_do, "stop": command_stop}[args.subcommand](args, folder)


if __name__ == "__main__":
    main()
