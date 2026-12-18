#!/usr/bin/env bash
# Checks the fork's own pipeline files against the repository they build (aliasmikesoft/mm-bot#3).
#
# The fork follows an active upstream that renames things (MiniRockBot -> RockBot,
# MarimerLLC/rockbot#962). Jenkinsfile and Jenkinsfile.ag name upstream paths: the solution and
# four Dockerfiles. If an upstream sync moves one, this suite fails the sync PR's CI, instead of
# the AG build after it merges. It also pins the defaults #3 decided (DEPLOY_ENABLED off, the
# mirror build argument), checks that both pipelines still run on mikesoft-jenkins' isolated
# templates for untrusted code (#800) and differ from them only where they must, and keeps
# addresses out of this public repository.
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
# upstream's scenario fixtures (#3), and the Blazor UI (owner decision, #5)
NOT_BUILT="tools/RockBot.TestA2A/Dockerfile tools/RockBot.TestMcp/Dockerfile ui/RockBot.Ui/Dockerfile"
unaccounted_dockerfiles() {
  git ls-files '*Dockerfile' | while IFS= read -r f; do
    case " $NOT_BUILT " in *" $f "*) continue ;; esac
    printf '%s\n' "$SPECS" | grep -q "=$f\(@\|$\)" || echo "$f is neither in IMAGE_SPECS nor in NOT_BUILT"
  done
}
assert "every Dockerfile in the repository is built by AG or listed as not built" \
  bash -c "out=\"\$(SPECS='$SPECS'; NOT_BUILT='$NOT_BUILT'; $(declare -f unaccounted_dockerfiles); unaccounted_dockerfiles)\"; [ -z \"\$out\" ] || { echo \"\$out\"; exit 1; }"

assert "AG passes the read-only mirror proxy as DOTNET_REGISTRY (#1, mikesoft-jenkins#802)" \
  test "$(text_default Jenkinsfile.ag BUILD_ARGS)" = "" -a "$(param_default Jenkinsfile.ag BUILD_ARGS)" = "DOTNET_REGISTRY=registry-mirror-proxy.registry.svc.cluster.local:5000/mirror/mcr.microsoft.com"

assert "DEPLOY_ENABLED defaults to false until mikesoft-k8s/mm-bot/apply.sh exists" \
  test "$(param_default Jenkinsfile.ag DEPLOY_ENABLED)" = "false"

# Each CD handoff is the line after an `if (params.DEPLOY_ENABLED) {`, and nothing tags a release.
handoffs_unguarded() {
  awk '/if \(params\.DEPLOY_ENABLED\) \{/{g=NR} /build job: "cd-pipelines/{n++; if (g != NR - 1) bad++} END{exit !(n == 2 && bad == 0)}' Jenkinsfile.ag
}
assert "both CD handoffs (success, unstable) are directly behind DEPLOY_ENABLED" handoffs_unguarded

assert "no release tagging: the untrusted template has none (it would need a GitHub token after the build)" \
  bash -c "! grep -v '^[[:space:]]*//' Jenkinsfile.ag | grep -n 'tagReleasedCommit'"

assert "AG is triggered by mm-bot's CI main build" \
  grep -q "upstream(upstreamProjects: 'ci-pipelines/mm-bot/main'" Jenkinsfile.ag

# --- the isolated templates (mikesoft-jenkins#800, 2b35ef4) -------------------------------------
# Upstream's code is not trusted (#5): both pipelines run on mikesoft-jenkins' untrusted
# templates. The hashes are of each template from its @Library line to the end, at 2b35ef4:
#   git -C mikesoft-jenkins show 2b35ef4:ci-pipelines/templates/dotnet-ci-untrusted.Jenkinsfile \
#     | awk '/^@Library/{f=1} f' | sha256sum
# and the same for ag-pipelines/templates/untrusted-multi-image-ag.Jenkinsfile. To adopt a newer
# template, copy its code again and update the hash in the same PR.
TEMPLATE_CI_SHA=c3a102e7c07b63a96acd1019f7de52cae3a990e6737009ef0a28a0ca8c943d81
TEMPLATE_AG_SHA=92b5b08696a54edf3d2079c46d750a6213ddb73d2eae0ae000305e8142cfd024

