#!/usr/bin/env bash
# Checks the fork's own pipeline files against the repository they build (aliasmikesoft/mm-bot#3).
#
# The fork follows an active upstream that renames things (MiniRockBot -> RockBot,
# MarimerLLC/rockbot#962). Jenkinsfile and Jenkinsfile.ag name upstream paths: the solution and
# four Dockerfiles. If an upstream sync moves one, this suite fails the sync PR's CI, instead of
# the AG build after it merges. It also pins the defaults #3 decided (DEPLOY_ENABLED off, the
# mirror build argument) and keeps addresses out of this public repository.
#
# Run by the Jenkinsfile's 'Pipeline Self-Tests' stage (shellTests('ci/tests')), in the agent
# image: bash, git, grep, sed and awk only.
set -u

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$REPO_ROOT" || exit 1

PASS=0
FAIL=0

assert() { # assert <description> <command...>
  local desc="$1"; shift
  local out status
  out="$("$@" 2>&1)"; status=$?
  if [ "$status" -eq 0 ]; then
    echo "PASS: $desc"; PASS=$((PASS + 1))
  else
    echo "FAIL: $desc"
    [ -n "$out" ] && printf '%s\n' "$out" | sed 's/^/      /'
    echo "      (exit $status)"
    FAIL=$((FAIL + 1))
  fi
}

# The lines of a Groovy text parameter's ''' default, one per line.
text_default() { # text_default <file> <param-name>
  awk -v name="$2" '
    index($0, "name: '\''" name "'\''") && index($0, "defaultValue: '\'''\'''\''") {
      sub(/.*defaultValue: '\'''\'''\''/, ""); inside = 1
    }
    inside {
      done = sub(/'\'''\'''\''.*/, "")
      if ($0 != "") print
      if (done) exit
    }' "$1"
}

# A string or boolean parameter's default, as written.
param_default() { # param_default <file> <param-name>
  grep -A1 "name: '$2'" "$1" | grep -o "defaultValue: [^,]*" | head -1 | sed -e "s/defaultValue: //" -e "s/^'//" -e "s/'$//"
}

# --- Jenkinsfile (CI) ---------------------------------------------------------------------------
SOLUTION="$(param_default Jenkinsfile SOLUTION_PATH)"
assert "CI's SOLUTION_PATH default ('$SOLUTION') is a file in the repository" \
  test -n "$SOLUTION" -a -f "$SOLUTION"

assert "CI keeps the template's 80% coverage gate (upstream measured 84.0%, #3)" \
  test "$(param_default Jenkinsfile COVERAGE_THRESHOLD)" = "80"

assert "CI points CustomAfterMicrosoftCommonTargets at ci/mesh-test-reporting.targets, which exists" \
  bash -c 'grep -q "env.CustomAfterMicrosoftCommonTargets = \"\${env.WORKSPACE}/ci/mesh-test-reporting.targets\"" Jenkinsfile && test -f ci/mesh-test-reporting.targets'

assert "CI runs this suite" \
  grep -q "shellTests('ci/tests')" Jenkinsfile

# Every MSTest project in the solution must get the coverage collector and logger, which the
# targets file adds by project name.
untargeted() {
  grep -o 'Path="[^"]*\.csproj"' "$SOLUTION" | sed -e 's/^Path="//' -e 's/"$//' | while IFS= read -r proj; do
    if grep -q 'Include="MSTest' "$proj"; then
      case "$(basename "$proj" .csproj)" in
        *Tests) ;;
        *) echo "$proj references MSTest but its name does not end in Tests" ;;
      esac
    fi
  done
}
assert "every MSTest project in the solution matches the targets file's EndsWith('Tests') condition" \
  bash -c "out=\$($(declare -f untargeted); SOLUTION='$SOLUTION' untargeted); [ -z \"\$out\" ] || { echo \"\$out\"; exit 1; }"

assert "the targets file's condition is the one this suite checks" \
  grep -q "Condition=\"\$(MSBuildProjectName.EndsWith('Tests'))\"" ci/mesh-test-reporting.targets

assert "the solution has MSTest projects for the targets file to reach (the check above is not vacuous)" \
  bash -c "grep -o 'Path=\"[^\"]*Tests\.csproj\"' '$SOLUTION' | grep -q ."

# --- Jenkinsfile.ag -----------------------------------------------------------------------------
SPECS="$(text_default Jenkinsfile.ag IMAGE_SPECS)"
NAMES="$(printf '%s\n' "$SPECS" | sed 's/=.*//' | sort | tr '\n' ' ')"
assert "AG builds exactly the four images (got: $NAMES)" \
  test "$NAMES" = "mm-bot-bridge mm-bot-host mm-bot-sandbox mm-bot-web "

