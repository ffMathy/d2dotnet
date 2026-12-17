# Verification runs in CI: push, then read its result

The repository's CI (`.github/workflows/build.yml` builds and runs every test on Windows and Linux; `docs.yml` builds
the site with warnings as errors) is the check of a change, not a build or a test run on this machine:

- To verify a change, commit it and push it; CI builds it and runs the whole suite. Don't run the build or the tests
  locally for that, nor wait for them. Locally, build only what is needed to swap the bot (the `-o` build of the
  SampleBot), and a single test only while writing it.
- After every push, read CI's result once it is in (`gh run list`, `gh run view <id> --log-failed`) and fix any failure
  at once, as the next task: a red main is a defect like any other. Work on other tasks meanwhile; never wait for CI.
- A failure is fixed at its cause, in the code or the docs, never by weakening the test (`architecture.md`).
