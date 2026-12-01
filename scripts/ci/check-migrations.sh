#!/usr/bin/env bash
# Fails when a pull request adds migrations out of order: more than one migration, or one whose
# timestamp is not later than the newest migration on the base branch. Such a migration was
# generated against an older snapshot; regenerate it on top of current main instead
# (see AGENTS.md "Database Migrations").
#
# Usage: check-migrations.sh <base-ref> <head-ref>
#   CI passes the merge commit's parents: HEAD^1 (the base branch tip) and HEAD.
set -euo pipefail

base=${1:?base ref}
head=${2:?head ref}
dir=src/TacticusPlanner.Persistence/Migrations
# A migration is its main file: <14-digit timestamp>_<Name>.cs (not .Designer.cs, not the snapshot).
pattern="^$dir/[0-9]{14}_[A-Za-z0-9_]+\.cs$"

migrations() { grep -E "$pattern" | grep -v '\.Designer\.cs$' || true; }

added=$(git diff --name-only --diff-filter=A "$base" "$head" -- "$dir" | migrations)
if [ -z "$added" ]; then
  echo "No migration added."
  exit 0
fi

echo "Added migrations:"
echo "$added" | sed 's/^/  /'
status=0

count=$(echo "$added" | wc -l)
if [ "$count" -gt 1 ]; then
  echo "::error::This pull request adds $count migrations. Add one migration per pull request: remove them and run 'dotnet ef migrations add' once on top of current main."
  status=1
fi

newest_base=$(git ls-tree --name-only "$base" -- "$dir/" | migrations | xargs -r -n1 basename | sort | tail -1)
newest_ts=${newest_base:0:14}
echo "Newest migration on the base branch: ${newest_base:-none}"
while IFS= read -r file; do
  name=$(basename "$file")
  if [ -n "$newest_ts" ] && [[ ! "${name:0:14}" > "$newest_ts" ]]; then
    echo "::error file=$file::$name is not newer than $newest_base on the base branch. Remove it, update from main, and run 'dotnet ef migrations add' again so it is generated on top of the current snapshot."
    status=1
  fi
done <<< "$added"

[ "$status" -eq 0 ] && echo "Migration order OK."
exit "$status"