# The fork's CI with its three changes (Jenkinsfile header) taken back out.
ci_as_template() {
  awk '/^@Library/{f=1} f' Jenkinsfile | awk '
    $0 == "              // mm-bot: read by MSBuild as a property in Restore, Build and Unit Tests (header, 2)." {next}
    $0 == "              env.CustomAfterMicrosoftCommonTargets = \"${env.WORKSPACE}/ci/mesh-test-reporting.targets\"" {next}
    /^        \/\/ mm-bot \(header, 3\)/ {skip=7}
    skip > 0 {skip--; next}
    {print}' | sed "s/defaultValue: 'RockBot.slnx',/defaultValue: 'MyService.sln',/"
}
# The fork's AG with its CUSTOMISE values put back to the template's.
ag_as_template() {
  awk '/^@Library/{f=1} f' Jenkinsfile.ag | awk -v q="'" '
    index($0, "    text(name: " q "IMAGE_SPECS" q ", defaultValue: " q q q) == 1 {
      inside = 1; print "    text(name: " q "IMAGE_SPECS" q ", defaultValue: " q "my-service=Dockerfile" q ","; next
    }
    inside { if (substr($0, length($0) - 3) == q q q ",") inside = 0; next }
    {print}' | sed -e "s#'ci-pipelines/mm-bot/main'#'ci-pipelines/my-service/main'#" \
      -e "s#name: 'SERVICE_NAME', defaultValue: 'mm-bot',#name: 'SERVICE_NAME', defaultValue: 'my-service',#" \
      -e "s#name: 'BUILD_ARGS', defaultValue: '[^']*',#name: 'BUILD_ARGS', defaultValue: '',#" \
      -e "s#^    IMAGE_ALLOWLIST = '[^']*'#    IMAGE_ALLOWLIST = 'my-service'#"
}
assert "CI is dotnet-ci-untrusted.Jenkinsfile plus exactly the three changes its header lists" \
  test "$(ci_as_template | sha256sum | cut -d' ' -f1)" = "$TEMPLATE_CI_SHA"

assert "AG is untrusted-multi-image-ag.Jenkinsfile with only its CUSTOMISE values changed" \
  test "$(ag_as_template | sha256sum | cut -d' ' -f1)" = "$TEMPLATE_AG_SHA"

# The lines that carry the isolation, checked by name too, so a failure says what moved. Code
# lines only: the templates' comments name what they avoid.
code_of() { grep -v '^[[:space:]]*//' "$1"; }
labels_of() { code_of "$1" | grep -o "label '[^']*'" | sort | tr '\n' ' '; }
assert "CI allocates only the ci-dotnet-untrusted pod" \
  test "$(labels_of Jenkinsfile)" = "label 'ci-dotnet-untrusted' "

assert "AG allocates only the credential-free build pod and the separate publish pod" \
  test "$(labels_of Jenkinsfile.ag)" = "label 'ag-untrusted-build' label 'ag-untrusted-publish' "

postpr_in_ci_shell() {
  [ "$(code_of Jenkinsfile | grep -c 'postPrSummary()')" -eq 1 ] && code_of Jenkinsfile | grep -B1 'postPrSummary()' | grep -q "node('ci-shell')"
}
assert "postPrSummary runs only in a fresh ci-shell pod, never in the CI pod" postpr_in_ci_shell

no_credential_checkout() {
  for f in Jenkinsfile Jenkinsfile.ag; do
    code_of "$f" | grep -q '^    skipDefaultCheckout()' || { echo "$f: no skipDefaultCheckout()"; return 1; }
    if code_of "$f" | grep -nE 'checkout[ (]+scm|credentialsId|withCredentials'; then echo "in $f"; return 1; fi
  done
}
assert "CI and AG: no implicit checkout, no checkout scm, no credential named" no_credential_checkout

assert "IMAGE_ALLOWLIST is exactly the four images AG builds" \
  test "$(grep -o "^    IMAGE_ALLOWLIST = '[^']*'" Jenkinsfile.ag | sed "s/.*= '//; s/'$//" | tr ' ' '\n' | sort | tr '\n' ' ')" = "$NAMES"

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
