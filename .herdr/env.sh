# Source before any dotnet/build command: source .herdr/env.sh
# Toolchains and caches live in the repo (.tools/) so sandboxed agents can write them.
VISE_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$VISE_ROOT/.tools/bin:$DOTNET_ROOT:$PATH"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1   # host has no libicu and no sudo
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_CLI_HOME="$VISE_ROOT/.tools/dotnet-home"
export NUGET_PACKAGES="$VISE_ROOT/.tools/nuget/packages"
export NUGET_HTTP_CACHE_PATH="$VISE_ROOT/.tools/nuget/http"
