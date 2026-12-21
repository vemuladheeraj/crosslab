#!/usr/bin/env bash
# Runs the tests with "crosslab exec". All values come from variables, never from text pasted into this script.
set -euo pipefail

arguments=(exec)
[ -z "$INPUT_ENVIRONMENT" ] || arguments+=("$INPUT_ENVIRONMENT")
arguments+=(--run-name "$INPUT_RUN_NAME")
while IFS= read -r line; do
    [ -z "$line" ] || arguments+=(--results "$line")
done <<< "$INPUT_RESULTS"
[ -z "$INPUT_EVIDENCE" ] || arguments+=(--evidence "$INPUT_EVIDENCE")
while IFS= read -r line; do
    # "--name value" is two arguments; the value may contain spaces.
    [ -z "$line" ] || { [[ "$line" == *" "* ]] && arguments+=("${line%% *}" "${line#* }") || arguments+=("$line"); }
done <<< "$INPUT_OPTIONS"

script=$(mktemp)
trap 'rm -f "$script" "$script.err"' EXIT
printf '%s\n' "$INPUT_COMMAND" > "$script"
code=0
crosslab "${arguments[@]}" -- bash -eo pipefail "$script" 2> >(tee "$script.err" >&2) || code=$?
sleep 1 # Lets tee write its last lines.
run=$(sed -n 's/^Run \([0-9a-f-]\{36\}\)$/\1/p' "$script.err" | head -n 1)
if [ -n "$run" ]; then
    echo "run=$run" >> "$GITHUB_OUTPUT"
    echo "[Results and evidence on CrossLab](${CROSSLAB_URL%/}/#/runs/$run)" >> "$GITHUB_STEP_SUMMARY"
fi
exit "$code"
