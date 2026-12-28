#!/usr/bin/env bash
# Checks the fork's own pipeline files against the repository they build (aliasmikesoft/mm-bot#3).
#
# The fork follows an active upstream that renames things (MiniRockBot -> RockBot,
# MarimerLLC/rockbot#962). Jenkinsfile and Jenkinsfile.ag name upstream paths: the solution and
# five Dockerfiles. If an upstream sync moves one, this suite fails the sync PR's CI, instead of
# the AG build after it merges. It also pins the defaults decided in #3 and later (deploys on, the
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
constant() { # constant <file> <name>: a '...' or '''...''' value in the environment block
  awk -v name="$2" -v q="'" '
    index($0, "    " name " = " q) == 1 {
      sub(/^[^=]*= /, ""); three = index($0, q q q) == 1
      if (!three) { gsub(q, ""); print; exit }
      $0 = substr($0, 4); inside = 1
    }
    inside { n = index($0, q q q); if (n) $0 = substr($0, 1, n - 1); print; if (n) exit }
  ' "$1"
}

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

# Code lines only: the templates' comments name what they avoid, and a commented-out step is no step.
code_of() { grep -v '^[[:space:]]*//' "$1"; }

assert "CI runs this suite (a code line, exactly the Self-Tests stage's step)" \
  bash -c "test \"\$(grep -v '^[[:space:]]*//' Jenkinsfile | grep -c 'shellTests(')\" -eq 1 && grep -v '^[[:space:]]*//' Jenkinsfile | grep -qx \"            shellTests('ci/tests')\""

# Every MSTest project in the solution must get the coverage collector and logger, which the
# targets file adds by project name.
untargeted() {
  grep -o 'Path="[^"]*\.csproj"' "$SOLUTION" | sed -e 's/^Path="//' -e 's/"$//' | while IFS= read -r proj; do
    if grep -qE 'Include="MSTest|Sdk="MSTest\.Sdk|Include="Microsoft\.NET\.Test\.Sdk' "$proj"; then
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

assert "the targets file has one ItemGroup, the conditioned one (nothing reaches non-test projects)" \
  bash -c "test \"\$(grep -c '<ItemGroup' ci/mesh-test-reporting.targets)\" -eq 1 && test \"\$(grep -c '<PackageReference' ci/mesh-test-reporting.targets)\" -eq 2 && ! grep -qE '<(Import|PropertyGroup|Target)[ >]' ci/mesh-test-reporting.targets"

# dotnetTest applies a repo-root coverlet.runsettings automatically, and `dotnet test` honours an
# MSBuild RunSettingsFilePath (or VSTestSetting) pointing anywhere. Either one's filters change what
# the 80% gate measures (#148: Fozzie-signed). Upstream is untrusted, so a sync that brings one
# fails here and comes to QA instead of scoping the gate silently.
assert "no .runsettings file at the repository root (coverage scoping needs Fozzie's sign-off, #148)" \
  bash -c "test -z \"\$(find . -maxdepth 1 -iname '*.runsettings' -print)\""

assert "no tracked .runsettings file anywhere in the repository" \
  bash -c "! git ls-files | grep -i '\.runsettings\$'"

# Case-insensitive (MSBuild property names are), and .rsp too: Directory.Build.rsp passes
# switches such as -p:VSTestSetting=... to every build, and VSTestCLIRunSettings carries run
# settings inline.
assert "no runsettings or VSTestSetting reference (any case) in any tracked .props, .targets, .csproj or .rsp" \
  bash -c "! git ls-files -z '*.props' '*.targets' '*.csproj' '*.rsp' | xargs -0 -r grep -niE 'runsettings|VSTestSetting'"

assert "the solution has MSTest projects for the targets file to reach (the check above is not vacuous)" \
  bash -c "grep -o 'Path=\"[^\"]*Tests\.csproj\"' '$SOLUTION' | grep -q ."

# --- Jenkinsfile.ag -----------------------------------------------------------------------------
SPECS="$(constant Jenkinsfile.ag IMAGE_SPECS_RAW)"
NAMES="$(printf '%s\n' "$SPECS" | sed 's/=.*//' | sort | tr '\n' ' ')"
assert "AG builds exactly the five images (got: $NAMES)" \
  test "$NAMES" = "mm-bot-bridge mm-bot-host mm-bot-sandbox mm-bot-ui mm-bot-web "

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

assert "the Dockerfiles named are the ones #3 lists, and the web UI (#5)" \
  test "$(printf '%s\n' "$SPECS" | sort | tr '\n' ' ')" = "mm-bot-bridge=src/RockBot.Bridge/Dockerfile mm-bot-host=src/RockBot.Host/Dockerfile mm-bot-sandbox=src/RockBot.Sandbox/Dockerfile mm-bot-ui=ui/RockBot.Ui/Dockerfile mm-bot-web=servers/RockBot.Web/Dockerfile "

# Upstream adds containers (MarimerLLC/rockbot#967 added ui/RockBot.Ui after #3 was written). A
# Dockerfile AG neither builds nor lists here fails the sync PR that brings it, so whether the mesh
# builds and deploys it is decided then, not found missing after a deploy.
# upstream's scenario fixtures (#3)
NOT_BUILT="tools/RockBot.TestA2A/Dockerfile tools/RockBot.TestMcp/Dockerfile"
unaccounted_dockerfiles() {
  git ls-files '*Dockerfile*' '*Containerfile*' | while IFS= read -r f; do
    case " $NOT_BUILT " in *" $f "*) continue ;; esac
    printf '%s\n' "$SPECS" | grep -q "=$f\(@\|$\)" || echo "$f is neither in IMAGE_SPECS nor in NOT_BUILT"
  done
}
assert "every Dockerfile in the repository is built by AG or listed as not built" \
  bash -c "out=\"\$(SPECS='$SPECS'; NOT_BUILT='$NOT_BUILT'; $(declare -f unaccounted_dockerfiles); unaccounted_dockerfiles)\"; [ -z \"\$out\" ] || { echo \"\$out\"; exit 1; }"

