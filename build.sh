#!/bin/bash
# Builds the client for each runtime it targets, and the server. Needs the .NET 11 SDK, which builds both.
set -euo pipefail
cd "$(dirname "$0")"
dotnet build src/Bench/Bench.csproj -c Release -nologo -v quiet
dotnet build src/Server/Server.csproj -c Release -nologo -v quiet
