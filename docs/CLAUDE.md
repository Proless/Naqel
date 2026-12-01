# docs

- **Keep them true:** the architecture docs describe the design as it is (and the phases planned), the SRS each requirement's status, the guides the commands as they work. Update them in the pull request that changes what they describe.
- **A decision** someone could have made differently and that's costly to undo gets an ADR in `adr/` (copy `template.md`, next number, add it to `adr/README.md`). Accepted ADRs aren't rewritten; a new one supersedes them.
- **Requirements:** a new feature adds or changes requirements in `requirements/srs.md` with an ID, priority, status and the tests that verify it; finishing one sets its status to Done and names the tests.
- **Style:** plain, direct English, the user's view first; short sentences; no marketing. Commands in code blocks, copied from a run that worked.
- **Links** are relative and must resolve, anchors included: `python3 build/check-links.py` checks them, in CI too.
