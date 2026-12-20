# Security policy

## Reporting a vulnerability

Please report it privately through
[GitHub's report form](https://github.com/Niels27/apo-switcher/security/advisories/new), not in a public issue.
Include the version (shown under the **?** button), what happens, and the steps to reproduce it.

Only the latest release gets fixes.

## Scope

- A preset file or AutoEq download that makes Equalizer APO load another file or plugin.
- Anything that writes outside the files listed under "Security and privacy" in the [README](README.md#security-and-privacy).
- Any network request other than the ones listed there.
- A release file that does not match its attestation or `SHA256SUMS.txt`.

Bugs in Equalizer APO itself belong with [its own project](https://sourceforge.net/projects/equalizerapo/).
