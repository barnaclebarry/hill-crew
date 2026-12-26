#!/bin/bash
# Standard streams stay inside docker exec. The only destination is the local
# player's fixed loopback port, in an isolated two-container network namespace.
set -eu
test "$HILLCREW_LAB_PLAY" = 1
test "$(ls /sys/class/net)" = lo
case "$HILLCREW_LAB_PEER" in
    1) port=34820 ;;
    2) port=34821 ;;
    *) exit 64 ;;
esac
events=/lab/runs/duo/events.jsonl
for i in $(seq 1 1100); do
    if grep -q '"pass":false' "$events" 2>/dev/null; then exit 1; fi
    if grep -q '"play-listening"' "$events" 2>/dev/null; then
        exec 3<>/dev/tcp/127.0.0.1/$port
        cat <&3 &
        reader=$!
        cat >&3
        kill "$reader" 2>/dev/null || true
        exit 0
    fi
    sleep .2
done
exit 2
