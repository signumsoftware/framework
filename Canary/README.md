# Canary

A test application that attacks the authorization of Signum Framework over HTTP.

Every field of every entity holds a unique marker, `CNRY-{type}-{id}-{field}`. The tests call a running host as different users and

1. compare status and visibility with a **hand-written** expectation table (`Signum.Canary.Test/Infrastructure/Expectations.cs`), that never calls the authorization code of the Framework, and
2. scan **every** response body for markers the user is not entitled to.

Entities are named after the rule shape they test (`NoneMineReadCachedEntity` is `None` + `Mine` -> `Read`, cached), not after a business domain.

## Projects

| Project | Content |
|---|---|
| `Signum.Canary` | Entities, type conditions (`Mine`, `MyTenant`, `Published`), rules (`CanaryRules`), users and rows (`CanaryCatalog`), loader, starter |
| `Signum.Canary.Server` | Minimal ASP.NET host. `dotnet run -- load` generates the database and loads the data |
| `Signum.Canary.Test` | xUnit v3. Starts the host in process on a random local port, generates the database, logs in every user and attacks |

## Run

Needs a local SQL Server (default instance, integrated security). The database `SignumCanary` is created if missing and **dropped and generated again on every run**; the code refuses any database without `Canary` in its name. Another server: user secrets (`SignumCanary`) or `ConnectionStrings__Canary`.

```
cd Canary
dotnet test Signum.Canary.Test
```

The password of the users is random for every test run and never written down.

A failure lists every problem of the case:

* `LEAK` a forbidden marker arrived, with the JSON right before it (the property it travels in)
* `ERROR` the server answered 5xx
* `STATUS` no leak, but not the expected answer
* `MISSING` something the user is entitled to did not arrive (the request, the expectation or the Framework is wrong)

## Add a case

* A new rule shape: entity in `GridA`/`GridB`, `CanaryLogic.Register` in the logic, the rule in `CanaryRules`, one line in `Expectations.Reader`. Loader and tests pick the type up.
* A new access path: a constant in `Routes` (remove it from `RouteExemptions`), and a theory over `Cases.TypeAndUser`.
* `RouteCoverageTests` fails for every route of the host with neither test cases nor an exemption with a reason.

## Tests that fail because of something in the Framework

Canary does not fix the Framework and does not adapt the expectations to it: a red test is a finding until somebody decides.
