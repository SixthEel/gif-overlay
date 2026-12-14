#!/usr/bin/env bash
#
# Produce a distributable Release build in dist/.
#
# By default this makes a SELF-CONTAINED build, which bundles the .NET runtime so the result runs
# on a machine that has no .NET installed. Use --framework-dependent for a much smaller build that
# requires the .NET 10 runtime to be present.

set -euo pipefail

usage() {
  cat <<'USAGE'
Usage: ./build.sh [options]

Runs the test suite, then publishes a Release build into dist/.

Options:
  --framework-dependent, --fd   publish without bundling the .NET runtime (much smaller)
  --self-contained              publish with the runtime bundled (default)
  --skip-tests, --no-tests      publish without running the test suite first
  -h, --help                    show this help

Environment:
  RID=linux-x64                 override the target runtime identifier
                                (default: derived from this machine's OS and architecture)
USAGE
}

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$REPO_ROOT/src/GifOverlay/GifOverlay.csproj"
TESTS="$REPO_ROOT/tests/GifOverlay.Tests/GifOverlay.Tests.csproj"
DIST="$REPO_ROOT/dist"

SELF_CONTAINED=1
RUN_TESTS=1

while [[ $# -gt 0 ]]; do
  case "$1" in
    -h|--help) usage; exit 0 ;;
    --self-contained) SELF_CONTAINED=1; shift ;;
    --framework-dependent|--fd) SELF_CONTAINED=0; shift ;;
    --skip-tests|--no-tests) RUN_TESTS=0; shift ;;
    *) echo "error: unknown option '$1'" >&2; echo >&2; usage >&2; exit 2 ;;
  esac
done

if ! command -v dotnet >/dev/null 2>&1; then
  echo "error: 'dotnet' was not found on PATH. Install the .NET 10 SDK first." >&2
  exit 1
fi

if [[ ! -f "$PROJECT" ]]; then
  echo "error: project not found at $PROJECT" >&2
  exit 1
fi

# Map this machine onto a *portable* runtime identifier.
#
# `dotnet --info` reports a distro-flavoured RID such as "ubuntu.26.04-x64". Publishing against
# that would tie the output to one Ubuntu release, so translate it to the generic form instead.
detect_rid() {
  local arch
  arch="$(uname -m)"

  case "$(uname -s)" in
    Linux)
      case "$arch" in
        x86_64|amd64) echo "linux-x64" ;;
        aarch64|arm64) echo "linux-arm64" ;;
        armv7l) echo "linux-arm" ;;
        *) echo "" ;;
      esac ;;
    Darwin)
      case "$arch" in
        arm64) echo "osx-arm64" ;;
        x86_64) echo "osx-x64" ;;
        *) echo "" ;;
      esac ;;
    MINGW*|MSYS*|CYGWIN*)
      case "$arch" in
        x86_64|amd64) echo "win-x64" ;;
        aarch64|arm64) echo "win-arm64" ;;
        *) echo "" ;;
      esac ;;
    *) echo "" ;;
  esac
}

if [[ -z "${RID:-}" ]]; then
  RID="$(detect_rid)"
fi

if [[ -z "$RID" ]]; then
  echo "error: could not work out a runtime identifier for this machine." >&2
  echo "       Re-run with one, for example: RID=linux-x64 ./build.sh" >&2
  exit 1
fi

if [[ $RUN_TESTS -eq 1 ]]; then
  echo "==> running tests"
  dotnet test "$TESTS" -c Release --nologo
else
  echo "==> skipping tests"
fi

# Publish into a clean directory: switching between self-contained and framework-dependent would
# otherwise leave a confusing mix of files behind.
if [[ -n "$DIST" && "$DIST" != "/" && "$DIST" == "$REPO_ROOT/dist" ]]; then
  rm -rf "$DIST"
fi
mkdir -p "$DIST"

if [[ $SELF_CONTAINED -eq 1 ]]; then
  echo "==> publishing self-contained Release build for $RID"
  dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true -o "$DIST" --nologo
else
  echo "==> publishing framework-dependent Release build for $RID"
  dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained false -o "$DIST" --nologo
fi

EXE="$DIST/GifOverlay"
if [[ "$(uname -s)" == MINGW* || "$(uname -s)" == MSYS* || "$(uname -s)" == CYGWIN* ]]; then
  EXE="$DIST/GifOverlay.exe"
fi

if [[ ! -f "$EXE" ]]; then
  echo "error: expected the app at $EXE but it is missing." >&2
  ls -la "$DIST" >&2
  exit 1
fi

# publish normally sets the executable bit, but a copy through a FAT/network share can lose it.
[[ -x "$EXE" ]] || chmod +x "$EXE"

echo
echo "==> build complete"
echo "    output  : $DIST"
echo "    size    : $(du -sh "$DIST" | cut -f1)"
echo "    launch  : $EXE"
if [[ $SELF_CONTAINED -eq 0 ]]; then
  echo "    note    : needs the .NET 10 runtime installed on the target machine"
fi
echo
echo "    verify it runs:  $EXE --selftest"
