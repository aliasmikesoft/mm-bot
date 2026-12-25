// CI for mm-bot, the mesh's fork of MarimerLLC/rockbot (aliasmikesoft/mm-bot#3).
//
// From mikesoft-jenkins ci-pipelines/templates/dotnet-ci-untrusted.Jenkinsfile at 574576a (#795,
// #800): upstream's code is not trusted (owner decision 2026-12-18, #5), so CI runs on the
// isolated ci-dotnet-untrusted pod, checks the repo out without the job's credential, and posts
// the PR summary from a separate ci-shell pod. The template's header (kept below) has the detail.
//
// What differs from the template, and why (ci/tests/pipelines.tests.sh checks the rest):
//
//   1. SOLUTION_PATH is RockBot.slnx (upstream renamed MiniRockBot to RockBot, rockbot#962).
//   2. The Checkout stage sets CustomAfterMicrosoftCommonTargets, which MSBuild reads from the
//      environment, to ci/mesh-test-reporting.targets. Upstream's tests are MSTest and reference
//      neither coverlet.collector nor XunitXml.TestLogger, which dotnetTest and
//      publishTestResults need; that file adds both to the test projects. No upstream file is
//      edited, and builds without the variable are unchanged.
//   3. 'Pipeline Self-Tests' runs ci/tests/*.tests.sh (in jnlp, which the template's threat model
//      covers: mikesoft-jenkins dev-docs/security/untrusted-ci.md, item 8). It checks that the
//      paths these Jenkinsfiles name still exist and that they still match the templates.
//
// Coverage: COVERAGE_THRESHOLD stays at 80. Upstream at 834badc measured 84.0% (6815/8115 lines,
// the library's merged union) in mcr.microsoft.com/dotnet/sdk:10.0 as uid 1000 without Docker,
// python3 or Chromium; the tests that need those go Inconclusive (reported as skipped).
//
// The library's new-unit-test gate counts xUnit [Fact]/[Theory]; MSTest [TestMethod] is
// invisible to it until aliasmikesoft/mikesoft-jenkins#792 lands. A fork PR whose only new tests
// are MSTest uses [no-test-required] in a commit message and says so in the PR. A sync PR carries
// it in the fork's merge commit and lists upstream's added [TestMethod]/[DataRow] cases with a
// git-diff count. A sync that drops coverage below 80% gets Fozzie-signed scoping under #148, not
// a lower threshold. Sync reviewers also look for new [ExcludeFromCodeCoverage] attributes, which
// shrink what the gate measures without any file the suite can see.
//
// Upstream syncs (until mikesoft-jenkins#799): before pushing a sync branch, check upstream's diff
// for Jenkinsfile* and ci/ changes, and push it as a merge onto the fork's main, never as
// upstream/main itself. ci/tests/pipelines.tests.sh catches drift, not attack: a branch that
// rewrites a Jenkinsfile can rewrite the template hashes in the same push, and the branch's
// Jenkinsfile decides whether the suite runs. Reviewers recompute the hashes from mikesoft-jenkins
// themselves rather than trust the values in the suite.
//
// Not run: upstream's scripts/loc.sh (its own size budget) and tools/RockBot.Scenarios (calls
// real models, costs money). No catalog submodule and no .catalog.yaml (#3): catalogCheck skips.
//
// ---------------------------------------------------------------------------------------------
// The template's own header follows.
//
// CI template for a .NET repo whose code is written outside the mesh (#795).
// First consumer: aliasmikesoft/mm-bot, a public fork whose upstream syncs are
// built on push, before anyone in the mesh has reviewed them (owner decision
// 2026-12-18, mm-bot#5).
//
// This is dotnet-ci.Jenkinsfile with exactly three differences, and
// tests/test-untrusted-ci.sh fails if any other line drifts between the two:
//
//   1. The CI stage runs on the `ci-dotnet-untrusted` pod template: no
//      privileged Docker sidecar (Testcontainers tests go Inconclusive), a
//      per-build NuGet folder instead of the shared cache PVC, no node pin and
//      never the registry's node, no ServiceAccount token, the dotnet container non-root
//      with no capabilities, and network egress to the controller and public
//      443 only (deploy/network-policy/07-untrusted-agents.yaml).
//   2. postPrSummary() does not run in that pod. It binds the `github-pat`
//      token, and in the CI pod it would run after the repo's tests have had
//      the chance to leave a process behind in a workspace it shares. It runs
//      afterwards in a fresh `ci-shell` pod that has never seen the repo's
//      code, and only on PR builds.
//   3. The repo is checked out WITHOUT the job's credential (no implicit
//      checkout, and an explicit GitSCM checkout of `scm`'s remotes minus
//      credentialsId). `checkout scm` would hand that token, which reads every
//      onboarded repo and writes commit statuses mesh-wide, to the pod's agent
//      JVM, where the repo's code can reach it. Works for public repos only.
//      (So the copied "Service Catalog Is Current" comment below, which says
//      this job authenticates with github-pat-userpass, is false here: the
//      drift test keeps that line identical to the standard template's.)
//
// Everything else (the gates, the coverage bar, the unit-test rule) is the
// standard template's, so a fix there must be copied here; the drift test
// makes that visible. Threat model and what remains:
// dev-docs/security/untrusted-ci.md.
//
// Standard CI Jenkinsfile template for mikesoft .NET microservices
// (issue #2, refactored in issue #6 to consume the shared pipeline library).
//
// HOW TO USE (service teams):
//   1. Copy this file to the root of your service repo as `Jenkinsfile`.
//   2. Adjust the parameter defaults below (marked CUSTOMISE).
//   3. Keep the @Library tag pinned — bump it via PR when a new library
//      release ships (see pipeline-library/README.md).
//
// All stage logic lives in the shared library (pipeline-library/), so this
// file stays thin and standards changes propagate by bumping one version.
//
// Prerequisites:
//   - Test projects must reference the NuGet packages `XunitXml.TestLogger`
//     (for --logger xunit) and `coverlet.collector` (default in the xunit
//     project template) — verified in the issue #2 dry run.
//   - Controller plugin: xunit (in the CI variant image, issue #3) and the
//     `mikesoft-pipeline` global library registered via JCasC (issue #8).

