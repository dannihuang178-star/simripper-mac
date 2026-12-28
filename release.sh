#!/bin/zsh
# Builds dist/sim_studio-VERSION-macos-arm64.zip: the add-on with a simripper that needs no .NET installation.
set -e
cd ${0:A:h}
version=$(sed -n 's/^version = "\(.*\)"/\1/p' blender_addon/sim_studio/blender_manifest.toml)
out="$PWD/dist/sim_studio-$version-macos-arm64.zip"
mkdir -p dist
rm -f "$out"          # never leave an old package behind when a step fails
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp -R blender_addon/sim_studio "$stage/sim_studio"
rm -rf "$stage/sim_studio/__pycache__"
# Homebrew's .NET brings its own runtime, which needs other Homebrew libraries. Hiding its packs folder makes
# the SDK download Microsoft's portable build from NuGet. A copy of the sources keeps the normal build untouched.
mkdir "$stage/src"
cp -R SimRipperMac.csproj cli shim upstream "$stage/src/"
dotnet publish "$stage/src/SimRipperMac.csproj" -c Release -r osx-arm64 --self-contained -p:DebugType=none \
  -p:NetCoreTargetingPackRoot="$stage/none" -p:AllowMissingPrunePackageData=true -v q --nologo -o "$stage/sim_studio/bin"
for f in "$stage"/sim_studio/bin/{simripper,*.dylib}; do
  if otool -L "$f" | tail -n +2 | grep -E '/opt/homebrew|/usr/local'; then echo "Error: ${f:t} needs libraries that other Macs do not have" >&2; exit 1; fi
done
cp LICENSE THIRD_PARTY.md "$stage/sim_studio/"
# Tells Blender that this package only fits Apple silicon Macs.
sed -i '' 's/^license = /platforms = ["macos-arm64"]\nlicense = /' "$stage/sim_studio/blender_manifest.toml"
/Applications/Blender.app/Contents/MacOS/Blender --command extension build --source-dir "$stage/sim_studio" --output-filepath "$out"
shasum -a 256 "$out"
