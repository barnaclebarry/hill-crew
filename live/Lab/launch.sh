#!/bin/sh
# Runs inside one disposable, unprivileged Linux container. Only the game snapshot
# and this run's requested binaries are mounted, both read-only. No Steam profile.
set -eu
umask 077
mkdir -p "$XDG_RUNTIME_DIR" /lab/runs /lab/game/Mods /lab/game/UserData
chmod 700 "$XDG_RUNTIME_DIR"
# Linux abstract X11 sockets are visible across a shared loopback namespace.
if [ "${HILLCREW_LAB_PEER:-0}" = "2" ]; then export DISPLAY=:94; else export DISPLAY=:93; fi
Xvfb "$DISPLAY" -screen 0 1100x720x24 -nolisten tcp >/lab/runs/xserver.log 2>&1 &
for i in $(seq 1 50); do
    xdpyinfo >/dev/null 2>&1 && break
    sleep .1
done
xdpyinfo >/dev/null
echo display-ready
wineboot -i > /lab/runs/wineboot.log 2>&1
wineserver -w
echo wine-ready
ln -s /snapshot/dotnet "$WINEPREFIX/drive_c/Program Files/dotnet"
export DOTNET_ROOT='C:\Program Files\dotnet'
export DOTNET_ROOT_X64="$DOTNET_ROOT"
export DOTNET_MULTILEVEL_LOOKUP=0
export WINEDLLOVERRIDES='version=n,b'
cd /lab/game
# Keep the 4.5 GB read-only Unity data on its existing volume. Only loader
# state, generated files and the disposable game profile require write access.
ln -s '/snapshot/game/over the hill_Data' 'over the hill_Data'
for f in 'over the hill.exe' baselib.dll UnityPlayer.dll UnityCrashHandler64.exe GameAssembly.dll D3D12 version.dll MelonLoader UserLibs; do
    cp -r "/snapshot/game/$f" .
done
cp /fixture/HillCrew.dll Mods/
cp /fixture/HillCrew.LiveProbe.dll Mods/
if [ "${HILLCREW_LAB_ENGINE:-0}" = "1" ]; then
    cp /fixture/HillCrew.EngineTests.dll Mods/
    mkdir /lab/runs/engine
    printf %s "$HILLCREW_LAB_RUN" > /lab/runs/engine/armed.txt
fi
case "${HILLCREW_LAB_PEER:-0}" in
    0) ;;
    1|2)
        test "$HILLCREW_LAB_ENGINE" = 1
        # No host network, published port or other player data is needed.
        test "$(ls /sys/class/net)" = lo
        cp /fixture/HillCrew.DuoTests.dll Mods/
        mkdir /lab/runs/duo
        printf %s "$HILLCREW_LAB_RUN" > /lab/runs/duo/armed.txt
        ;;
    *) exit 64 ;;
esac
cp /fixture/HillCrew.json UserData/
printf %s "$HILLCREW_LAB_RUN" > /lab/runs/armed.txt
export HILLCREW_LAB_DIR='Z:\lab\runs'
echo fixture-ready
case "$1" in
    window)
        # The offscreen software renderer can take over a second per Unity frame.
        export HILLCREW_LAB_RENDER=1
        export LP_NUM_THREADS=4
        if [ "${HILLCREW_LAB_PEER:-0}" = 0 ]; then
            set -- -force-d3d11 -screen-width 960 -screen-height 540 -screen-fullscreen 0
        else
            set -- -force-d3d11 -screen-width 640 -screen-height 360 -screen-fullscreen 0
        fi
        ;;
    batch) set -- -batchmode -nographics ;;
    *) exit 64 ;;
esac
echo starting-player
set +e
wine './over the hill.exe' "$@" -noaudio -logFile 'Z:\lab\runs\unity.log' \
    --melonloader.agfoffline --melonloader.disablestartscreen --melonloader.hideconsole \
    >/lab/runs/wine.log 2>&1
code=$?
printf 'player-exit %s\n' "$code"
if [ -r /sys/fs/cgroup/memory.events ]; then
    grep -E '^(max|oom|oom_kill) ' /sys/fs/cgroup/memory.events || true
fi
exit "$code"
