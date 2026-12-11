#!/bin/sh
# Builds the Marketplace package dist/GhostRex_<version>.lplug4: a Release build into a temporary folder
# (so a plugin you run from this checkout keeps pointing at the Debug build), then logiplugintool pack
# and verify. Needs the .NET 10 SDK and LogiPluginTool (dotnet tool install -g LogiPluginTool).
set -e
repo=$(cd "$(dirname "$0")/.." && pwd)
export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"
[ -d "$HOME/.dotnet" ] && export DOTNET_ROOT="$HOME/.dotnet"
version=$(sed -n 's/^version: *//p' "$repo/src/package/metadata/LoupedeckPackage.yaml" | tr . _)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/link" "$repo/dist"
dotnet build "$repo/src/GhostRexPlugin.csproj" -c Release -p:BaseOutputPath="$work/out/" -p:PluginDir="$work/link/" -nologo -v quiet
out="$repo/dist/GhostRex_$version.lplug4"
rm -f "$out"
logiplugintool pack "$work/out/Release/" "$out"
logiplugintool verify "$out"
echo "Package: $out"
