# Repo guide: ssi/timekeeping-api (trusted configuration; CODEOWNERS: AI Platform and Security)

- Solution: `Timekeeping.sln`; tests in `tests/Timekeeping.Api.Tests` (xUnit, FluentAssertions).
- Build with `dotnet build`; run tests with `dotnet test --filter "FullyQualifiedName~<Class>"`.
- Shift times are stored in UTC; convert at the API boundary only.
