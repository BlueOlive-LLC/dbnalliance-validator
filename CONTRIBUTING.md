# Contributing

Thanks for helping. Issues and pull requests are welcome, especially from Access Points, testing
providers and anyone sending or receiving DBNAlliance documents.

## Before you start

- For a bug, open an issue with a sample document (remove real business data) and the report you got.
- For a question about what a rule *should* do, the DBNAlliance published documents and the Technical
  Committee decide. This project runs the published rules as they are and does not patch them.

## Making a change

1. `dotnet build -c Release`. Warnings are errors.
2. Add or update a check in `tests/DBNAlliance.Validation.Tests/Program.cs`, and test documents in `TestData/`.
3. `dotnet run --project tests/DBNAlliance.Validation.Tests -c Release` must report 0 failures.
4. Keep the library free of package dependencies.

## Updating the DBNAlliance rules

Run `scripts/sync-rules.sh`, add any new rule file to `DocumentProfiles`, and run the tests. If the
pinned checks under "Known issues in the official DBNAlliance rules" start failing, the rules have
changed: update the checks and the README section to match.

By contributing you agree that your contribution is licensed under the Apache License 2.0.
