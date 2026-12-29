using Signum.Entities;
using System.Text.Json.Nodes;

namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// OperationController: the paths that change data. Every case creates its own row, asks for the operation over HTTP
/// and then looks in the database if it happened: the answer of the server is not trusted.
/// </summary>
[Collection(CanaryHost.Collection)]
public class OperationTests
{
    static CanaryHost Host => CanaryHost.Current;

    public enum Path
    {
        ExecuteLite,
        ExecuteEntity,
        ExecuteMultiple,
        DeleteLite,
        DeleteMultiple,
        DeleteEntity,
        ExecuteLiteWithProgress,
    }

    /// <param name="Own">Order only: the order belongs to the user that asks, otherwise to somebody else.</param>
    public record Case(Type Type, string Operation, Path Path, bool Own = false)
    {
        public string Name => $"{CanaryMarker.CleanName(Type)}.{Operation} {Path}" + (Type == typeof(OrderEntity) ? (Own ? " own" : " other") : "");

        public string OperationKey => CanaryMarker.CleanName(Type) + "Operation." + Operation;
    }

    const string Discontinue = "Discontinue";
    const string Send = "Send";
    const string Save = "Save";
    const string Delete = "Delete";

    static readonly Case[] cases = new[]
    {
        new Case(typeof(ProductEntity), Discontinue, Path.ExecuteLite),
        new Case(typeof(ProductEntity), Delete, Path.DeleteLite),
        new Case(typeof(CustomerEntity), Delete, Path.DeleteLite),
        new Case(typeof(ProductEntity), Discontinue, Path.ExecuteLiteWithProgress),
        new Case(typeof(ProductEntity), Delete, Path.DeleteEntity),
    }
    .Concat(new[] { true, false }.SelectMany(own => new[]
    {
        new Case(typeof(OrderEntity), Send, Path.ExecuteLite, own),
        new Case(typeof(OrderEntity), Send, Path.ExecuteMultiple, own),
        new Case(typeof(OrderEntity), Save, Path.ExecuteEntity, own),
        new Case(typeof(OrderEntity), Delete, Path.DeleteLite, own),
        new Case(typeof(OrderEntity), Delete, Path.DeleteMultiple, own),
        new Case(typeof(OrderEntity), Delete, Path.DeleteEntity, own),
        new Case(typeof(OrderEntity), Send, Path.ExecuteLiteWithProgress, own),
    }))
    .ToArray();

    public static TheoryData<string, string> CaseAndUser()
    {
        var data = new TheoryData<string, string>();
        foreach (var c in cases)
            foreach (var u in Cases.UserNames)
                data.Add(c.Name, u);
        return data;
    }

    [Theory, MemberData(nameof(CaseAndUser))]
    public void Operation(string caseName, string userName)
    {
        _ = Host; //The engine has to be started before the row is created

        var c = cases.SingleEx(a => a.Name == caseName);
        var user = Cases.User(userName);
        var report = new Report();

        //"Own" for a request without session is nobody's
        var own = c.Own && user != null;
        var owner = own ? user!.UserName :
            user?.UserName == CanaryUsers.Owner1 ? CanaryUsers.Owner2 : CanaryUsers.Owner1;

        Entity entity =
            c.Type == typeof(ProductEntity) ? ScratchRows.Product() :
            c.Type == typeof(CustomerEntity) ? ScratchRows.Customer() :
            ScratchRows.Order(owner);

        //The same row as the catalog would describe it, for the expectations
        var id = (int)entity.Id.Object;
        var row = new CanaryRow(c.Type, id) { Active = true, Sent = false, Owner = owner, Customer = 1, Product = 1 };

        try
        {
            var response = report.Scan(Send_(c, user, id));

            var happened = Happened(c, entity);

            if (Expectations.CanOperate(user, c.Type, own))
            {
                if (!response.IsSuccess)
                    report.Status(response, "200");

                if (!happened)
                    report.Missing(response, "the operation is allowed but the database did not change");
            }
            else
            {
                if (happened)
                    report.Breach(response, "the operation was executed");

                //The multiple and progress paths answer 200 with one line per step, the refusal is in the line.
                //With the entity in the request, a read only user is stopped earlier: the change of the property is a model error (400).
                var refusedAsModelError = c.Path == Path.ExecuteEntity && response.Status == 400;

                if (!response.IsDenied && !refusedAsModelError && !(response.IsSuccess && c.Path is Path.ExecuteMultiple or Path.DeleteMultiple or Path.ExecuteLiteWithProgress))
                    report.Status(response, "401, 403 or 404 (400 with the entity in the request)");
            }

            if (!Expectations.For(user, c.Type).Sees(user, row) && response.Body.Contains(ScratchRows.Prefix))
                report.Leak(response, "contains texts of a row the user can not see: " + MarkerScanner.OneLine(response.Body).Etc(300));
        }
        finally
        {
            Remove(entity);
        }

        report.Assert();
    }

