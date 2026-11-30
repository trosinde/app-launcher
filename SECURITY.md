# Security policy

Please report vulnerabilities confidentially through
[GitHub Security Advisories](https://github.com/trosinde/app-launcher/security/advisories/new)
("Report a vulnerability"). Please do not open a public issue.

You will get a reply once the maintainer has reviewed the report.

## Releases and signing

Only the maintainer can release: release tags `v*` are protected (tag ruleset, admins only), the release
jobs run in the protected environment `release` with the maintainer's approval, and the code signing
secrets are stored only in that environment, not as repository secrets. Workflows of outside
contributors need the maintainer's approval and run without secrets and with a read-only token.
The self-hosted test VM is used only by the release workflow, never for pull requests.
Details: [CONTRIBUTING.md](CONTRIBUTING.md#releases).
