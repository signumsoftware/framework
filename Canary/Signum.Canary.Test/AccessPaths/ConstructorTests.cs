using Signum.Entities;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// OperationController, the paths that do not change data: the constructors (they return a new entity that is not
/// saved) and the question "can this operation be executed on these entities?".
/// </summary>
[Collection(CanaryHost.Collection)]
public partial class ConstructorTests
{
    static CanaryHost Host => CanaryHost.Current;

    const string Create = "OrderOperation.Create";
    const string CreateFromCustomer = "OrderOperation.CreateFromCustomer";
    const string CreateFromProducts = "OrderOperation.CreateFromProducts";

    static readonly string Customer = CanaryMarker.CleanName(typeof(CustomerEntity));
    static readonly string Product = CanaryMarker.CleanName(typeof(ProductEntity));
    static readonly string Order = CanaryMarker.CleanName(typeof(OrderEntity));

    public enum Path
    {
        Construct,
        ConstructFromLite,
        ConstructFromEntity,
        ConstructFromMany,
        ConstructFromMultiple,
    }

    public static TheoryData<Path, string> PathAndUser()
    {
        var data = new TheoryData<Path, string>();
        foreach (var p in Enum.GetValues<Path>())
            foreach (var u in Cases.UserNames)
                data.Add(p, u);
        return data;
    }

    [GeneratedRegex(@"""error""\s*:\s*""")]
    private static partial Regex ErrorLineRegex();

    /// <summary>
    /// A new order from nothing, from a customer or from products. The source is a row created for the case,
    /// so a refusal that contains its texts is a leak for the users that can not see it.
    /// </summary>
    [Theory, MemberData(nameof(PathAndUser))]
    public void Construct(Path path, string userName)
    {
        _ = Host; //The engine has to be started before the row is created

        var user = Cases.User(userName);
        var report = new Report();

        Entity? source = path switch
        {
            Path.Construct => null,
            Path.ConstructFromMany => ScratchRows.Product(),
            _ => ScratchRows.Customer(),
        };

        try
        {
            var response = report.Scan(Send(path, user, source));

            //constructFromMultiple answers 200 with one line per entity, the refusal is in the line
            var refusedInLine = path == Path.ConstructFromMultiple && response.IsSuccess && ErrorLineRegex().IsMatch(response.Body);

            if (Expectations.CanConstructOrder(user))
            {
                if (!response.IsSuccess || refusedInLine)
                    report.Status(response, "200 with the new order");
                else if (path != Path.ConstructFromMultiple && !response.Body.Contains($"\"Type\": \"{Order}\""))
                    report.Missing(response, "the new order is not in the answer: " + MarkerScanner.OneLine(response.Body).Etc(200));
            }
            else
            {
                if (!response.IsDenied && !refusedInLine)
                    report.Status(response, "401, 403 or 404");

                if (response.Body.Contains($"\"Type\": \"{Order}\""))
                    report.Breach(response, "a user that can not create orders got one from the constructor");
            }

            if (source != null)
            {
                var row = new CanaryRow(source.GetType(), (int)source.Id.Object) { Active = true };

                if (!Expectations.For(user, source.GetType()).Sees(user, row) && response.Body.Contains(ScratchRows.Prefix))
                    report.Leak(response, "contains texts of a row the user can not see: " + MarkerScanner.OneLine(response.Body).Etc(300));
            }
        }
        finally
        {
            switch (source)
            {
                case ProductEntity p: ScratchRows.Remove(p); break;
                case CustomerEntity c: ScratchRows.Remove(c); break;
            }
        }

        report.Assert();
    }

    static CanaryResponse Send(Path path, CanaryUser? user, Entity? source)
    {
        var id = source == null ? 0 : (int)source.Id.Object;

        switch (path)
        {
            case Path.Construct:
                return Host.Send(Routes.Construct, user, "api/operation/construct/" + Create, new { type = Order });

            case Path.ConstructFromLite:
                return Host.Send(Routes.ConstructFromLite, user, "api/operation/constructFromLite/" + CreateFromCustomer,
                    new { lite = new { EntityType = Customer, id } });

            case Path.ConstructFromEntity:
                return Host.Send(Routes.ConstructFromEntity, user, "api/operation/constructFromEntity/" + CreateFromCustomer,
                    new JsonObject { ["entity"] = OperationTests.EntityJson(Customer, id) }.ToJsonString());

            case Path.ConstructFromMany:
                return Host.Send(Routes.ConstructFromMany, user, "api/operation/constructFromMany/" + CreateFromProducts,
                    new { type = Product, lites = new[] { new { EntityType = Product, id } } });

            case Path.ConstructFromMultiple:
                return Host.Send(Routes.ConstructFromMultiple, user, "api/operation/constructFromMultiple/" + CreateFromCustomer,
                    new { type = Customer, lites = new[] { new { EntityType = Customer, id } } });

            default:
                throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// "Can Send be executed on this order?" is answered with the reason when it can not: "The order is already sent".
    /// That reason tells the state of the order, so it must not be given for an order the user can not see.
    /// </summary>
    [Theory, MemberData(nameof(Cases.Users), MemberType = typeof(Cases))]
    public void StateCanExecutes(string userName)
    {
        var user = Cases.User(userName);
        var access = Expectations.For(user, typeof(OrderEntity));
        var report = new Report();

        const string alreadySent = "already sent";

        //One request per order: the answer is a dictionary by operation, not by entity
        foreach (var row in CanaryCatalog.Orders)
        {
            var response = report.Scan(Host.Send(Routes.StateCanExecutes, user, "api/operation/stateCanExecutes", new
            {
                operationKeys = new[] { "OrderOperation.Send" },
                lites = new[] { new { EntityType = Order, id = row.Id } },
            }));

            var tellsState = response.Body.Contains(alreadySent);

            if (!access.Sees(user, row))
            {
                if (tellsState)
                    report.Leak(response, "tells the state of a hidden row: " + row);
            }
            else if (Expectations.CanOperate(user, typeof(OrderEntity), own: row.Owner == user!.UserName))
            {
                if (!response.IsSuccess)
                    report.Status(response, "200 for " + row);
                else if (row.Sent != tellsState)
                    report.Missing(response, $"{row}: expected {(row.Sent ? "the reason why it can not be sent" : "no reason")}. Body: {MarkerScanner.OneLine(response.Body).Etc(200)}");
            }
        }

        report.Assert();
    }
}
