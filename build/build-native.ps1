# Build the Nodora native engine (the cgo bridge) as a shared library for the
# host platform and place it under runtimes/<rid>/native so the .NET projects
# can load it via P/Invoke.
#
# The bridge source lives in the core repo as package nodora.org/nodora/bridge
# and is built at the pinned version below, so it can never drift from the
# engine it wraps. Override the pin with the NODORA_VERSION env var.
#
# Requires Go 1.24+ with cgo enabled (a working C toolchain, e.g. the MinGW-w64
# gcc that ships with TDM-GCC or MSYS2 on Windows).
$ErrorActionPreference = "Stop"

$nodoraVersion = if ($env:NODORA_VERSION) { $env:NODORA_VERSION } else { "v0.2.2" }

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Resolve-Path (Join-Path $scriptDir "..")

$goos = (& go env GOOS).Trim()
$goarch = (& go env GOARCH).Trim()

switch ($goarch) {
    "amd64" { $ridArch = "x64" }
    "arm64" { $ridArch = "arm64" }
    default { throw "unsupported GOARCH: $goarch" }
}

switch ($goos) {
    "windows" { $rid = "win-$ridArch";   $libname = "nodora.dll" }
    "linux"   { $rid = "linux-$ridArch"; $libname = "libnodora.so" }
    "darwin"  { $rid = "osx-$ridArch";   $libname = "libnodora.dylib" }
    default   { throw "unsupported GOOS: $goos" }
}

$outDir = Join-Path $rootDir "runtimes/$rid/native"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

Write-Host "Building $libname for $rid from nodora.org/nodora/bridge@$nodoraVersion ..."

# Build the bridge package straight out of the pinned core module. A throwaway
# module gives `go build` the version pin without vendoring any bridge source.
$work = New-Item -ItemType Directory -Path (Join-Path ([System.IO.Path]::GetTempPath()) ([System.IO.Path]::GetRandomFileName()))
Push-Location $work
try {
    & go mod init nodora-native-build | Out-Null
    & go get "nodora.org/nodora/bridge@$nodoraVersion" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "go get failed" }
    $env:CGO_ENABLED = "1"
    & go build -buildmode=c-shared `
        -ldflags "-X nodora.org/nodora.Version=$nodoraVersion" `
        -o (Join-Path $outDir $libname) nodora.org/nodora/bridge
    if ($LASTEXITCODE -ne 0) { throw "go build failed" }
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

# The generated C header is not needed by the .NET binding.
Get-ChildItem -Path $outDir -Filter *.h -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host "Wrote $(Join-Path $outDir $libname)"