# An upstream sync that drops the argument from a Dockerfile would first fail in AG, after the merge
# (#11): the untrusted build pod reaches the mirror proxy and not mcr.microsoft.com.
unmirrored_dockerfiles() {
  printf '%s\n' "$SPECS" | sed 's/^[^=]*=//; s/@.*//' | while IFS= read -r f; do
    awk -v f="$f" '
      toupper($1) == "ARG" && $2 == "DOTNET_REGISTRY=mcr.microsoft.com" && !froms { arg = 1 }
      toupper($1) == "FROM" {
        froms++; image = $2; for (i = 2; image ~ /^--/; ) image = $(++i)
        if (index(image, "${DOTNET_REGISTRY}/") != 1 && !(tolower(image) in stages)) print f ": FROM " image " does not use DOTNET_REGISTRY"
        if (tolower($(NF - 1)) == "as") stages[tolower($NF)] = 1
      }
      END { if (!arg) print f ": no ARG DOTNET_REGISTRY=mcr.microsoft.com before the first FROM"
            if (!froms) print f ": no FROM line" }' "$f"
  done
}
UNMIRRORED="$(unmirrored_dockerfiles)"
assert "every image AG builds takes its base images through DOTNET_REGISTRY (#11)${UNMIRRORED:+: $UNMIRRORED}" \
  test -z "$UNMIRRORED"

assert "AG passes the read-only mirror proxy as DOTNET_REGISTRY (#1, mikesoft-jenkins#802)" \
  test "$(constant Jenkinsfile.ag BUILD_ARGS_RAW)" = "DOTNET_REGISTRY=registry-mirror-proxy.registry.svc.cluster.local:5000/mirror/mcr.microsoft.com"

assert "DEPLOY_ENABLED is true: a clean build of main deploys (mikesoft-k8s#824)" \
  test "$(constant Jenkinsfile.ag DEPLOY_ENABLED)" = "true"

