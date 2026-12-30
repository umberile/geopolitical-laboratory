#!/usr/bin/env bash
# Runs a command with every .NET/NuGet cache and temp file kept inside this folder.
# Usage: ./dev.sh dotnet test
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export DOTNET_CLI_HOME="$root/.tools/dotnet-home"
export NUGET_PACKAGES="$root/.tools/nuget/packages"
export NUGET_HTTP_CACHE_PATH="$root/.tools/nuget/http"
export NUGET_SCRATCH="$root/.tools/nuget/scratch"
export TMPDIR="$root/.tools/tmp"
export VSTEST_ARTIFACTS_DIRECTORY="$TMPDIR"
export GEOLAB_SAVES="${GEOLAB_SAVES:-$root/saves}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES" "$NUGET_HTTP_CACHE_PATH" "$NUGET_SCRATCH" "$TMPDIR"
exec "$@"
