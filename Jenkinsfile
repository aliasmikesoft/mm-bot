// CI for mm-bot, the mesh's fork of MarimerLLC/rockbot (aliasmikesoft/mm-bot#3).
//
// From mikesoft-jenkins ci-pipelines/templates/dotnet-ci.Jenkinsfile (lib-v1.24.0). What
// differs from the template, and why:
//
//   - SOLUTION_PATH is RockBot.slnx (upstream renamed MiniRockBot to RockBot, MarimerLLC/rockbot#962).
//   - Upstream's tests are MSTest and reference neither coverlet.collector nor XunitXml.TestLogger,
//     which dotnetTest and publishTestResults need. ci/mesh-test-reporting.targets adds both to the
//     test projects, imported through the CustomAfterMicrosoftCommonTargets property, which MSBuild
//     reads from the environment. No upstream file is edited, so `git merge upstream/main` stays
//     conflict-free; builds without the variable are unchanged.
//   - 'Pipeline Self-Tests' runs ci/tests/*.tests.sh: checks that the paths these Jenkinsfiles name
//     (solution, four Dockerfiles) still exist, so an upstream rename fails the sync PR here instead
//     of the AG build after it merges.
//
// Coverage: COVERAGE_THRESHOLD stays at the template's 80. Upstream at 834badc measured 84.0%
// (6818/8115 lines, the library's merged union) in mcr.microsoft.com/dotnet/sdk:10.0 without
// Docker, python3 or Chromium, as the ci-dotnet pod runs; the tests that need those go
// Inconclusive (reported as skipped).
//
// Not run here: upstream's scripts/loc.sh (its own size budget, not a mesh gate) and the scenario
// runner tools/RockBot.Scenarios (calls real models and costs money).
//
// No catalog submodule and no .catalog.yaml (default, #3): catalogCheck passes, logging that it
// skipped.
@Library('mikesoft-pipeline@lib-v1.24.0') _

pipeline {
  // No pipeline-level agent (#651): the 'CI' stage below allocates the pod, because a
  // stage-level timeout wraps the wait for its agent while a pipeline-level one only starts
  // once the agent is up.
  agent none

  parameters {
    string(name: 'SOLUTION_PATH', defaultValue: 'RockBot.slnx',
           description: 'Solution file passed to dotnet restore/build/test')
    string(name: 'COVERAGE_THRESHOLD', defaultValue: '80',
           description: 'Minimum line coverage (%); below this the build FAILS (policy #38). Non-default requires Fozzie sign-off (#148); 0 = measure+publish only.')
  }

  triggers {
    githubPush()
  }

  options {
    timestamps()
    disableConcurrentBuilds()
    buildDiscarder(logRotator(numToKeepStr: '25'))
  }

  environment {
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
  }

  stages {
    // The one stage that holds the pod (#651). Its timeout is activity-based: the build is
    // aborted once the log has been silent for 20 minutes. post {} lives in here with the
    // agent: under `agent none` a top-level post has no workspace to run in.
    stage('CI') {
      agent { label 'ci-dotnet' }
      options {
        timeout(time: 20, unit: 'MINUTES', activity: true)
      }
      stages {

        stage('Checkout') {
          steps {
            checkout scm
            script {
              // Read by MSBuild as a property in Restore, Build and Unit Tests (see the header).
              env.CustomAfterMicrosoftCommonTargets = "${env.WORKSPACE}/ci/mesh-test-reporting.targets"
            }
          }
        }

        // The library's gate counts xUnit [Fact]/[Theory]; upstream's MSTest [TestMethod] is
        // invisible to it until aliasmikesoft/mikesoft-jenkins#792 lands. A fork PR whose tests
        // are MSTest uses [no-test-required] in a commit message and says so in the PR.
        stage('Verify New Unit Test (PR only)') {
          steps {
            enforceNewUnitTest()
          }
        }

        // In the jnlp container: the suites need bash and git, which the agent image carries.
        stage('Pipeline Self-Tests') {
          steps {
            shellTests('ci/tests')
          }
        }

        stage('Service Catalog Is Current') {
          steps {
            container('dotnet') {
              catalogCheck()
            }
          }
        }

        // As the template: fall back to the single solution at the root when SOLUTION_PATH
        // names a file that is not there (#181's bug class, CI edition).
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
            container('dotnet') {
              dotnetTest(env.SOLUTION, params.COVERAGE_THRESHOLD as int)
            }
          }
        }

        stage('Publish Results') {
          steps {
            publishTestResults()
          }
        }
      }

      post {
        always {
          qualityGate()
          postPrSummary()
        }
        failure {
          echo "CI failed — fix before requesting review (team-skills/github-workflow.md: no failures allowed before merge)."
        }
      }
    }
  }
}
