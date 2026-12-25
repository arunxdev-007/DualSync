#!/bin/sh
set -eu
case "$(uname -s)" in
  Linux)
    cc -std=c11 -D_POSIX_C_SOURCE=200809L -O2 -Wall -Wextra -Werror native/linux.c -o "$1" $(pkg-config --cflags --libs libpulse json-c)
    ;;
  Darwin)
    xcrun swiftc -O -swift-version 5 -framework CoreAudio native/mac.swift -o "$1"
    ;;
  *) echo "Build this helper on Linux or macOS" >&2; exit 1 ;;
esac
