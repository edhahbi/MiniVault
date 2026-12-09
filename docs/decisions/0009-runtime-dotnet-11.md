# ADR-0009: Runtime is .NET 11

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The original pack names .NET 10. The repository targets `net11.0` and pins SDK `11.0.100` in
`global.json` (`rollForward: latestFeature`), with central package management in
`Directory.Packages.props`.

## Decision

The runtime is .NET 11. `Microsoft.*` and EF Core package majors match the target framework.

## Consequences

- .NET 11 is a Standard Term Support release. Before v1.0 (M12), decide whether to stay on it or
  move to the next LTS release; record that decision in a new ADR.