# Whoever may start a build does not choose what it builds, from where, or whether it deploys
# (mikesoft-jenkins#896). BRANCH_NAME only names the tag, and GIT_SHA only a commit.
assert "AG's only parameters are SERVICE_NAME, GIT_SHA and BRANCH_NAME" \
  test "$(grep -oE "^    [a-zA-Z]+\(name: '[A-Z_]+'" Jenkinsfile.ag | sed "s/.*'\(.*\)'/\1/" | sort | tr '\n' ' ')" = "BRANCH_NAME GIT_SHA SERVICE_NAME "

# Each CD handoff is the line after an `if (env.DEPLOY_ENABLED == 'true') {`, and nothing tags a release.
handoffs_unguarded() {
  awk -v q="'" 'index($0, "if (env.DEPLOY_ENABLED == " q "true" q ") {"){g=NR} /build job: "cd-pipelines/{n++; if (g != NR - 1) bad++} END{exit !(n == 2 && bad == 0)}' Jenkinsfile.ag
}
assert "both CD handoffs (success, unstable) are directly behind DEPLOY_ENABLED" handoffs_unguarded

assert "no release tagging: the untrusted template has none (it would need a GitHub token after the build)" \
  bash -c "! grep -v '^[[:space:]]*//' Jenkinsfile.ag | grep -n 'tagReleasedCommit'"

assert "AG is triggered by mm-bot's CI main build" \
  grep -q "upstream(upstreamProjects: 'ci-pipelines/mm-bot/main'" Jenkinsfile.ag

# --- the isolated templates (mikesoft-jenkins#800) -------------------------------------
# Upstream's code is not trusted (#5): both pipelines run on mikesoft-jenkins' untrusted
# templates. The hashes are of each template from its @Library line to the end, at 574576a (AG's at
# c3ee150):
#   git -C mikesoft-jenkins show 574576a:ci-pipelines/templates/dotnet-ci-untrusted.Jenkinsfile \
#     | awk '/^@Library/{f=1} f' | sha256sum
# and the same for ag-pipelines/templates/untrusted-multi-image-ag.Jenkinsfile and
# cd-pipelines/templates/dotnet-cd.Jenkinsfile. To adopt a newer template, copy its code again and
# update the hash in the same PR.
#
# These checks catch drift, not attack: a branch that rewrites a Jenkinsfile can rewrite these
# hashes in the same push. Reviewers of any PR touching a Jenkinsfile or ci/ recompute the hashes
# from mikesoft-jenkins themselves rather than trust the values here.
TEMPLATE_CI_SHA=75f38a90ecb1259e6a61016dbca6179a1b55ea27abbaea9d5f2eefb555ababc6
TEMPLATE_AG_SHA=d64470178d24a38ce563f835f4500513a397c760543751e92dc5643b4dc02e2f
TEMPLATE_CD_SHA=49c26f8c6affa4c50f8256ae3f468c368cc8d0c575b0ba47a5f37daa1db5ae65

# Removes the literal block $3 from the text $1 at its declared position, right after the literal
# anchor $2: "$anchor$block" must occur exactly once, and the block nowhere else. Prints the result
# with the anchor kept, or fails. The anchor pins WHERE a change sits, not only what it says: the
# Self-Tests stage moved before Checkout would run in an empty workspace, find no suites and pass.
drop_block() { # drop_block <text> <anchor> <block>
  local text="$1" anchor="$2" block="$3" rest
  rest="${text/"$anchor$block"/$anchor}"
  [ "$rest" != "$text" ] || return 1
  case "$rest" in *"$block"*) return 1 ;; esac
  printf '%s\n' "$rest"
}

# The fork's CI with its three changes (Jenkinsfile header) taken back out, each matched literally
# at its declared place.
CI_ANCHOR_2="              env.GIT_URL = vars.GIT_URL
"
CI_CHANGE_2="              // mm-bot: read by MSBuild as a property in Restore, Build and Unit Tests (header, 2).
              env.CustomAfterMicrosoftCommonTargets = \"\${env.WORKSPACE}/ci/mesh-test-reporting.targets\"
"
# Change 3 sits right after the new-unit-test stage, so after Checkout.
CI_ANCHOR_3="            enforceNewUnitTest()
          }
        }

"
CI_CHANGE_3="        // mm-bot (header, 3): the fork's own pipeline checks. In jnlp: bash, git, coreutils.
        stage('Pipeline Self-Tests') {
          steps {
            shellTests('ci/tests')
          }
        }

"
ci_as_template() {
  local t
  t="$(awk '/^@Library/{f=1} f' Jenkinsfile)" || return 1
  t="$(drop_block "$t" "$CI_ANCHOR_2" "$CI_CHANGE_2")" || { echo "change 2 is not exactly as declared, where declared" >&2; return 1; }
  t="$(drop_block "$t" "$CI_ANCHOR_3" "$CI_CHANGE_3")" || { echo "change 3 is not exactly as declared, where declared" >&2; return 1; }
  printf '%s\n' "$t" | sed "s/defaultValue: 'RockBot.slnx',/defaultValue: 'MyService.sln',/"
}
# The fork's CD with its two changes (Jenkinsfile.cd header) taken back out.
CD_ANCHOR_2="    buildDiscarder(logRotator(numToKeepStr: '25'))
"
CD_CHANGE_2="    // mm-bot (header, 2): nothing from this repository reaches the cd pod.
    skipDefaultCheckout()
