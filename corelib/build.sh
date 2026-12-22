#!/bin/bash
# Builds a private dotnet root in which the shared framework's System.Private.CoreLib is rebuilt from source, for a
# variant to run on (see variants/), and any libraries corelib/<name>/libs names, one per line, such as
# System.Net.Sockets. Only managed assemblies are rebuilt, so this needs no native toolchain, and serves changes
# confined to managed code, such as the thread pool's and the socket engine's. A rebuilt assembly is IL only, without
# the ready-to-run code of the installed one; a variant rebuilding it unchanged is the control for that.
#
#   corelib/build.sh [-f <dotnet dir>] [-o <root name>] <name>
#
# corelib/<name>/ref names the dotnet/runtime tag or commit to build, and the *.patch files beside it, if any, are
# applied to it in order with git am. Without a ref file the root keeps the shared framework as installed, the
# version corelib/<name>/fx names.
#
# The runtime clone, its worktrees, the NuGet packages its build restores and the roots go under $TPBENCH_WORK
# (default ./work), each worktree on a local branch named corelib-<name>; ./roots links to its roots.
# The shared framework copied is the one whose version matches the ref in the dotnet directory -f names, such as an
# unpacked runtime archive, or else in the installed dotnet's. The root is roots/<root name>, -o's or else <name>.
set -euo pipefail
cd "$(dirname "$0")/.."

installed=$(dirname "$(readlink -f "$(command -v dotnet)")")
root_name=
while getopts f:o: opt; do
    case $opt in
        f) installed=$(readlink -f "$OPTARG") ;;
        o) root_name=$OPTARG ;;
        *) exit 2 ;;
    esac
done
shift $((OPTIND - 1))
name=${1:?usage: corelib/build.sh [-f <dotnet dir>] [-o <root name>] <name>}
root_name=${root_name:-$name}
[[ -d corelib/$name ]] || { echo "no corelib/$name" >&2; exit 1; }
work=${TPBENCH_WORK:-$PWD/work}
roots=$work/roots
clone=$work/runtime
export NUGET_PACKAGES=$work/nuget
export DOTNET_CLI_TELEMETRY_OPTOUT=1

ref=
if [[ -f corelib/$name/ref ]]; then
    ref=$(tr -d '[:space:]' <corelib/$name/ref)
    fx=${ref#v}
else
    fx=$(tr -d '[:space:]' <corelib/$name/fx)
fi
[[ -d $installed/shared/Microsoft.NETCore.App/$fx ]] || { echo "shared framework $fx is not installed in $installed" >&2; exit 1; }

if [[ -n $ref ]]; then
    if [[ ! -d $clone ]]; then
        mkdir -p "$work"
        git clone --filter=blob:none --no-checkout https://github.com/dotnet/runtime "$clone"
    fi
    git -C "$clone" rev-parse -q --verify "$ref^{commit}" >/dev/null || git -C "$clone" fetch origin tag "$ref" ||
        git -C "$clone" fetch origin "$ref"

    tree=$work/runtime-$name
    branch=corelib-$name
    # rebuilt from the ref each time, so that the patches as they stand now are what gets built
    if [[ -d $tree ]]; then
        git -C "$tree" am --abort 2>/dev/null || true
        git -C "$tree" checkout -q -f -B "$branch" "$ref"
        git -C "$tree" clean -q -fd -e artifacts
    else
        git -C "$clone" worktree add -q -f -B "$branch" "$tree" "$ref"
    fi
    shopt -s nullglob
    patches=("$PWD"/corelib/$name/*.patch)
    if ((${#patches[@]})); then
        git -C "$tree" -c user.name=corelib -c user.email=corelib@localhost am -q --committer-date-is-author-date "${patches[@]}"
    fi

    # The repo's analyzer rules are errors in its build, and a patch carried to another ref need not meet them.
    (cd "$tree" && ./build.sh clr.corelib -c Release /p:RunAnalyzers=false)
    corelib=$tree/artifacts/bin/coreclr/linux.x64.Release/IL/System.Private.CoreLib.dll
    libs=()
    if [[ -f corelib/$name/libs ]]; then
        mapfile -t libs < <(grep -vE '^\s*(#|$)' "corelib/$name/libs")
    fi
    for lib in "${libs[@]}"; do
        (cd "$tree" && ./build.sh -projects "$tree/src/libraries/$lib/src/$lib.csproj" -c Release /p:RunAnalyzers=false)
    done
fi

root=$roots/$root_name
rm -rf "$root"
mkdir -p "$root/host" "$root/shared/Microsoft.NETCore.App"
cp -a "$installed/dotnet" "$root/"
cp -a "$installed/host/fxr" "$root/host/"
cp -a "$installed/shared/Microsoft.NETCore.App/$fx" "$root/shared/Microsoft.NETCore.App/"
# ASP.NET Core of the same version, unchanged, for a Kestrel app to run on the root
if [[ -d $installed/shared/Microsoft.AspNetCore.App/$fx ]]; then
    mkdir -p "$root/shared/Microsoft.AspNetCore.App"
    cp -a "$installed/shared/Microsoft.AspNetCore.App/$fx" "$root/shared/Microsoft.AspNetCore.App/"
fi
if [[ -n $ref ]]; then
    cp "$corelib" "$root/shared/Microsoft.NETCore.App/$fx/"
    for lib in "${libs[@]}"; do
        built=("$tree"/artifacts/bin/"$lib"/Release/net*-unix/"$lib".dll)
        ((${#built[@]} == 1)) || { echo "expected one build of $lib, found: ${built[*]}" >&2; exit 1; }
        cp "${built[0]}" "$root/shared/Microsoft.NETCore.App/$fx/"
    done
fi
ln -sfn "$roots" roots
echo "$root"
