#!/usr/bin/env bash
# Downloads the official OASIS UBL 2.3 schemas into <target>/UBL-2.3, the layout the validator expects
# (UBL-2.3/xsd/maindoc/UBL-Invoice-2.3.xsd and so on).
#
# Usage: scripts/fetch-ubl-xsd.sh [target]   (default: ./schemas)
# Then set Validator:SchemaDirectory (API) or pass --schemas (CLI) to the same folder.
set -euo pipefail

target="${1:-schemas}"
url="${UBL_ZIP_URL:-https://docs.oasis-open.org/ubl/os-UBL-2.3/UBL-2.3.zip}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

echo "Downloading $url"
curl --fail --location --silent --show-error -o "$work/ubl.zip" "$url"
unzip -q "$work/ubl.zip" -d "$work/extract"

# Find the folder that contains xsd/maindoc, wherever the package puts it.
maindoc="$(find "$work/extract" -type f -name 'UBL-Invoice-2.3.xsd' -path '*/xsd/maindoc/*' | head -n 1)"
if [[ -z "$maindoc" ]]; then
  echo "UBL-Invoice-2.3.xsd not found in the package. Set UBL_ZIP_URL to the UBL 2.3 zip." >&2
  exit 1
fi
package_root="$(dirname "$(dirname "$(dirname "$maindoc")")")"

mkdir -p "$target"
rm -rf "$target/UBL-2.3"
mkdir -p "$target/UBL-2.3"
cp -R "$package_root/xsd" "$target/UBL-2.3/"

echo "UBL 2.3 schemas installed in $target/UBL-2.3/xsd"