"
cd_as_template() {
  local t
  t="$(awk '/^@Library/{f=1} f' Jenkinsfile.cd)" || return 1
  t="$(drop_block "$t" "$CD_ANCHOR_2" "$CD_CHANGE_2")" || { echo "change 2 is not exactly as declared, where declared" >&2; return 1; }
  printf '%s\n' "$t" | sed "s/name: 'SERVICE_NAME', defaultValue: 'mm-bot',/name: 'SERVICE_NAME', defaultValue: 'my-service',/"
}
# The fork's AG with its CUSTOMISE values and the deploy switch put back to the template's.
ag_as_template() {
  awk '/^@Library/{f=1} f' Jenkinsfile.ag | awk -v q="'" '
    index($0, "    IMAGE_SPECS_RAW = " q q q) == 1 { inside = 1; print "    IMAGE_SPECS_RAW = " q "my-service=Dockerfile" q }
    inside { if (substr($0, length($0) - 2) == q q q) inside = 0; next }
    {print}' | sed -e "s#'ci-pipelines/mm-bot/main'#'ci-pipelines/my-service/main'#" \
      -e "s#name: 'SERVICE_NAME', defaultValue: 'mm-bot',#name: 'SERVICE_NAME', defaultValue: 'my-service',#" \
      -e "s#^    BUILD_ARGS_RAW = '[^']*'#    BUILD_ARGS_RAW = ''#" \
      -e "s#^    DEPLOY_ENABLED = 'true'#    DEPLOY_ENABLED = 'false'#" \
      -e "s#^    IMAGE_ALLOWLIST = '[^']*'#    IMAGE_ALLOWLIST = 'my-service'#"
}
assert "CI is dotnet-ci-untrusted.Jenkinsfile plus exactly the three changes its header lists" \
  test "$(ci_as_template | sha256sum | cut -d' ' -f1)" = "$TEMPLATE_CI_SHA"

assert "AG is untrusted-multi-image-ag.Jenkinsfile with only its CUSTOMISE values and the deploy switch changed" \
  test "$(ag_as_template | sha256sum | cut -d' ' -f1)" = "$TEMPLATE_AG_SHA"

assert "CD is dotnet-cd.Jenkinsfile plus exactly the two changes its header lists" \
  test "$(cd_as_template | sha256sum | cut -d' ' -f1)" = "$TEMPLATE_CD_SHA"

# The lines that carry the isolation, checked by name too, so a failure says what moved.
# Every pod a file can allocate: agent labels and scripted node() blocks.
labels_of() { code_of "$1" | grep -oE "label '[^']*'|node\('[^']*'\)" | sort | tr '\n' ' '; }
assert "CI allocates only the ci-dotnet-untrusted pod, and ci-shell once for the PR summary" \
  test "$(labels_of Jenkinsfile)" = "label 'ci-dotnet-untrusted' node('ci-shell') "

assert "AG allocates only the credential-free build pod and the separate publish pod" \
  test "$(labels_of Jenkinsfile.ag)" = "label 'ag-untrusted-build' label 'ag-untrusted-publish' "

assert "CD allocates only the cd pod (and cd again for the failure alert)" \
  test "$(labels_of Jenkinsfile.cd)" = "label 'cd' node('cd') "

no_inline_pods() {
  for f in Jenkinsfile Jenkinsfile.ag Jenkinsfile.cd; do
    if code_of "$f" | grep -nE 'node[[:space:]]*\(|"node"|podTemplate|kubernetes|agent[[:space:]]*\{[[:space:]]*(docker|dockerfile)|^[[:space:]]*(docker|dockerfile)[[:space:]]*(\{|true)|agent[[:space:]]+any' | grep -vE "^[0-9]+:[[:space:]]*node\('(ci-shell|cd)'\) \{$"; then
      echo "in $f"; return 1
    fi
  done
}
assert "no other node(), no podTemplate, no kubernetes, docker or 'any' agent in any pipeline" no_inline_pods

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

# CD runs in the trusted cd pod (deploy ServiceAccount, github-pat-userpass): nothing from this
# repository may reach it (Bunsen, #6).
cd_checkout_only_manifests() {
  code_of Jenkinsfile.cd | grep -q '^    skipDefaultCheckout()' || { echo "no skipDefaultCheckout()"; return 1; }
  if code_of Jenkinsfile.cd | grep -nE 'checkout[ (]+scm|withCredentials|checkout[[:space:]]*\('; then return 1; fi
  [ "$(code_of Jenkinsfile.cd | grep -c 'credentialsId')" -eq 1 ] || { echo "credentialsId is not used exactly once"; return 1; }
  code_of Jenkinsfile.cd | grep -A4 "dir('mikesoft-k8s') {" | grep -q "credentialsId: 'github-pat-userpass'$" \
    || { echo "the one credentialsId is not github-pat-userpass on the mikesoft-k8s clone"; return 1; }
}
assert "CD: no implicit checkout, no checkout scm, and the only credential is github-pat-userpass on the mikesoft-k8s clone" cd_checkout_only_manifests

assert "IMAGE_ALLOWLIST is exactly the five images AG builds" \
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