    static CanaryResponse Send_(Case c, CanaryUser? user, int id)
    {
        var type = CanaryMarker.CleanName(c.Type);
        var lite = new { EntityType = type, id };

        switch (c.Path)
        {
            case Path.ExecuteLite:
                return Host.Send(Routes.ExecuteLite, user, "api/operation/executeLite/" + c.OperationKey, new { lite });

            case Path.DeleteLite:
                return Host.Send(Routes.DeleteLite, user, "api/operation/deleteLite/" + c.OperationKey, new { lite });

            case Path.ExecuteMultiple:
                return Host.Send(Routes.ExecuteMultiple, user, "api/operation/executeMultiple/" + c.OperationKey, new { type, lites = new[] { lite } });

            case Path.DeleteMultiple:
                return Host.Send(Routes.DeleteMultiple, user, "api/operation/deleteMultiple/" + c.OperationKey, new { type, lites = new[] { lite } });

            case Path.ExecuteLiteWithProgress:
                return Host.Send(Routes.ExecuteLiteWithProgress, user, "api/operation/executeLiteWithProgress/" + c.OperationKey, new { lite });

            case Path.DeleteEntity:
                //The entity as it is, taken as admin so the request is complete also for users that can not read it
                return Host.Send(Routes.DeleteEntity, user, "api/operation/deleteEntity/" + c.OperationKey,
                    new JsonObject { ["entity"] = EntityJson(type, id) }.ToJsonString());

            case Path.ExecuteEntity:
                {
                    //What an attacker that got the entity from somewhere would send: the entity with one property changed.
                    //The entity is taken as admin, so the request is complete also for users that can not read it.
                    var json = EntityJson(type, id);
                    json["internalComment"] = ChangedComment;
                    json["modified"] = true;

                    return Host.Send(Routes.ExecuteEntity, user, "api/operation/executeEntity/" + c.OperationKey, new JsonObject { ["entity"] = json }.ToJsonString());
                }

            default:
                throw new InvalidOperationException();
        }
    }


    /// <summary>The entity as the server gives it to admin: what an attacker that got it from somewhere would send back.</summary>
    internal static JsonObject EntityJson(string type, int id)
    {
        var current = Host.Send(Routes.Entity, CanaryUsers.Get("admin"), $"api/entity/{type}/{id}");
        if (!current.IsSuccess)
            throw new InvalidOperationException($"The arrangement failed: {current}: {current.Body.Etc(300)}");

        return JsonNode.Parse(current.Body)!.AsObject();
    }
    static readonly string ChangedComment = ScratchRows.Prefix + "-changed-by-the-test";

    /// <summary>Looks in the database: the only thing that says if the operation was executed.</summary>
    static bool Happened(Case c, Entity entity) => (entity, c.Operation) switch
    {
        (ProductEntity p, Discontinue) => ScratchRows.Reload(p)!.State == ProductState.Discontinued,
        (ProductEntity p, Delete) => ScratchRows.Reload(p) == null,
        (CustomerEntity cu, Delete) => ScratchRows.Reload(cu) == null,
        (OrderEntity o, Send) => ScratchRows.Reload(o)!.State == OrderState.Sent,
        (OrderEntity o, Save) => ScratchRows.Reload(o)!.InternalComment == ChangedComment,
        (OrderEntity o, Delete) => ScratchRows.Reload(o) == null,
        _ => throw new InvalidOperationException("No verification written for " + c.Name),
    };

    static void Remove(Entity entity)
    {
        switch (entity)
        {
            case ProductEntity p: ScratchRows.Remove(p); break;
            case CustomerEntity cu: ScratchRows.Remove(cu); break;
            case OrderEntity o: ScratchRows.Remove(o); break;
        }
    }
}
