#!/usr/bin/env bash
# PostToolUse hook for Edit|Write. Checks the file Claude just changed against the mechanical
# rules in CLAUDE.md and, if something looks wrong, exits 2 so the message goes back to Claude.
# It never blocks the edit itself and stays silent for files it does not cover.
#
# Plain bash + grep + sed on purpose: no jq, node or pwsh needed, so it runs the same in
# Git Bash on Windows and on macOS/Linux.

payload=$(cat)

# Pull "file_path" out of the hook's JSON input and undo JSON escaping of Windows backslashes.
file=$(printf '%s' "$payload" | tr -d '\n' | sed -n 's/.*"file_path"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | sed 's/\\\\/\//g')
[ -n "$file" ] && [ -f "$file" ] || exit 0

case "$file" in
  */bin/*|*/obj/*) exit 0 ;;
esac

problems=""
add() { problems="${problems}  - $1"$'\n'; }

# Rules for Inventory.Core: no package or project references, and no HTTP, JSON or configuration.
case "$file" in
  */src/Inventory.Core/Inventory.Core.csproj)
    if grep -qE '<(PackageReference|ProjectReference)' "$file"; then
      add "Inventory.Core.csproj must have no PackageReference or ProjectReference (CLAUDE.md: Rules)."
    fi
    ;;
  */src/Inventory.Core/*.cs)
    while IFS= read -r hit; do
      add "line ${hit%%:*}: Inventory.Core must not mention HTTP, JSON or configuration: ${hit#*:}"
    done < <(grep -nE 'System\.Net|System\.Text\.Json|Newtonsoft|Microsoft\.Extensions\.(Configuration|Options|Http)|HttpClient|IConfiguration|JsonSerializer|\[Json' "$file")
    ;;
esac

# Rules for all production code under src/.
case "$file" in
  */src/*.cs)
    while IFS= read -r hit; do
      add "line ${hit%%:*}: blocking on async code (.Result / .Wait() / GetAwaiter().GetResult()): ${hit#*:}"
    done < <(grep -nE '\.Wait\(\)|GetAwaiter\(\)\.GetResult\(\)|\.Result([^A-Za-z0-9_<]|$)' "$file" | grep -vE '[Oo]utcome\.Result')

    while IFS= read -r hit; do
      add "line ${hit%%:*}: read time from the injected TimeProvider, not the system clock: ${hit#*:}"
    done < <(grep -nE 'DateTime(Offset)?\.(Utc)?Now' "$file")

    while IFS= read -r hit; do
      add "line ${hit%%:*}: Task.Delay must take the injected TimeProvider: ${hit#*:}"
    done < <(grep -nE 'Task\.Delay\(' "$file" | grep -viE 'timeProvider')

    while IFS= read -r hit; do
      add "line ${hit%%:*}: get HttpClient from IHttpClientFactory.CreateClient(...), do not construct it: ${hit#*:}"
    done < <(grep -nE 'new HttpClient\(' "$file")
    ;;
esac

if [ -n "$problems" ]; then
  {
    echo "CLAUDE.md rule check on ${file}:"
    printf '%s' "$problems"
    echo "Fix these, or explain why the match is a false positive."
  } >&2
  exit 2
fi

exit 0
