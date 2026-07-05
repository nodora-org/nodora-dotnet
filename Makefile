.PHONY: native build test pack example clean

# Build the native engine for the host platform into runtimes/<rid>/native.
native:
	bash build/build-native.sh

# Build the managed library (native engine is only required to run, not build).
build:
	dotnet build src/Nodora/Nodora.csproj -c Release

# Build the native engine, then run the test suite against it.
test: native
	dotnet test tests/Nodora.Tests/Nodora.Tests.csproj

# Run the example.
example: native
	dotnet run --project examples/Basic

# Produce the NuGet package (expects runtimes/ to be populated for the targets
# you want to ship; CI builds these per platform).
pack: build
	dotnet pack src/Nodora/Nodora.csproj -c Release -o dist

clean:
	dotnet clean src/Nodora/Nodora.csproj || true
	rm -rf runtimes dist
	find . -type d -name bin -prune -exec rm -rf {} + 2>/dev/null || true
	find . -type d -name obj -prune -exec rm -rf {} + 2>/dev/null || true
