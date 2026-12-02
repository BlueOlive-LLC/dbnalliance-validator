#!/usr/bin/env bash
# Copies the DBNAlliance Schematron rules from github.com/dbnalliance/published-documents into
# src/DBNAlliance.Validation/Rules and records the commit in SOURCE.json.
#
# Usage: scripts/sync-rules.sh [commit]     (default: the latest commit on the default branch)
# Then rebuild and run the tests: a rules change that breaks anything shows up there.
set -euo pipefail

repo="https://github.com/dbnalliance/published-documents"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
rules="$root/src/DBNAlliance.Validation/Rules"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

git clone --quiet "$repo" "$work/published-documents"
cd "$work/published-documents"
if [[ $# -ge 1 ]]; then
  git checkout --quiet "$1"
fi

commit="$(git rev-parse HEAD)"
date="$(git log -1 --format=%cs)"

shopt -s nullglob
files=(schematrons/*.sch)
if [[ ${#files[@]} -eq 0 ]]; then
  echo "No .sch files found in schematrons/ at $commit" >&2
  exit 1
fi

rm -f "$rules"/*.sch
cp "${files[@]}" "$rules/"

cat > "$rules/SOURCE.json" <<EOF
{
  "repository": "$repo",
  "path": "schematrons",
  "commit": "$commit",
  "commitDate": "$date",
  "attribution": "Schematron rules are the work product of the Digital Business Networks Alliance (DBNAlliance), republished unmodified with attribution as permitted by the DBNAlliance published documents. Their inclusion does not imply that DBNAlliance sponsors, endorses or recommends this software."
}
EOF

echo "Copied ${#files[@]} rule files from $repo @ $commit ($date)."
echo "New or renamed files must also be added to DocumentProfiles in src/DBNAlliance.Validation/Profiles/DocumentProfile.cs."
