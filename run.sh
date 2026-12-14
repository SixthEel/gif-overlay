#!/usr/bin/env bash
#
# Build and launch the GIF Overlay app.
#
# Every argument is forwarded straight to the app, so this script does not need to know what
# the app's flags are.
#
#   ./run.sh                                        build and start the app
#   ./run.sh --selftest fixtures/anim_40x24_3f.gif  report what this platform supports
#   CONFIG=Release ./run.sh                         launch a Release build instead

set -euo pipefail

if [[ "${1:-}" == "-h" || "${1:-}" == "--help" ]]; then
  cat <<'USAGE'
Usage: ./run.sh [app arguments...]

Builds src/GifOverlay and launches it, passing any arguments through to the app.

  ./run.sh                                        start the app
  ./run.sh --selftest fixtures/anim_40x24_3f.gif  platform capability report

Environment:
  CONFIG=Release   build and launch in Release instead of Debug
USAGE
  exit 0
fi

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$REPO_ROOT/src/GifOverlay/GifOverlay.csproj"
CONFIG="${CONFIG:-Debug}"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "error: 'dotnet' was not found on PATH. Install the .NET 10 SDK first." >&2
  exit 1
fi

if [[ ! -f "$PROJECT" ]]; then
  echo "error: project not found at $PROJECT" >&2
  exit 1
fi

# The app opens real windows, so it needs a desktop session. Catching that here gives a far
# clearer message than Avalonia's startup failure would.
if [[ "$(uname -s)" == "Linux" && -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
  echo "error: no graphical session found (neither DISPLAY nor WAYLAND_DISPLAY is set)." >&2
  echo "       This app needs a desktop session to open its windows." >&2
  exit 1
fi

echo "==> starting GIF Overlay ($CONFIG)"
exec dotnet run --project "$PROJECT" -c "$CONFIG" --no-launch-profile -- "$@"