missing_dockerfiles() {
  printf '%s\n' "$SPECS" | while IFS= read -r spec; do
    rest="${spec#*=}"
    dockerfile="${rest%%@*}"
    context="."
    case "$rest" in *@*) context="${rest#*@}" ;; esac
    [ -f "$context/$dockerfile" ] || echo "${spec%%=*}: $context/$dockerfile does not exist"
  done
}
assert "every Dockerfile in IMAGE_SPECS exists in the repository" \
  bash -c "out=\"\$(SPECS='$SPECS'; $(declare -f missing_dockerfiles); missing_dockerfiles)\"; [ -z \"\$out\" ] || { echo \"\$out\"; exit 1; }"

assert "the Dockerfiles named are the ones #3 lists" \
  test "$(printf '%s\n' "$SPECS" | sort | tr '\n' ' ')" = "mm-bot-bridge=src/RockBot.Bridge/Dockerfile mm-bot-host=src/RockBot.Host/Dockerfile mm-bot-sandbox=src/RockBot.Sandbox/Dockerfile mm-bot-web=servers/RockBot.Web/Dockerfile "

# Upstream adds containers (MarimerLLC/rockbot#967 added ui/RockBot.Ui after #3 was written). A
# Dockerfile AG neither builds nor lists here fails the sync PR that brings it, so whether the mesh
# builds and deploys it is decided then, not found missing after a deploy.
NOT_BUILT="tools/RockBot.TestA2A/Dockerfile tools/RockBot.TestMcp/Dockerfile" # upstream's scenario fixtures (#3)
unaccounted_dockerfiles() {
  git ls-files '*Dockerfile' | while IFS= read -r f; do
    case " $NOT_BUILT " in *" $f "*) continue ;; esac
    printf '%s\n' "$SPECS" | grep -q "=$f\(@\|$\)" || echo "$f is neither in IMAGE_SPECS nor in NOT_BUILT"
  done
}
assert "every Dockerfile in the repository is built by AG or listed as not built" \
  bash -c "out=\"\$(SPECS='$SPECS'; NOT_BUILT='$NOT_BUILT'; $(declare -f unaccounted_dockerfiles); unaccounted_dockerfiles)\"; [ -z \"\$out\" ] || { echo \"\$out\"; exit 1; }"

assert "AG passes the mesh mirror as DOTNET_REGISTRY (#1)" \
  test "$(text_default Jenkinsfile.ag BUILD_ARGS)" = "" -a "$(param_default Jenkinsfile.ag BUILD_ARGS)" = "DOTNET_REGISTRY=registry.k8s.mikesoft.io/mirror/mcr.microsoft.com"

assert "DEPLOY_ENABLED defaults to false until mikesoft-k8s/mm-bot/apply.sh exists" \
  test "$(param_default Jenkinsfile.ag DEPLOY_ENABLED)" = "false"

assert "the handoff and the release tag are both behind DEPLOY_ENABLED" \
  bash -c "awk '/^def handOff/,0' Jenkinsfile.ag | awk '/DEPLOY_ENABLED/{g=NR} /build job:/{b=NR} /tagReleasedCommit/{t=NR} END{exit !(g && b > g && t > g)}' && test \$(grep -c 'build job: \"cd-pipelines' Jenkinsfile.ag) -eq 1 && test \$(grep -c 'tagReleasedCommit(' Jenkinsfile.ag) -eq 1"

assert "AG is triggered by mm-bot's CI main build" \
  grep -q "upstream(upstreamProjects: 'ci-pipelines/mm-bot/main'" Jenkinsfile.ag

# --- all three ----------------------------------------------------------------------------------
assert "AG and CD name the same service, mm-bot" \
  test "$(param_default Jenkinsfile.ag SERVICE_NAME)" = "mm-bot" -a "$(param_default Jenkinsfile.cd SERVICE_NAME)" = "mm-bot"

assert "the three Jenkinsfiles pin one library tag" \
  test "$(grep -ho "@Library('mikesoft-pipeline@[^']*')" Jenkinsfile Jenkinsfile.ag Jenkinsfile.cd | sort -u | wc -l)" -eq 1

# This repository is public: no IP addresses in the fork's own files (#5, "Mesh names").
assert "no IPv4 address in the fork's pipeline files" \
  bash -c "! grep -nE '(^|[^0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}([^0-9.]|$)' Jenkinsfile Jenkinsfile.ag Jenkinsfile.cd ci/mesh-test-reporting.targets ci/tests/*.sh"

echo
echo "pipelines.tests.sh: $PASS passed, $FAIL failed"
[ "$FAIL" -eq 0 ]
