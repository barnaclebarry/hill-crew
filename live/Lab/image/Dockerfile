# Local game test runtime. Build context must only contain this image definition.
FROM debian:trixie-slim@sha256:faa19aad47c2bab02ff384beff2e98af8a452d6a089015a639b502e123d48979
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      wine wine64 xvfb xauth x11-utils xdotool scrot fonts-dejavu-core \
      libgl1-mesa-dri libglx-mesa0 mesa-vulkan-drivers libvulkan1 libopengl0 \
      libpulse0 libasound2t64 libxcomposite1 libxinerama1 libxrender1 libxcursor1 libxi6 libxrandr2 \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 10001 --create-home --shell /bin/sh lab \
    && install -d -m 0700 -o lab -g lab /lab /lab/game /lab/runs
USER 10001:10001
WORKDIR /lab
ENV HOME=/home/lab WINEARCH=win64 WINEPREFIX=/lab/prefix WINEDEBUG=-all \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 LIBGL_ALWAYS_SOFTWARE=1 XDG_RUNTIME_DIR=/tmp/hill-crew