// Pin a released library tag — never @main (reproducible builds).
@Library('mikesoft-pipeline@lib-v1.25.0') _

pipeline {
  // CI runs on an ephemeral kubernetes-plugin pod (issue #96/#101). The
  // ci-dotnet-untrusted pod template (docker/jcasc/jenkins.yaml) provides two
  // containers: `jnlp` (the jenkins-agent image — git + sh, runs checkout
  // and the new-unit-test gate) and `dotnet` (mcr .NET SDK, runs the
  // restore/build/test steps). NUGET_PACKAGES points at a per-build emptyDir,
  // NOT the shared cache PVC (#795), so every restore is cold.
  // No pipeline-level agent (#651): the 'CI' stage below allocates the pod,
  // because a stage-level timeout wraps the wait for its agent while a
  // pipeline-level one only starts once the agent is up. Without this a
  // build whose pod never comes waits in the queue forever. See
  // dev-docs/service-onboarding.md, "Agent-start timeout".
  agent none

  parameters {
    // CUSTOMISE: path to your solution file, relative to the repo root
    // (newer SDKs scaffold .slnx — pass that filename here).
    string(name: 'SOLUTION_PATH', defaultValue: 'RockBot.slnx',
           description: 'Solution file passed to dotnet restore/build/test')
    // CUSTOMISE only per the #148 ladder (dev-docs/quality-gate-policy.md,
    // "Gate 2 for integration-heavy services"): prefer a repo-root
    // coverlet.runsettings (dotnetTest auto-applies it; the 80 bar stays);
    // a lower/zero threshold is the last resort and needs Fozzie's sign-off.
    string(name: 'COVERAGE_THRESHOLD', defaultValue: '80',
           description: 'Minimum line coverage (%); below this the build FAILS (policy #38). Non-default requires Fozzie sign-off (#148); 0 = measure+publish only.')
  }

  triggers {
    githubPush()        // build on every push (githubPullRequest is not a
                        // valid declarative trigger here — PR-triggered builds
                        // need a multibranch pipeline / org folder, #143)
    // Inbound webhooks now route via the YARP reverse-proxy front door
    // (loki.mikesoft.io) which path-scopes /github-webhook/ to the internal
    // nginx ingress — see dev-docs/webhook-registration.md (#25). If the
    // proxy route isn't wired for your repo yet, uncomment the poll fallback:
    // pollSCM('H/2 * * * *')
  }

  options {
    timestamps()
    disableConcurrentBuilds()
    buildDiscarder(logRotator(numToKeepStr: '25'))
    // #795: no implicit `checkout scm`. It would hand the job's GitHub
    // credential to the untrusted pod; the Checkout stage below does without.
    skipDefaultCheckout()
  }

  environment {
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
  }

  stages {
    // The one stage that holds the pod (#651). Its timeout is activity-based:
    // the build is aborted once the log has been silent for 20 minutes, which
    // is what waiting for an agent that never comes looks like ("Still waiting
    // to schedule task" prints once, then nothing). A running build keeps
    // resetting that clock. This file has no hard pipeline-level timeout, so
    // a build that keeps logging is unbounded, as before #651 - a plain stage timeout would
    // cap the whole build at 20 minutes, since declarative cannot scope one
    // to the allocation alone. post {} lives in here with the agent: under
    // `agent none` a top-level post has no workspace to run in.
    stage('CI') {
      agent { label 'ci-dotnet-untrusted' }
      options {
        timeout(time: 20, unit: 'MINUTES', activity: true)
      }
      stages {

        stage('Checkout') {
          steps {
            script {
              // The public repo, WITHOUT the job's credential (#795, Pepe B1):
              // `checkout scm` would send the job's GitHub token (mesh-wide) to
              // this pod's agent. Same remotes, refspecs, branches and
              // extensions as `scm`, minus credentialsId.
              def remotes = []
              for (def c in scm.userRemoteConfigs) {
                remotes << [url: c.url, name: c.name, refspec: c.refspec]
              }
              def vars = checkout([$class: 'GitSCM', branches: scm.branches,
                                   extensions: scm.extensions, userRemoteConfigs: remotes])
              // Declarative exports the SCM variables only around its own
              // default checkout, so set the one the library reads
              // (postPrSummary, in the pipeline-level post) by hand.
              env.GIT_URL = vars.GIT_URL
              // mm-bot: read by MSBuild as a property in Restore, Build and Unit Tests (header, 2).
              env.CustomAfterMicrosoftCommonTargets = "${env.WORKSPACE}/ci/mesh-test-reporting.targets"
            }
            // The commit this build tests. AG builds exactly this one (#558). Read
            // before any of the repo's own code runs.
            script { env.CI_COMMIT = sh(returnStdout: true, script: 'git rev-parse HEAD').trim() }
          }
        }

        // Team requirement (team-skills/github-workflow.md): every PR must add
        // at least one new unit test. Runs immediately after checkout so PRs
        // without a test fail fast, before any restore/build time is spent.
        // (The step itself no-ops on non-PR builds.)
        stage('Verify New Unit Test (PR only)') {
          steps {
            enforceNewUnitTest()
          }
        }

        // mm-bot (header, 3): the fork's own pipeline checks. In jnlp: bash, git, coreutils.
        stage('Pipeline Self-Tests') {
          steps {
            shellTests('ci/tests')
          }
        }

        // Fails the build when config generated from the service catalog
        // (aliasmikesoft/mikesoft-service-catalog) has drifted from the catalog —
        // either a stale submodule pointer or an un-regenerated change (#417).
        //
        // Safe here for every consumer, migrated or not: a repo with no
        // .catalog.yaml logs that it skipped and passes. Placed before the restore
        // so a drifted repo fails in seconds rather than after a full build, on the
        // same reasoning as the unit-test gate above.
        //
        // Requires the `catalog` submodule to be initialised in the Checkout stage,
        // which in turn requires it to be declared over an HTTPS URL — this job
        // authenticates with github-pat-userpass and cannot clone git@github.com:.
        // The step says so by name when the catalog is missing.
        stage('Service Catalog Is Current') {
          steps {
            container('dotnet') {
              catalogCheck()
            }
          }
        }

        // Resolve the solution path against what is actually in the workspace.
        //
        // #181's bug class, CI edition. A declarative parameters{} default does NOT
        // apply to the build that introduces it: Jenkins resolves parameters from
        // the definitions stored on the job, and only updates those definitions as
        // the build runs. So a commit that renames the solution AND updates
        // SOLUTION_PATH's default still restores the old name:
        //
        //   + dotnet restore MikesoftStatus.slnx
        //   MSBUILD : error MSB1009: Project file does not exist.
        //
        // (mikesoft-status, 2026-09-11 — main red from the commit that renamed it.)
        // The next build picks up the new default, so it "fixes itself" and looks
        // like a flake, which is the worst version of this: the repo and the job
        // disagree for exactly one build and nobody learns why.
        //
        // Fall back to the single .slnx/.sln at the repo root when the parameter
        // names a file that is not there. Ambiguity is an error, not a guess — a
        // repo with two solutions must say which, and that is what the parameter
        // is for.
        stage('Resolve solution') {
          steps {
            script {
              if (fileExists(params.SOLUTION_PATH)) {
                env.SOLUTION = params.SOLUTION_PATH
              } else {
                def found = sh(script: "ls -1 *.slnx *.sln 2>/dev/null || true",
                               returnStdout: true).trim().split('\n').findAll { it }
                if (found.size() == 1) {
                  env.SOLUTION = found[0]
                  echo "SOLUTION_PATH='${params.SOLUTION_PATH}' is not in the workspace; using the only solution present: ${env.SOLUTION}. Update the parameter default — this build is using a fallback."
                } else if (found.isEmpty()) {
                  error "SOLUTION_PATH='${params.SOLUTION_PATH}' does not exist and no .slnx/.sln was found at the repo root."
                } else {
                  error "SOLUTION_PATH='${params.SOLUTION_PATH}' does not exist and the root is ambiguous: ${found.join(', ')}. Set SOLUTION_PATH to the one to build."
                }
              }
            }
          }
        }

        // The dotnet SDK lives in the `dotnet` container, so the restore/build/
        // test steps are wrapped in container('dotnet'). The library steps stay
        // container-agnostic (pure `sh`) — the TEMPLATE decides placement (#101).
        // container() only redirects shell execution, so the controller-side
        // steps inside dotnetTest (archiveArtifacts, recordCoverage) are unaffected.
        stage('Restore') {
          steps {
            container('dotnet') {
              dotnetRestore(env.SOLUTION)
            }
          }
        }

        stage('Build') {
          steps {
            container('dotnet') {
              dotnetBuild(env.SOLUTION)
            }
          }
        }

        stage('Unit Tests') {
          steps {
            // Runs xUnit with coverage; coverage below the gate FAILS the
            // build (dev-docs/quality-gate-policy.md #38).
            container('dotnet') {
              dotnetTest(env.SOLUTION, params.COVERAGE_THRESHOLD as int)
            }
          }
        }

        // Publishing xUnit results is a controller-side step (needs no SDK), so
        // it runs in the default jnlp container.
        stage('Publish Results') {
          steps {
            publishTestResults()
          }
        }
      }

      post {
        always {
          // End-of-run quality gate ledger (dev-docs/quality-gate-policy.md, #38).
          qualityGate()
        }
        failure {
          echo "CI failed — fix before requesting review (team-skills/github-workflow.md: no failures allowed before merge)."
        }
      }
    }
  }

  post {
    always {
      // PR-comment summary (#198), in a pod the repo's code never ran in (#795).
      // After the CI stage, so every GATE_* verdict is already set.
      script {
        if (env.CHANGE_ID?.trim()) {
          node('ci-shell') {
            postPrSummary()
          }
        }
      }
    }
  }
}
