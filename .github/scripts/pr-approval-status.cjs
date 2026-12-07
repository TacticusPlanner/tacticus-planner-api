// Sets the required `check-approval` commit status on a PR's head commit.
//
// It passes straight away for the maintainer's own PRs. On any other PR it
// stays pending until the maintainer's latest review approves the PR's current
// head commit.
//
// A commit status, not a check run: a job can only end green or red, and a
// check run created through the API with the GITHUB_TOKEN joins whichever
// GitHub Actions check suite GitHub picks on the commit. Required checks only
// read the latest suite of each workflow, so such a check run often stays
// "Expected" in the merge box although it succeeded. Commit statuses belong to
// no suite, and the latest status for a context always counts. See
// https://docs.github.com/en/pull-requests/how-tos/merge-and-close-pull-requests/troubleshooting-required-status-checks
//
// Called from pr-approval-gatekeeper.yml (PR opened or pushed) and
// pr-approval-recheck.yml (maintainer review), both through
// actions/github-script with the base repository's token. Never run PR code
// here.

const MAINTAINER = "svehera"
const CONTEXT = "check-approval"

// A plain comment review does not change the approval state, the same as on
// GitHub's own review summary.
const DECISIVE_STATES = new Set(["APPROVED", "CHANGES_REQUESTED", "DISMISSED"])

// Check runs that an earlier version of the gatekeeper created through the
// API. They are completed when the PR is approved, so one that GitHub still
// counts does not keep the PR pending. Remove after 2027-01-31.
const LEGACY_CHECK_RUN_ID = "pr-approval-gatekeeper"

async function evaluate({ github, owner, repo, pr }) {
  if (pr.user.login === MAINTAINER) {
    return { approved: true, description: "Maintainer PR." }
  }

  const reviews = await github.paginate(github.rest.pulls.listReviews, {
    owner,
    repo,
    pull_number: pr.number,
    per_page: 100,
  })
  const latestReview = reviews
    .filter(
      (review) =>
        review.user?.login === MAINTAINER && DECISIVE_STATES.has(review.state)
    )
    .at(-1)

  if (latestReview?.state === "CHANGES_REQUESTED") {
    return {
      approved: false,
      description: `@${MAINTAINER} requested changes.`,
    }
  }
  if (latestReview?.state !== "APPROVED") {
    return {
      approved: false,
      description: `Waiting for approval from @${MAINTAINER}.`,
    }
  }

  // An approval covers the commit it was given on. A push after it needs a
  // fresh approval.
  if (latestReview.commit_id !== pr.head.sha) {
    return {
      approved: false,
      description:
        `@${MAINTAINER} approved ${latestReview.commit_id.slice(0, 7)}, ` +
        `not ${pr.head.sha.slice(0, 7)}. Waiting for a fresh approval.`,
    }
  }

  return { approved: true, description: `Approved by @${MAINTAINER}.` }
}

async function completeLegacyCheckRuns({ github, owner, repo, sha }) {
  const {
    data: { check_runs: checkRuns },
  } = await github.rest.checks.listForRef({
    owner,
    repo,
    ref: sha,
    check_name: CONTEXT,
    filter: "all",
    per_page: 100,
  })
  for (const run of checkRuns) {
    if (
      run.app?.slug === "github-actions" &&
      run.external_id === LEGACY_CHECK_RUN_ID &&
      run.status !== "completed"
    ) {
      await github.rest.checks.update({
        owner,
        repo,
        check_run_id: run.id,
        status: "completed",
        conclusion: "success",
      })
    }
  }
}

module.exports = async function updateApprovalStatus({
  github,
  context,
  core,
  pr,
}) {
  const { owner, repo } = context.repo
  const { approved, description } = await evaluate({ github, owner, repo, pr })

  await github.rest.repos.createCommitStatus({
    owner,
    repo,
    sha: pr.head.sha,
    context: CONTEXT,
    state: approved ? "success" : "pending",
    description,
    target_url: `${context.serverUrl}/${owner}/${repo}/actions/runs/${context.runId}`,
  })

  if (approved) {
    await completeLegacyCheckRuns({ github, owner, repo, sha: pr.head.sha })
    core.info(`#${pr.number}: ${description} ${CONTEXT} passes.`)
  } else {
    core.notice(`#${pr.number}: ${description} ${CONTEXT} stays pending.`)
  }
}
