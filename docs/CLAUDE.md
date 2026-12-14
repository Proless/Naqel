# docs

- **Keep them true:** the architecture docs describe the design as it is (and the phases planned), the SRS each requirement's status, the guides the commands as they work. Update them in the pull request that changes what they describe.
- **Requirements:** a new feature adds or changes requirements in `requirements/srs.md` with an ID, priority, status and the tests that verify it; finishing one sets its status to Done and names the tests.
- **Style:** plain, direct English, the user's view first; short sentences; no marketing. Commands in code blocks, copied from a run that worked.
- **Links** are relative and must resolve, anchors included: `python3 build/check-links.py` checks them, in CI too.
