#!/usr/bin/env bash
# simplify-helper-programs-ui D7 (spec test-applications "Release gate on the test VM"):
# - no workflow other than release.yml references the self-hosted runner (labels self-hosted,
#   appstart-test-vm, appstart-proxmox-host) or the environment release-vm;
# - release.yml starts only on tags v*.*.* and workflow_dispatch (no pull_request, pull_request_target,
#   branch pushes or other triggers).
# Exit code 1 with the name of every offending workflow.
set -uo pipefail
dir="${1:-.github/workflows}"
fail=0
pattern='self-hosted|appstart-test-vm|appstart-proxmox-host|release-vm'

for f in "$dir"/*.yml "$dir"/*.yaml; do
  [ -e "$f" ] || continue
  name="$(basename "$f")"
  [ "$name" = "release.yml" ] && continue
  # Comments do not count.
  if sed 's/#.*$//' "$f" | grep -Eq "$pattern"; then
    echo "::error file=$f::$name references the self-hosted test VM runner; only release.yml may do that."
    fail=1
  fi
done

release="$dir/release.yml"
if [ -e "$release" ]; then
  body="$(sed 's/#.*$//' "$release")"
  if echo "$body" | grep -Eq '^\s*(pull_request|pull_request_target|workflow_run|schedule|issue_comment|repository_dispatch|merge_group)\s*:'; then
    echo "::error file=$release::release.yml must start only on tags v*.*.* and workflow_dispatch."
    fail=1
  fi
  if echo "$body" | grep -Eq '^\s*branches(-ignore)?\s*:'; then
    echo "::error file=$release::release.yml must not start on branch pushes."
    fail=1
  fi
fi

[ "$fail" -eq 0 ] && echo "Runner guard: OK"
exit "$fail"
