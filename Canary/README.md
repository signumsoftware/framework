# Canary

A test application that attacks the authorization of Signum Framework over HTTP.

Every string property of every entity holds a unique marker, `CNRY-{type}-{id}-{field}`. The tests call a running host as different users and

1. compare status and visibility with a **hand-written** expectation table (`Signum.Canary.Test/Infrastructure/Expectations.cs`), that never calls the authorization code of the Framework, and
2. scan **every** response body for markers the user is not entitled to.

The model is a small shop with three types, and each **role** is one way of configuring authorization on them:

| Type | Storage | Type conditions |
|---|---|---|
| `ProductEntity` | cached master data | `Active` (state) |
| `CustomerEntity` | master data, not cached | `AccountManager` (current user in a collection, SQL only) |
| `OrderEntity` | transactional, holds its customer as full entity, its product as lite and `Notes` as a big text in a file | `Sent` (state), `UserEntities` (user is the current user) |

| Role | Configuration |
|---|---|
| `Reader`, `DBReadUINone`, `DBWriteUINone`, `Writer` | the same value on the three types |
| `StateReader` | type conditions on the entity, by state: active products, sent orders |
| `OwnReader` | type conditions on the entity, by user: own orders, managed customers |
| `OwnWriter` | type conditions on the entity for writing: own orders `Write`, the rest `None` |
| `OrderOnly` | orders `Read`, customers `None` |
| `SensitiveByState` | type conditions only for a property: `SupplierInfo` of active products, `InternalComment` of sent orders |
| `ToStringHidden` | the property that `ToString` returns (`Name`, `Order.Reference`) `None` in visible types |
| `Operator` | type conditions only for operations: reads everything, operates only its own orders |
| `Nobody`, `Admin` | no rules: nothing and everything |

## Projects

| Project | Content |
|---|---|
| `Signum.Canary` | Entities and type conditions (`ShopEntities`, `CanaryLogic`), roles, users and rows (`CanaryCatalog`), `AuthRules.xml` (roles and rules), loader, starter |
| `Signum.Canary.Server` | Minimal ASP.NET host. `dotnet run -- load` generates the database and loads the data |
| `Signum.Canary.Test` | xUnit v3. Starts the host in process on a random local port, generates the database, logs in every user and attacks. `Unit` has tests of pure authorization logic that need no host (the merge of the type rules of inherited roles) |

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
* `BREACH` data was changed by a user that is not allowed to (operation tests look in the database, they do not trust the answer)

## Add a case

* A new configuration: a role in `CanaryRoles` with a user in `CanaryUsers`, its rules in `AuthRules.xml`, one case in `Expectations.For`. Every test picks the user up.
* A new structure (a property, a reference, a type): in `ShopEntities` and `CanaryLogic`, rows in `CanaryCatalog`, loader, and `Expectations.For` if it is a new type.
* A new access path: a constant in `Routes` (remove it from `RouteExemptions`), and a theory over `Cases.TypeAndUser`.
* `RouteCoverageTests` fails for every route of the host with neither test cases nor an exemption with a reason.

## Tests that fail because of something in the Framework

Canary does not fix the Framework and does not adapt the expectations to it: a red test is a finding until somebody decides.
