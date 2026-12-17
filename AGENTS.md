# Guide for AI agents

A small C# library that prints on Brother QL-1100 series label printers over the network. See `README.md` for what it does and how to add a roll.

- **This repository is public.** Never add secrets, private names, e-mail addresses, real host names or addresses of a home or company network, or references to private projects. Examples use `192.168.1.50`. The same goes for commit messages; commit with a GitHub no-reply address.
- Scope: print jobs and state of Brother QL printers. No drawing of labels, no image library, no other printer brands, no user interface texts.
- Dependencies: only `Microsoft.Extensions.Logging.Abstractions`. Ask before adding another one.
- Code style: tabs, block scoped namespaces, XML documentation on all public members, regions as in the existing files. English only.
- Everything new needs tests. They must run without a printer (local TCP and UDP sockets).
- **Never send a print job to a real printer without asking**, it uses up tape. Reading the state is fine.
- Check with `dotnet build BrotherQl.Net.slnx -c Release -warnaserror` and `dotnet test --solution BrotherQl.Net.slnx -c Release`.

## Release

1. Add a section `## <version>` to `CHANGELOG.md`. The version is the date without leading zeros (`26.12.17`), another release on the same day gets a fourth number (`26.12.17.1`). Mark breaking changes with **Breaking**.
2. Push `main`, wait for CI, then push the tag `v<version>`. `release.yml` tests, packs and publishes.
