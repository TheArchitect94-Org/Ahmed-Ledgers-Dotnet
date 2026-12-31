# Contributing

Thank you for your interest in Ahmed.Ledgers. Feedback, bug reports, documentation fixes and code are all welcome.

## Ways to help

- **Try it and tell us what you find.** Open an issue describing what was confusing, what was missing, or where the model does not
  match how you keep your books. Questions are welcome too.
- **Report a bug.** Include the library version, the database provider, the smallest sequence of postings that shows the
  problem, and what you expected to happen. Please do not paste real financial data into an issue.
- **Pick up an issue.** Issues labelled `good first issue` are a good place to start, and `help wanted` marks work where
  contributions are especially welcome. Say that you are working on one so that two people do not do the same thing.

## Talk first for larger changes

Open an issue before you start on anything bigger than a small fix. Two areas need a conversation first because people may
already have ledgers that depend on them:

- the posting hash format, since changing it would stop existing postings from verifying;
- the database schema, since changes need a migration.

Changes to the public API are best discussed first as well.

## Setting up

You need the .NET 11 SDK.

```
dotnet restore Ahmed.Ledgers.slnx
dotnet build Ahmed.Ledgers.slnx --configuration Release -warnaserror
dotnet test Ahmed.Ledgers.slnx --configuration Release
```

The build treats warnings as errors, and so does the build on GitHub. The tests run on in-memory SQLite databases, so they need
no database server or other services.

The build embeds source link information taken from the `origin` remote, which must point to a GitHub repository. A clone of
your fork is fine. If `origin` points anywhere else, the build stops with "Source control information is not available".

## Layout

- `src/Ahmed.Ledgers` is the library.
- `src/Ahmed.Ledgers.Cli` is the `ledgers-cli` command-line tool.
- `tests/Ahmed.Ledgers.Tests` holds the tests: `Unit` for single classes and `Feature` for behaviour across the pipeline, with
  `Harness` for building entities, accounts and entries.

The README gives an overview, and the `docs` folder describes each feature and its limits.

## Making a change

1. Fork the repository and create a branch from `main`.
2. Keep the change focused. Several small pull requests are easier to review than one large one.
3. Add tests. A bug fix should come with a test that fails without the fix. A new behaviour should have tests for the normal
   case and for the cases that must be refused.
4. Make sure the build has no warnings and every test passes.
5. Update the README or the pages in `docs` when behaviour or the public surface changes. You do not need to change the test count in its Status
   section, because it is updated at release time.

### Code style

- Follow the style of the surrounding code.
- Public members get a one-line summary comment. Long documentation blocks are not used.
- Comments explain why something is done, not what the code already says, and do not narrate the change.
- Commit messages have a short subject in the imperative, such as "Add the multi-period trial balance", with a body when the
  reason is not obvious.

## Pull requests

Describe what changed and why, and link the issue it closes. The build and tests on GitHub must pass before a pull request is
merged.

## License

By contributing you agree that your contribution is licensed under the MIT License in `LICENSE`.
