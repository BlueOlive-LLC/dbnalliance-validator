# Security policy

The validator processes untrusted XML, so security reports are welcome and taken seriously.

## Reporting a vulnerability

Please do **not** open a public issue. Use GitHub's private vulnerability reporting
("Security" tab → "Report a vulnerability") on this repository, or email the maintainer at
muhammad.rizwan@optimusways.com.

Include what you found, how to reproduce it (a sample document helps), and the impact you expect.
You will get an acknowledgement within 3 business days and a fix or plan within 30 days.

## Supported versions

Security fixes are made for the latest release.

## Design notes

- DTDs are refused, so external entities and entity expansion are blocked; nothing is fetched from the network.
- Document size, findings and payloads are capped; regular expressions have timeouts; requests are rate limited.
- Documents are validated in memory and are not stored or logged.
