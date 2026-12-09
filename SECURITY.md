# Security Policy

## Supported Versions

Only the latest release in the `1.x` line receives security fixes.

| Version | Supported |
| ------- | --------- |
| 1.x     | Yes       |

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues.**

Use GitHub's **Private Vulnerability Reporting** feature to disclose issues confidentially:

- Report privately here: https://github.com/neckron2105-cyber/FrameShift/security/advisories/new

Please include as much detail as possible:
- Affected FrameShift version and Windows build (`winver`).
- Steps to reproduce or proof of concept.
- Potential impact (e.g., privilege escalation, arbitrary execution, config tampering, supply-chain issue).

You can expect an initial acknowledgment within 7 days. Once confirmed, a fix will be prepared in a private branch/advisory and released together with a new verified GitHub Release.

## Verifying Official Downloads

Every official FrameShift release is built directly from `main` by GitHub Actions using pinned workflow dependencies, least-privilege permissions, and checksum verification.

- Verify the ZIP SHA-256 hash against `SHA256SUMS.txt`.
- On releases published with GitHub Release immutability enabled, you can also verify the release provenance attestation with GitHub CLI:
  ```powershell
  gh release verify-asset v1.0.4 .\FrameShift-v1.0.4-win-x64-portable.zip --repo neckron2105-cyber/FrameShift
  ```
