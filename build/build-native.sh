#!/usr/bin/env bash
# Build the Nodora native engine (the cgo bridge) as a shared library for the
# host platform and place it under runtimes/<rid>/native so the .NET projects
# can load it via P/Invoke.
#
# The bridge source lives in the core repo as package nodora.org/nodora/bridge
# and is built at the pinned version below, so it can never drift from the
# engine it wraps. Override the pin with the NODORA_VERSION env var.
#
# Requires Go 1.24+ with cgo enabled (a working C toolchain, and objcopy on Linux).
set -euo pipefail

NODORA_VERSION="${NODORA_VERSION:-v0.6.1}"

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root_dir="$(cd "$script_dir/.." && pwd)"

goos="$(go env GOOS)"
goarch="$(go env GOARCH)"

case "$goarch" in
  amd64) rid_arch="x64" ;;
  arm64) rid_arch="arm64" ;;
  *) echo "unsupported GOARCH: $goarch" >&2; exit 1 ;;
esac

case "$goos" in
  windows) exec pwsh "$script_dir/build-native.ps1" ;;
  linux)   rid="linux-$rid_arch"; libname="libnodora_native.so" ;;
  darwin)  rid="osx-$rid_arch";  libname="libnodora_native.dylib" ;;
  *) echo "unsupported GOOS: $goos" >&2; exit 1 ;;
esac

out_dir="$root_dir/runtimes/$rid/native"
mkdir -p "$out_dir"

echo "Building $libname for $rid from nodora.org/nodora/bridge@$NODORA_VERSION ..."

# Build the bridge package straight out of the pinned core module. A throwaway
# module gives `go build` the version pin without vendoring any bridge source.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
(
  cd "$work"
  go mod init nodora-native-build >/dev/null
  go get "nodora.org/nodora/bridge@${NODORA_VERSION}" >/dev/null

  if [ "$goos" != linux ]; then
    CGO_ENABLED=1 go build -buildmode=c-shared \
      -o "$out_dir/$libname" nodora.org/nodora/bridge
    exit
  fi

  # On Linux the engine is wrapped by native/linux.c, see there for why.
  # Its functions are renamed so that the wrappers can take their names.
  CGO_ENABLED=1 go build -buildmode=c-archive \
    -o libnodora.a nodora.org/nodora/bridge

  functions="NodoraNewEngine NodoraDestroyEngine NodoraEngineRegisterFunction"
  functions+=" NodoraEngineCompile NodoraEngineCompileWithSchemas NodoraEngineNewEvaluator NodoraEvaluate"
  functions+=" NodoraDestroyEvaluator NodoraAlloc NodoraFree"
  renames=()
  for f in $functions; do
    renames+=(--redefine-sym "$f=go_$f")
  done
  "${OBJCOPY:-objcopy}" "${renames[@]}" libnodora.a

  # Export the wrappers only. nodelete: the Go runtime cannot be unloaded.
  echo "{ global: ${functions// /; }; local: *; };" > exports.map

  # CC may hold a command with arguments
  $(go env CC) -O2 -Wall -Werror -fPIC -shared \
    -o "$out_dir/$libname" "$root_dir/native/linux.c" libnodora.a \
    -Wl,--version-script=exports.map -Wl,-Bsymbolic -Wl,-z,nodelete \
    -Wl,-z,relro -Wl,-z,defs -Wl,--strip-debug -lpthread -lresolv
)

# The generated C header is not needed by the .NET binding.
rm -f "$out_dir"/*.h

echo "Wrote $out_dir/$libname"
